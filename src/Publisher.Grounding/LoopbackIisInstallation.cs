using System.Diagnostics;
using System.Net;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Work.Publications;

namespace Publisher.Grounding;

// First grounded executor, deliberately limited to disposable dedicated root sites
// with explicit local HTTP bindings. The production Hosting has no access to it.
// General IIS/DNS/TLS and application configuration need a distinct verified boundary.
internal sealed class LoopbackIisInstallation(PreparationWorkspaceRegistry registry, CancellationToken cancellation = default, TimeSpan? healthTimeout = null)
{
    private readonly Dictionary<ApplicationResourceReference, VerifiedArtifactMaterializer> materializers = new();
    private StagedInitialInstallation? accepted;

    private static string AppCmd => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        "System32", "inetsrv", "appcmd.exe");

    public InstallationExecutionAlgebra CreateAlgebra(PublicationJournalAlgebra journal) => new(journal,
        Revalidate, Copy, Start, VerifyHealth, Recover, Cleanup, () => IO.lift(() => cancellation.IsCancellationRequested));

    private IO<Unit> Revalidate(StagedInitialInstallation stage) => IO.lift(() =>
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess ||
            Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true" ||
            Environment.GetEnvironmentVariable("APP_PUBLISHER_TEST_IIS") != "true")
            throw new InvalidOperationException("The grounded loopback executor is restricted to disposable Windows IIS CI.");
        if (accepted is not null) throw new InvalidOperationException("Execution adapter is single-use.");
        _ = registry.RequireOwned(stage.Preparation.Workspace);
        var current = new IisEnvironmentInspector().Observe(stage.Plan.Bindings).Run();
        var artifacts = new DotnetArtifactBuilder(registry).ObserveArtifacts(stage.Preparation).Run();
        _ = Require(StagedInitialInstallation.Transform(new(stage.Plan, stage.Preparation, current, artifacts)));
        var host = new IisHostPrerequisiteInspector().Observe(stage.Plan).Run();
        _ = Require(HostPrerequisites.Transform(new(stage.Plan, host)));
        foreach (var target in stage.Plan.Applications)
        {
            RequireSite(target, stopped: true);
            var artifact = stage.Preparation.Applications.Single(a => a.Application == target.Application);
            if (VerifiedArtifactMaterializer.Overlaps(stage.Preparation.Workspace.Directory.Value, target.Destination.Value))
                throw new IOException("Installation destination overlaps the source workspace.");
            var materializer = new VerifiedArtifactMaterializer(artifact.Directory.Value, target.Destination.Value, artifact.Manifest);
            materializer.Preflight();
            materializers.Add(target.Application.Resource, materializer);
        }
        accepted = stage;
        return LanguageExt.Prelude.unit;
    });

    private IO<Unit> Copy(PlannedApplication target, PreparedApplication artifact) => IO.lift(() =>
    {
        RequireAccepted(target, artifact);
        RequireSite(target, stopped: true);
        materializers[target.Application.Resource].Copy();
        RequireSite(target, stopped: true);
        return LanguageExt.Prelude.unit;
    });

    private IO<Unit> Start(PlannedApplication target) => IO.lift(() =>
    {
        RequireAccepted(target);
        RequireSite(target, stopped: true);
        materializers[target.Application.Resource].VerifyInstalled();
        StartObject("apppool", "apppool.name", target.Pool.Value);
        StartObject("site", "site.name", target.Binding.Application.SiteName);
        RequireSite(target, stopped: false);
        return LanguageExt.Prelude.unit;
    });

    private IO<Unit> VerifyHealth(PlannedApplication target) => IO.lift(() =>
    {
        RequireAccepted(target);
        RequireSite(target, stopped: false);
        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false, UseProxy = false, UseCookies = false, UseDefaultCredentials = false
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < (healthTimeout ?? TimeSpan.FromSeconds(75)))
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, target.HealthAddress);
                using var response = client.Send(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    RequireSite(target, stopped: false);
                    if (IisEnvironmentInspector.Run(AppCmd, ["list", "wp", "/apppool.name:" + target.Pool.Value, "/text:WP.NAME"]).Trim() == "")
                        throw new InvalidOperationException("Health response has no observed worker in the authorized pool.");
                    return LanguageExt.Prelude.unit;
                }
            }
            catch (HttpRequestException) { }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { }
            if (cancellation.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(500)))
                cancellation.ThrowIfCancellationRequested();
        }
        throw new InvalidOperationException("The planned local IIS health endpoint did not return HTTP 200.");
    });

    private IO<Unit> Recover(StagedInitialInstallation stage) => IO.lift(() =>
    {
        if (accepted != stage) throw new InvalidOperationException("Recovery does not belong to this process's accepted attempt.");
        // Examine the whole set before deleting even the first owned file.
        foreach (var target in stage.Plan.Applications)
        {
            RequireSite(target, stopped: true);
            materializers[target.Application.Resource].ValidateRecovery();
        }
        foreach (var target in stage.Plan.Applications.Reverse())
        {
            RequireSite(target, stopped: true);
            materializers[target.Application.Resource].Recover();
        }
        foreach (var target in stage.Plan.Applications)
        {
            RequireSite(target, stopped: true);
            if (Directory.EnumerateFileSystemEntries(target.Destination.Value).Any())
                throw new IOException("Recovery did not restore the initially empty destination.");
        }
        return LanguageExt.Prelude.unit;
    });

    private IO<Unit> Cleanup(PreparationWorkspace workspace) => IO.lift(() =>
    {
        if (accepted?.Preparation.Workspace != workspace) throw new InvalidOperationException("Cleanup workspace is not the accepted one.");
        _ = registry.RequireOwned(workspace);
        registry.DeleteOwnedWorkspace(workspace);
        if (Directory.Exists(workspace.Directory.Value)) throw new IOException("Owned workspace cleanup was not verified.");
        return LanguageExt.Prelude.unit;
    });

    private void RequireAccepted(PlannedApplication target, PreparedApplication? artifact = null)
    {
        if (accepted is null || !accepted.Plan.Applications.Any(a => a == target) ||
            (artifact is not null && !accepted.Preparation.Applications.Any(a => a == artifact && a.Application == target.Application)))
            throw new InvalidOperationException("Effect target is not part of the accepted staged installation.");
    }

    private static void RequireSite(PlannedApplication target, bool stopped)
    {
        var site = target.Binding.Application.SiteName;
        var pool = target.Pool.Value;
        var address = new Uri(target.Binding.Address.Value);
        if (target.Binding.Application.VirtualPath != "/" || address.Scheme != "http" || address.Host != "127.0.0.1" ||
            address.AbsolutePath != "/" || pool != site || !site.StartsWith("AppPublisher-Lab-ci-", StringComparison.Ordinal) ||
            site.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            throw new InvalidOperationException("Only isolated fixture root sites with exact loopback HTTP bindings are supported.");
        string Query(params string[] args) => IisEnvironmentInspector.Run(AppCmd, args).Trim();
        var siteApps = IisEnvironmentInspector.Lines(Query("list", "app", "/site.name:" + site, "/text:APP.NAME"));
        var poolApps = IisEnvironmentInspector.Lines(Query("list", "app", "/apppool.name:" + pool, "/text:APP.NAME"));
        string app = site + "/";
        if (siteApps.Length != 1 || poolApps.Length != 1 || siteApps[0] != app || poolApps[0] != app)
            throw new IOException("IIS site or pool is not dedicated to the planned application.");
        var directories = IisEnvironmentInspector.Lines(Query("list", "vdir", "/app.name:" + app, "/text:VDIR.NAME"));
        if (directories.Length != 1 || directories[0] != app)
            throw new IOException("Unexpected virtual directories in the installation target.");
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Environment.ExpandEnvironmentVariables(
            Query("list", "vdir", app, "/text:physicalPath"))));
        if (!path.Equals(target.Destination.Value, StringComparison.OrdinalIgnoreCase) ||
            Query("list", "site", site, "/text:bindings") != $"http/127.0.0.1:{address.Port}:" ||
            !Query("list", "site", site, "/text:serverAutoStart").Equals("false", StringComparison.OrdinalIgnoreCase) ||
            !Query("list", "apppool", pool, "/text:autoStart").Equals("false", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Observed IIS path, binding or auto-start configuration differs from the accepted isolated target.");
        // A dedicated root site must not share or nest inside another site's
        // physical tree: that could expose copied content before our startup intent.
        foreach (var other in IisEnvironmentInspector.Lines(Query("list", "vdir", "/text:VDIR.NAME")))
        {
            if (other.Equals(app, StringComparison.OrdinalIgnoreCase)) continue;
            var otherPath = Environment.ExpandEnvironmentVariables(Query("list", "vdir", other, "/text:physicalPath"));
            if (!Path.IsPathFullyQualified(otherPath) || otherPath.Contains('%') ||
                VerifiedArtifactMaterializer.Overlaps(path, otherPath))
                throw new IOException("Another IIS virtual directory overlaps or cannot be resolved.");
        }
        VerifiedArtifactMaterializer.RequireUnlinkedDirectory(path);
        string expectedState = stopped ? "Stopped" : "Started";
        if (Query("list", "site", site, "/text:state") != expectedState ||
            Query("list", "apppool", pool, "/text:state") != expectedState ||
            (stopped && Query("list", "wp", "/apppool.name:" + pool, "/text:WP.NAME") != ""))
            throw new IOException("Observed IIS site, pool or worker state is not safe for the requested operation.");
    }

    private static void StartObject(string type, string property, string name)
    {
        var start = new ProcessStartInfo(AppCmd) { UseShellExecute = false, RedirectStandardOutput = true,
            RedirectStandardError = true, CreateNoWindow = true };
        foreach (var argument in new[] { "start", type, "/" + property + ":" + name }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Unable to request IIS startup.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        // Never kill a possibly active startup command or app migration.
        if (!process.WaitForExit(30_000)) throw new TimeoutException("IIS startup request outcome is uncertain.");
        _ = output.GetAwaiter().GetResult();
        _ = error.GetAwaiter().GetResult();
        if (process.ExitCode != 0) throw new IOException("IIS startup request failed.");
    }

    private static T Require<T>(Fin<T> result) => result.Match(Succ: value => value,
        Fail: error => throw new InvalidOperationException(error.ToString()));
}
