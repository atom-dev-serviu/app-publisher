using System.Collections.Immutable;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

// Reads only manifest-bound launch/runtime metadata. Never executes target
// assembly code or opens appsettings. This is not a general hostfxr emulator.
public sealed class DotnetArtifactRuntimeInspector
{
    public IO<ArtifactRuntimeObservation> Observe(PreparedComposition preparation) => IO.lift(() =>
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            throw new PlatformNotSupportedException("Runtime compatibility requires the x64 Windows host.");
        var executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        using (var stream = File.OpenRead(executable))
        using (var pe = new PEReader(stream))
            if (pe.PEHeaders.CoffHeader.Machine != Machine.Amd64)
                throw new InvalidOperationException("The observed .NET host is not x64.");

        var installed = IisEnvironmentInspector.Lines(IisEnvironmentInspector.Run(executable, ["--list-runtimes"]))
            .Select(line => line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length == 3 && parts[0] is "Microsoft.NETCore.App" or "Microsoft.AspNetCore.App")
            .Select(parts => new SharedFrameworkObservation(parts[0], parts[1])).ToImmutableArray();
        var apps = ImmutableArray.CreateBuilder<ApplicationRuntimeObservation>();
        var errors = new List<string>();
        foreach (var artifact in preparation.Applications)
        {
            try { apps.Add(ReadApplication(artifact)); }
            catch (Exception) { errors.Add(artifact.Application.Resource.Value + ": unsupported or changed runtime/launch metadata."); }
        }
        if (errors.Count != 0) throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
        return new ArtifactRuntimeObservation(preparation.Workspace.Id.Value, true, apps.ToImmutable(), installed);
    });

    internal static ApplicationRuntimeObservation ReadApplication(PreparedApplication artifact)
    {
        VerifiedArtifactMaterializer.RequireUnlinkedDirectory(artifact.Directory.Value);
        using var web = new MemoryStream(ReadVerified(artifact, "web.config"));
        using var reader = XmlReader.Create(web, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var config = XDocument.Load(reader);
        var ancm = config.Descendants("aspNetCore").Single();
        var process = (string?)ancm.Attribute("processPath");
        var args = (string?)ancm.Attribute("arguments");
        if (!string.Equals(process, "dotnet", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals((string?)ancm.Attribute("hostingModel"), "inprocess", StringComparison.OrdinalIgnoreCase) ||
            args is null || !(args.StartsWith(@".\", StringComparison.Ordinal) || args.StartsWith("./", StringComparison.Ordinal)))
            throw new InvalidDataException("Unsupported IIS launch declaration.");
        var entry = args[2..];
        if (entry.Length == 0 || !entry.EndsWith(".dll", StringComparison.Ordinal) ||
            entry.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-')))
            throw new InvalidDataException("Unsupported Hosting assembly name or launch arguments.");
        if (!artifact.Manifest.Files.Any(f => f.RelativePath == entry) ||
            !artifact.Manifest.Files.Any(f => f.RelativePath == entry[..^4] + ".deps.json") ||
            artifact.Manifest.Files.Any(f => f.RelativePath.Equals(entry[..^4] + ".runtimeconfig.dev.json", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Unsupported launch artifact set.");
        // Only the selected environment is allowed as a web.config variable;
        // secrets are supplied in appsettings by the owner, not ANCM overrides.
        var variables = ancm.Descendants("environmentVariable").ToArray();
        if (variables.Length != 1 || (string?)variables[0].Attribute("name") != "ASPNETCORE_ENVIRONMENT" ||
            (string?)variables[0].Attribute("value") != artifact.Environment.Value)
            throw new InvalidDataException("Unsupported ANCM environment override.");
        using var document = JsonDocument.Parse(ReadVerified(artifact, entry[..^4] + ".runtimeconfig.json"));
        return ReadRuntimeConfig(artifact.Application.Resource.Value, entry, document.RootElement);
    }

    internal static ApplicationRuntimeObservation ReadRuntimeConfig(string resource, string entry, JsonElement document)
    {
        ProfileGenerationFile.RejectDuplicates(document);
        var options = document.GetProperty("runtimeOptions");
        if (options.ValueKind != JsonValueKind.Object || options.TryGetProperty("includedFrameworks", out _) ||
            options.TryGetProperty("framework", out _) || options.TryGetProperty("rollForwardOnNoCandidateFx", out _) ||
            options.TryGetProperty("additionalProbingPaths", out _))
            throw new InvalidDataException("Unsupported runtimeconfig shape.");
        var tfm = options.GetProperty("tfm").GetString() ?? "";
        var policy = options.TryGetProperty("rollForward", out var roll) ? roll.GetString() : "Minor";
        if (policy is not ("Minor" or "LatestPatch" or "Disable"))
            throw new InvalidDataException("Unsupported runtime roll-forward policy for this cut.");
        bool exact = policy == "Disable" || (options.TryGetProperty("applyPatches", out var patches) && !patches.GetBoolean());
        var frameworks = options.GetProperty("frameworks").EnumerateArray().Select(f =>
        {
            // Per-framework policies are intentionally unsupported, rather
            // than falsely accepting a broader configuration.
            if (f.EnumerateObject().Any(p => p.Name is not ("name" or "version")))
                throw new InvalidDataException("Unsupported per-framework runtime policy.");
            return new SharedFrameworkObservation(f.GetProperty("name").GetString() ?? "", f.GetProperty("version").GetString() ?? "");
        }).ToImmutableArray();
        return new ApplicationRuntimeObservation(resource, entry, tfm, exact, frameworks);
    }

    private static byte[] ReadVerified(PreparedApplication artifact, string relative)
    {
        var file = artifact.Manifest.Files.Single(f => f.RelativePath == relative);
        var path = Path.Combine(artifact.Directory.Value, relative);
        if (file.Length <= 0 || file.Length > 1024 * 1024 ||
            (File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new InvalidDataException("Unsupported runtime metadata file.");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length != file.Length) throw new InvalidDataException("Runtime metadata changed.");
        var bytes = new byte[(int)file.Length];
        stream.ReadExactly(bytes);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Runtime metadata changed.");
        return bytes;
    }
}
