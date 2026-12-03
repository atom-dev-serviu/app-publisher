using System.Collections.Immutable;
using System.Diagnostics;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

// AppCmd queries only the properties necessary to observe existing targets.
// No server changes, broad configuration dumps, or secret reads.
public sealed class IisEnvironmentInspector
{
    public IO<IisEnvironmentObservation> Observe(DeploymentBindingSet bindings) => IO.lift(() =>
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Initial IIS installation requires Windows.");
        var appcmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "inetsrv", "appcmd.exe");
        if (!File.Exists(appcmd)) throw new InvalidOperationException("IIS AppCmd is not available.");
        string[] Query(params string[] args) => Lines(Run(appcmd, args));
        string One(params string[] args)
        {
            var result = Query(args);
            return result.Length == 1 ? result[0] : throw new InvalidOperationException("IIS object query did not resolve exactly one property.");
        }

        var appNames = Query("list", "app", "/text:APP.NAME");
        var applications = appNames.ToDictionary(name => name,
            name => One("list", "app", name, "/text:applicationPool"), StringComparer.OrdinalIgnoreCase);
        var vdirs = Query("list", "vdir", "/text:VDIR.NAME").Select(name =>
            new IisVirtualDirectoryObservation(name, CanonicalPath(One("list", "vdir", name, "/text:physicalPath"))))
            .ToImmutableArray();

        var targets = ImmutableArray.CreateBuilder<IisTargetObservation>();
        foreach (var binding in bindings.Bindings)
        {
            var appName = binding.Application.SiteName + binding.Application.VirtualPath;
            if (!applications.TryGetValue(appName, out var pool)) throw new InvalidOperationException("Required IIS application is missing: " + appName);
            _ = One("list", "apppool", pool, "/text:APPPOOL.NAME");
            var rootName = appName.EndsWith('/') ? appName : appName + "/";
            var matching = vdirs.Where(v => v.Name.Equals(rootName, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matching.Length != 1) throw new InvalidOperationException("Required IIS root virtual directory is missing or ambiguous.");
            var path = matching[0].PhysicalPath;
            var directory = new DirectoryInfo(path);
            var exists = directory.Exists;
            bool linked = false;
            if (exists)
                for (DirectoryInfo? ancestor = directory; ancestor is not null; ancestor = ancestor.Parent)
                    if ((ancestor.Attributes & FileAttributes.ReparsePoint) != 0) { linked = true; break; }
            var free = exists && !linked ? new DriveInfo(directory.Root.FullName).AvailableFreeSpace : 0;
            var empty = exists && !linked && !directory.EnumerateFileSystemInfos().Any();
            targets.Add(new IisTargetObservation(binding.Resource.Value, appName, rootName, path, pool, exists, empty, linked,
                free, applications.Where(kv => kv.Value.Equals(pool, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToImmutableArray()));
        }
        var sdk = Lines(Run("dotnet", ["--list-sdks"])).Length != 0;
        return new IisEnvironmentObservation(sdk, targets.ToImmutable(), vdirs);
    });

    private static string CanonicalPath(string value)
    {
        var expanded = Environment.ExpandEnvironmentVariables(value);
        if (!Path.IsPathFullyQualified(expanded) || expanded.Contains('%'))
            throw new InvalidOperationException("An IIS virtual directory has an unresolved physical path.");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(expanded));
    }

    internal static string[] Lines(string value) => value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    internal static string Run(string executable, string[] arguments)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardOutput = true,
            RedirectStandardError = true, CreateNoWindow = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Required environment inspection process could not start.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30_000))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            throw new TimeoutException("Environment inspection timed out.");
        }
        _ = stderr.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            // Do not expose object names, paths, arbitrary process output or configuration values.
            string operation = arguments.Length >= 2 && arguments[0] == "list" &&
                new[] { "app", "apppool", "site", "vdir", "wp", "config" }.Contains(arguments[1])
                ? "list " + arguments[1] : "inspection";
            throw new InvalidOperationException($"Environment inspection command failed ({operation}, exit {process.ExitCode}). Check IIS permissions and SDK installation.");
        }
        return stdout.GetAwaiter().GetResult();
    }
}
