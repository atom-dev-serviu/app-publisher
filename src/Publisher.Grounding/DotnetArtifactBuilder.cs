using System.Collections.Immutable;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

public sealed class DotnetArtifactBuilder(PreparationWorkspaceRegistry registry, bool generateEnvironmentTemplate = false,
    NuGetBuildCredentials? nugetCredentials = null)
{
    public IO<Unit> Restore(PreparationWorkspace w, CompositionApplication a, DeploymentEnvironment e) => IO.lift(() =>
    {
        Run(w, a, "restore", Project(w, a), "-p:Configuration=Release", "-p:EnvironmentName=" + e.Value);
        return LanguageExt.Prelude.unit;
    });

    public IO<Unit> Build(PreparationWorkspace w, CompositionApplication a, DeploymentEnvironment e) => IO.lift(() =>
    {
        Run(w, a, "build", Project(w, a), "-c", "Release", "--no-restore", "-p:EnvironmentName=" + e.Value);
        return LanguageExt.Prelude.unit;
    });

    public IO<ArtifactObservation> Publish(PreparationWorkspace w, CompositionApplication a, DeploymentEnvironment e) => IO.lift(() =>
    {
        var checkout = registry.RequireOwned(w);
        var directory = Path.Combine(checkout.Workspace.FullName, "artifacts", a.Resource.Value);
        RequireConfined(checkout.Workspace.FullName, directory);
        if (Directory.Exists(directory) || File.Exists(directory))
            throw new InvalidOperationException("Artifact destination already exists in the owned workspace.");
        Directory.CreateDirectory(directory);
        Run(w, a, "publish", Project(w, a), "-c", "Release", "--no-build", "--no-restore",
            "-p:EnvironmentName=" + e.Value, "-o", directory);
        if (generateEnvironmentTemplate)
        {
            // Only the owned publish output is changed. Never an installed
            // configuration or a source file, and never read effective values.
            var contract = FileProfileRegistry.Require(OperationalConfigurationContract.Transform(new(w.Composition,
                registry.ReadOperationalConfiguration(w).Run())));
            RequireConfined(checkout.Workspace.FullName, directory);
            foreach (var file in new DirectoryInfo(directory).EnumerateFileSystemInfos())
            {
                if (!new[] { "appsettings.Staging.json", "appsettings.Production.json" }
                    .Contains(file.Name, StringComparer.OrdinalIgnoreCase)) continue;
                if (file is not FileInfo || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Unsupported environment configuration entry in publish output.");
                File.Delete(file.FullName);
            }
            var json = contract.Applications.Single(template => template.Resource == a.Resource).Json;
            using var templateStream = new FileStream(Path.Combine(directory, $"appsettings.{e.Value}.json"),
                FileMode.CreateNew, FileAccess.Write, FileShare.None);
            templateStream.Write(System.Text.Encoding.UTF8.GetBytes(json));
            templateStream.Flush(flushToDisk: true);
        }
        return ObserveDirectory(checkout.Workspace.FullName, directory, a.Resource.Value);
    });

    public IO<ImmutableArray<ArtifactObservation>> ObserveArtifacts(PreparedComposition preparation) => IO.lift(() =>
    {
        var checkout = registry.RequireOwned(preparation.Workspace);
        return preparation.Applications.Select(a => ObserveDirectory(checkout.Workspace.FullName,
            Path.Combine(checkout.Workspace.FullName, "artifacts", a.Application.Resource.Value), a.Application.Resource.Value)).ToImmutableArray();
    });

    // A differential preparation intentionally contains only changed artifacts.
    // All observations remain inside the owned source/build workspace.
    public IO<ImmutableArray<ArtifactObservation>> ObserveArtifacts(PreparedDifferentialComposition preparation) => IO.lift(() =>
    {
        var checkout = registry.RequireOwned(preparation.Workspace);
        return preparation.Applications.Select(a => ObserveDirectory(checkout.Workspace.FullName,
            Path.Combine(checkout.Workspace.FullName, "artifacts", a.Application.Resource.Value),
            a.Application.Resource.Value)).ToImmutableArray();
    });

    private static ArtifactObservation ObserveDirectory(string root, string directory, string resource)
    {
        RequireConfined(root, directory);
        var files = ImmutableArray.CreateBuilder<ArtifactFileObservation>();
        void InspectDirectory(string parent)
        {
            foreach (var entry in new DirectoryInfo(parent).EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Linked publish artifact is unsupported.");
                if (entry is DirectoryInfo child) { InspectDirectory(child.FullName); continue; }
                using var stream = File.OpenRead(entry.FullName);
                files.Add(new ArtifactFileObservation(Path.GetRelativePath(directory, entry.FullName).Replace('\\', '/'),
                    Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(), stream.Length));
            }
        }
        InspectDirectory(directory);
        var config = Path.Combine(directory, "web.config");
        using var reader = XmlReader.Create(config, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var xml = XDocument.Load(reader);
        var environment = xml.Descendants("environmentVariable")
            .Where(x => (string?)x.Attribute("name") == "ASPNETCORE_ENVIRONMENT")
            .Select(x => (string?)x.Attribute("value")).SingleOrDefault() ?? "";
        return new ArtifactObservation(resource, directory, environment, files.ToImmutable());
    }

    private string Project(PreparationWorkspace workspace, CompositionApplication application)
    {
        var checkout = registry.RequireOwned(workspace);
        if (!checkout.Observation.Topology.Applications.Any(a => a.Project == application.Project.Value && a.Resource == application.Resource.Value))
            throw new InvalidOperationException("Project is not part of the owned source observation.");
        var path = Path.GetFullPath(Path.Combine(checkout.SourceDirectory, application.Project.Value.Replace('/', Path.DirectorySeparatorChar)));
        RequireConfined(checkout.SourceDirectory, path);
        if (!File.Exists(path)) throw new FileNotFoundException("Hosting project does not exist.");
        return path;
    }

    private void Run(PreparationWorkspace workspace, CompositionApplication application, params string[] args)
    {
        var checkout = registry.RequireOwned(workspace);
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = checkout.SourceDirectory,
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        // Explicit credentials are needed only for restore. Later commands use --no-restore.
        nugetCredentials?.Configure(start, args[0]);
        var watch = Stopwatch.StartNew();
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start .NET SDK.");
        // Drain both streams concurrently without retaining any free-form text.
        // Extract only recognized build-tool identifiers; raw subprocess output
        // is untrusted and must never enter a journal or an exception.
        var stdout = SafeBuildOutputCodes.Drain(process.StandardOutput);
        var stderr = SafeBuildOutputCodes.Drain(process.StandardError);
        bool timedOut = !process.WaitForExit(600_000);
        if (timedOut)
        {
            try { process.Kill(entireProcessTree: true); process.WaitForExit(); }
            catch { /* The exit outcome remains uncertain. */ }
        }
        var outCodes = stdout.GetAwaiter().GetResult();
        var errCodes = stderr.GetAwaiter().GetResult();
        watch.Stop();
        var codes = outCodes.Codes.Concat(errCodes.Codes)
            .Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal)
            .Take(16).ToArray();
        if (timedOut || process.ExitCode != 0)
        {
            // Project is a participant-owned relative project identifier; the
            // workspace path and arguments are deliberately excluded.
            throw new PreparationCommandFailedException(new PreparationCommandDiagnostic(
                args[0], application.Resource.Value, application.Project.Value,
                timedOut ? null : process.ExitCode, watch.ElapsedMilliseconds,
                SafeBuildOutputCodes.Failure(args[0], timedOut, codes,
                    outCodes.HasFrontendFailure || errCodes.HasFrontendFailure), codes));
        }
    }

    private static void RequireConfined(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("Path escapes owned workspace.");
        var current = root;
        if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("Linked workspace root.");
        foreach (var part in relative.Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, part);
            if ((File.Exists(current) || Directory.Exists(current)) &&
                (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Linked workspace path.");
        }
    }
}
