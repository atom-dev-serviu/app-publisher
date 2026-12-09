using System.Globalization;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Publisher.Grounding;

// Configuration belongs to a selected local installation root. This is not
// owner application configuration, a source-controlled contract or a secret store.
public sealed record PublisherLocalConfiguration(int? FirstPort, string? GitPath, string? NodePath)
{
    public static PublisherLocalConfiguration Empty { get; } = new(null, null, null);
    public static string ConfigPath(string root) => Path.Combine(root, ".publisher", "config.yaml");
    private const int MaxBytes = 16_384;
    private const string Template = """
        # App Publisher local configuration. Uncomment and adapt the values.
        # Relative tool paths are relative to the installation root.
        # first-port: 45100
        # git-path: 'C:\Program Files\Git\cmd\git.exe'
        # node-path: '.publisher/Tools'
        # Do not store credentials, application settings or --apply here.
        """;

    public static PublisherLocalConfiguration Read(string root)
    {
        var path = ConfigPath(root);
        try
        {
            if (!TryAttributes(path, out var attributes)) return Empty;
            PrivateJournalDirectory.Ensure(Path.GetDirectoryName(path)!, create: false);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                throw new PublisherOperatorException("config.yaml must be a regular, non-linked file.", "CFG02");
            VerifyFileAccess(path);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var bytes = new byte[MaxBytes + 1];
            var length = stream.ReadAtLeast(bytes, bytes.Length, throwIfEndOfStream: false);
            if (length > MaxBytes)
                throw new PublisherOperatorException("config.yaml exceeds the 16 KiB limit.", "CFG01");
            return Parse(new UTF8Encoding(false, true).GetString(bytes, 0, length).TrimStart('\uFEFF'));
        }
        catch (PublisherOperatorException) { throw; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            throw new PublisherOperatorException("Cannot safely read .publisher/config.yaml. Check UTF-8 encoding, file access and private directory permissions.", "CFG02");
        }
    }

    // Deliberately parse a small schema using YAML events. No object
    // deserialization, aliases, nested nodes or multi-document merging.
    internal static PublisherLocalConfiguration Parse(string yaml)
    {
        try
        {
            var parser = new Parser(new StringReader(yaml));
            void Require<T>() where T : ParsingEvent
            {
                if (!parser.MoveNext() || parser.Current is not T)
                    throw new PublisherOperatorException("config.yaml must contain one flat mapping of scalar settings.", "CFG01");
            }
            Require<StreamStart>();
            if (!parser.MoveNext()) throw new PublisherOperatorException("Invalid config.yaml.", "CFG01");
            if (parser.Current is StreamEnd) return Empty;
            if (parser.Current is not DocumentStart)
                throw new PublisherOperatorException("Expected one YAML document.", "CFG01");
            Require<MappingStart>();
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            while (parser.MoveNext() && parser.Current is not MappingEnd)
            {
                if (parser.Current is not Scalar key ||
                    key.Value is not ("first-port" or "git-path" or "node-path"))
                    throw new PublisherOperatorException("Unknown or non-scalar config.yaml key. Supported keys: first-port, git-path, node-path.", "CFG01");
                Require<Scalar>();
                var value = ((Scalar)parser.Current!).Value;
                if (string.IsNullOrWhiteSpace(value) || value != value.Trim() ||
                    value.Any(char.IsControl) || !values.TryAdd(key.Value, value))
                    throw new PublisherOperatorException($"Empty, invalid or duplicate setting: {key.Value}.", "CFG01");
            }
            if (parser.Current is not MappingEnd)
                throw new PublisherOperatorException("Incomplete config.yaml mapping.", "CFG01");
            Require<DocumentEnd>();
            Require<StreamEnd>();
            int? port = null;
            if (values.TryGetValue("first-port", out var rawPort))
            {
                if (!int.TryParse(rawPort, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ||
                    n is < 1024 or > 65535)
                    throw new PublisherOperatorException("Invalid config.yaml first-port: expected an integer from 1024 to 65535.", "CFG03");
                port = n;
            }
            return new(port, values.GetValueOrDefault("git-path"), values.GetValueOrDefault("node-path"));
        }
        catch (YamlException)
        {
            // Parser diagnostics may reproduce arbitrary scalar values.
            throw new PublisherOperatorException("Malformed config.yaml. Check YAML syntax, indentation and single-quoted Windows paths.", "CFG01");
        }
    }

    // Explicit operation only. A preview never creates configuration or
    // changes existing permissions; an existing file is not overwritten.
    public static bool Initialize(string root)
    {
        var path = ConfigPath(root);
        try
        {
            PrivateJournalDirectory.Ensure(Path.GetDirectoryName(path)!, create: true);
            if (TryAttributes(path, out _)) { _ = Read(root); return false; }
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(Encoding.UTF8.GetBytes(Template + Environment.NewLine));
            stream.Flush(flushToDisk: true);
            return true;
        }
        catch (PublisherOperatorException) { throw; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new PublisherOperatorException("Could not initialize .publisher/config.yaml. Verify the root exists and .publisher is private. Existing configuration is not overwritten.", "CFG02");
        }
    }

    private static bool TryAttributes(string path, out FileAttributes attributes)
    {
        try { attributes = File.GetAttributes(path); return true; }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        { attributes = default; return false; }
    }

    private static void VerifyFileAccess(string path)
    {
        if (OperatingSystem.IsWindows()) VerifyWindowsFile(path);
        else if ((File.GetUnixFileMode(path) & (UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) != 0)
            throw new PublisherOperatorException("config.yaml must not be writable by other users.", "CFG02");
    }

    [SupportedOSPlatform("windows")]
    private static void VerifyWindowsFile(string path)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("Cannot identify configuration owner.");
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var rules = new FileInfo(path).GetAccessControl(AccessControlSections.Access)
            .GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>();
        if (rules.Any(r => r.AccessControlType == AccessControlType.Allow &&
            !r.IdentityReference.Equals(user) && !r.IdentityReference.Equals(system)))
            throw new PublisherOperatorException("config.yaml ACL permits access outside the execution identity and SYSTEM.", "CFG02");
    }
}
