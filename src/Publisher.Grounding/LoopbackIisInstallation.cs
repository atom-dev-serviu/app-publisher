using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Work.Publications;
using Publisher.Work.Prerequisites.Features;

namespace Publisher.Grounding;

// Coordinated first installation on explicitly authorized dedicated local
// root sites. Local HTTP and trusted HTTPS only; general IIS/DNS/SNI layouts remain unsupported.
public sealed class LoopbackIisInstallation(PreparationWorkspaceRegistry registry, string profileRoot, string journalRoot,
    Func<StagedInitialInstallation, IO<Unit>> confirmOwnerConfiguration,
    CancellationToken cancellation = default, TimeSpan? healthTimeout = null)
{
    private readonly Dictionary<ApplicationResourceReference, VerifiedArtifactMaterializer> materializers = new();
    private StagedInitialInstallation? accepted;

    private static string AppCmd => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        "System32", "inetsrv", "appcmd.exe");

    public InstallationExecutionAlgebra CreateAlgebra(PublicationJournalAlgebra journal) => new(journal,
        Revalidate, Copy, Start, VerifyHealth, Recover, Cleanup, () => IO.lift(() => cancellation.IsCancellationRequested), ConfirmConfiguration);

    private IO<Unit> Revalidate(StagedInitialInstallation stage) => IO.lift(() =>
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess || stage.Plan.IisStatusAbsolved)
            throw new InvalidOperationException("Strict coordinated local IIS publication requires x64 Windows and verified IIS mode.");
        if (accepted is not null) throw new InvalidOperationException("Execution adapter is single-use.");
        _ = registry.RequireOwned(stage.Preparation.Workspace);
        var current = new IisEnvironmentInspector().Observe(stage.Plan.Bindings).Run();
        var artifacts = new DotnetArtifactBuilder(registry).ObserveArtifacts(stage.Preparation).Run();
        _ = Require(StagedInitialInstallation.Transform(new(stage.Plan, stage.Preparation, current, artifacts)));
        _ = Require(CheckStagedPrerequisites.Get(new(stage)).Run(new StagedPrerequisiteInspector().CreateAlgebra()));
        foreach (var target in stage.Plan.Applications)
        {
            RequireSite(target, stopped: true);
            var artifact = stage.Preparation.Applications.Single(a => a.Application == target.Application);
            if (new[] { stage.Preparation.Workspace.Directory.Value, profileRoot, journalRoot }
                .Any(path => VerifiedArtifactMaterializer.Overlaps(path, target.Destination.Value)))
                throw new IOException("Installation destination overlaps Publisher-owned storage.");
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

    private IO<Unit> ConfirmConfiguration(StagedInitialInstallation stage) => IO.lift(() =>
    {
        if (accepted != stage) throw new InvalidOperationException("Configuration handoff is not part of the accepted attempt.");
        foreach (var target in stage.Plan.Applications)
        {
            RequireSite(target, stopped: true);
            materializers[target.Application.Resource].VerifyInstalled();
        }
        cancellation.ThrowIfCancellationRequested();
        confirmOwnerConfiguration(stage).Run();
        cancellation.ThrowIfCancellationRequested();
        foreach (var target in stage.Plan.Applications)
        {
            RequireSite(target, stopped: true);
            materializers[target.Application.Resource].VerifyAfterConfiguration(stage.Preparation.Environment);
        }
        _ = Require(CheckStagedPrerequisites.Get(new(stage)).Run(new StagedPrerequisiteInspector().CreateAlgebra()));
        return LanguageExt.Prelude.unit;
    });

    private IO<Unit> Start(PlannedApplication target) => IO.lift(() =>
    {
        RequireAccepted(target);
        RequireSite(target, stopped: true);
        materializers[target.Application.Resource].VerifyAfterConfiguration(accepted!.Preparation.Environment);
        StartObject("apppool", "apppool.name", target.Pool.Value);
        StartObject("site", "site.name", target.Binding.Application.SiteName);
        RequireSite(target, stopped: false);
        return LanguageExt.Prelude.unit;
    });

    private IO<Unit> VerifyHealth(PlannedApplication target) => IO.lift(() =>
    {
        RequireAccepted(target);
        RequireSite(target, stopped: false);
        using var handler = CreateHealthHandler(target.HealthAddress);
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < (healthTimeout ?? TimeSpan.FromSeconds(75)))
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, target.HealthAddress);
                request.Version = HttpVersion.Version11;
                request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
                using var response = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation).GetAwaiter().GetResult();
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    RequireSite(target, stopped: false, requireWorker: true);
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

    internal static SocketsHttpHandler CreateHealthHandler(Uri address)
    {
        // Preserve the HTTPS host name for TLS validation while forcing TCP
        // to the exact IPv4 loopback interface observed in IIS. No DNS/proxy
        // redirection, alternate endpoint, certificate validation override or cookies.
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseProxy = false, UseCookies = false, Credentials = null,
            ConnectCallback = async (context, token) =>
            {
                if (!context.DnsEndPoint.Host.Equals(address.IdnHost, StringComparison.OrdinalIgnoreCase) ||
                    context.DnsEndPoint.Port != address.Port)
                    throw new IOException("Health connection differs from the authorized local endpoint.");
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, address.Port), token);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch { socket.Dispose(); throw; }
            }
        };
        handler.SslOptions.CertificateRevocationCheckMode = X509RevocationMode.Online;
        return handler;
    }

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

    private static bool SafeName(string value) => value.Length is > 0 and <= 128 &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ' ');

    internal static bool IsSupportedBase(Uri address) => address.IsAbsoluteUri && address.AbsolutePath == "/" &&
        string.IsNullOrEmpty(address.UserInfo) && string.IsNullOrEmpty(address.Query) && string.IsNullOrEmpty(address.Fragment) &&
        ((address.Scheme == "http" && address.Host == "127.0.0.1") ||
         (address.Scheme == "https" && address.Host is "localhost" or "127.0.0.1"));

    internal static void RequireSite(PlannedApplication target, bool stopped, bool requireWorker = false)
    {
        var site = target.Binding.Application.SiteName;
        var pool = target.Pool.Value;
        var address = new Uri(target.Binding.Address.Value);
        if (target.Binding.Application.VirtualPath != "/" || !IsSupportedBase(address) || !SafeName(site) || !SafeName(pool))
            throw new InvalidOperationException("Coordinated publication supports dedicated root sites with exact IPv4 loopback HTTP or trusted HTTPS bindings and simple IIS names. Use explicit manual mode for other layouts.");
        VerifiedArtifactMaterializer.RequireUnlinkedDirectory(target.Destination.Value);
        using var resource = typeof(LoopbackIisInstallation).Assembly.GetManifestResourceStream("Publisher.Grounding.VerifyIsolatedIisTarget.ps1")
            ?? throw new IOException("Embedded target observation is missing.");
        using var reader = new StreamReader(resource);
        var powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32",
            "WindowsPowerShell", "v1.0", "powershell.exe");
        var start = new ProcessStartInfo(powershell) { UseShellExecute = false, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand",
            Convert.ToBase64String(Encoding.Unicode.GetBytes(reader.ReadToEnd())) }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Unable to observe isolated IIS target.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.StandardInput.Write(JsonSerializer.Serialize(new
        {
            Site = site, Pool = pool, Path = target.Destination.Value, Port = address.Port, Scheme = address.Scheme,
            Stopped = stopped, RequireWorker = requireWorker
        }));
        process.StandardInput.Close();
        if (!process.WaitForExit(30_000))
        {
            process.Kill(entireProcessTree: true); // read-only observation, not startup
            process.WaitForExit();
            throw new TimeoutException("IIS target observation timed out.");
        }
        string status = stdout.GetAwaiter().GetResult().Trim();
        string diagnostic = stderr.GetAwaiter().GetResult().Trim();
        bool https = address.Scheme == "https";
        const string successPrefix = "IIS_TARGET_VERIFIED";
        bool recognized = https ? status.StartsWith(successPrefix + " ", StringComparison.Ordinal)
            && status.Length == successPrefix.Length + 1 + 40 : status == successPrefix;
        if (process.ExitCode != 0 || !recognized)
        {
            // The fixed script emits only stage labels. Never echo arbitrary process output.
            string[] stages = ["parse", "load IIS administration", "local configuration", "dedicated site and pool",
                "binding and auto-start", "physical path", "foreign virtual directories", "site pool and worker state"];
            string phase = stages.FirstOrDefault(s => diagnostic == "IIS target observation failed: " + s) ?? "unknown";
            throw new IOException("IIS target observation failed at " + phase + ".");
        }
        if (https)
            LocalHttpsCertificateInspector.RequireTrusted(Require(LocalHttpsCertificateReference.Transform(new(status[(successPrefix.Length + 1)..]))), address.Host);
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
