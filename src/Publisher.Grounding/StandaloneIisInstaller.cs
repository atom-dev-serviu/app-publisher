using System.Collections.Immutable;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using LanguageExt;
using Publisher.Spaces.Definitions;

namespace Publisher.Grounding;

// New installation only. Preflight happens twice, including immediately before
// provisioning. Every uncertain effect is journaled and never auto-rolled back.
public sealed partial class StandaloneIisInstaller(bool useGitCredentialManager,
    Func<IReadOnlyList<string>, bool> confirmOwnerConfiguration,
    Func<PreparationWorkspaceRegistry>? createRegistry = null,
    Action<string>? syntheticIisDiagnostic = null,
    string? token = null, NuGetBuildCredentials? nugetCredentials = null, PublisherToolchain? tools = null,
    Action<string>? reportWarning = null)
{
    private readonly bool differentialUseGcm = useGitCredentialManager;
    private readonly string? differentialToken = token;
    private readonly PublisherToolchain? differentialTools = tools;
    private readonly NuGetBuildCredentials? differentialNuGetCredentials = nugetCredentials;
    private readonly Func<IReadOnlyList<string>, bool> differentialConfigurationHandoff = confirmOwnerConfiguration;
    private readonly Func<PreparationWorkspaceRegistry>? differentialRegistryFactory = createRegistry;
    private readonly Action<string>? differentialIisDiagnostic = syntheticIisDiagnostic;
    private readonly Action<string>? workspaceWarning = reportWarning;

    public IO<Guid> Install(StandaloneInstallationPlan plan) => IO.lift(() => InstallCore(plan));

    public IO<Unit> VerifyConservedOnly(StandaloneDifferentialCandidate candidate) => IO.lift(() =>
    {
        if (!candidate.AllConserved)
            throw new PublisherOperatorException("No-change verification requires all targets to be conserved.", "APP02");
        StandalonePublicationJournal.VerifyUnderLock(candidate.Plan, () =>
        {
            var baseline = ObserveConservedFiles(candidate.Conserved.ToArray(), candidate.Plan.Environment);
            VerifyConserved(candidate, baseline);
            var ledger = FileVerifiedInstallationLedger.Read(candidate.Plan.Root.Value);
            if (candidate.Conserved.Any(target =>
                !ledger.Participants.TryGetValue(target.SiteName, out var recorded) ||
                recorded != ToVerifiedEntry(target)))
                throw new PublisherOperatorException(
                    "Conserved IIS resources and origin evidence were observed, but the verified installation ledger is incomplete or different. Reconcile the record; do not reinstall.",
                    "APP27", OperatorFailureDisposition.RecordIncomplete);
        });
        return LanguageExt.Prelude.unit;
    });

    public static IO<int> ReconcileLedger(StandaloneDifferentialCandidate candidate) => IO.lift(() =>
    {
        if (!candidate.AllConserved)
            throw new PublisherOperatorException("Ledger reconciliation requires every requested target to have verified installed provenance; no deployment is permitted.", "LED01");
        int added = 0;
        StandalonePublicationJournal.VerifyUnderLock(candidate.Plan, () =>
        {
            var plan = candidate.Plan;
            var baseline = ObserveConservedFiles(candidate.Conserved.ToArray(), plan.Environment);
            VerifyConserved(candidate, baseline);
            try
            {
                added = FileVerifiedInstallationLedger.ReconcileMissing(plan.Root.Value,
                    plan.Composition.Version.Repository.Value, plan.Composition.Version.Tag.Value,
                    plan.Composition.Version.TargetObject.Value, candidate.Conserved.Select(ToVerifiedEntry).ToArray());
            }
            catch (PublisherOperatorException) { throw; }
            catch (Exception ex) when (StandaloneAdmission.InvalidEvidence(ex) || ex is UnauthorizedAccessException)
            {
                throw new PublisherOperatorException("Ledger could not be read, validated or appended. Inspect the recorded state before retry; the reconciliation did not request IIS changes or startup.",
                    "LED03", OperatorFailureDisposition.RecordIncomplete);
            }
        });
        return added;
    });

    public static IO<Guid> ReconcileBeforeProvisioning(StandaloneDifferentialCandidate candidate, Guid attemptId) =>
        IO.lift(() => StandalonePublicationJournal.ReconcileBeforeProvisioning(candidate, attemptId,
            plan => new StandaloneIisInspector().Observe(plan).Run(), VerifyHealth));

    private Guid InstallCore(StandaloneInstallationPlan plan)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new PlatformNotSupportedException("Standalone IIS installation requires x64 Windows.");
        if (plan.HttpsCertificate.IsSome)
            plan.HttpsCertificate.Match(Some: certificate =>
            {
                LocalHttpsCertificateInspector.RequireTrusted(certificate, "localhost");
                return true;
            }, None: () => true);

        RequireCleanCandidate(plan);
        using var journal = StandalonePublicationJournal.Open(plan);
        var registry = createRegistry?.Invoke() ??
            new PreparationWorkspaceRegistry(token: token, useGitCredentialManager: useGitCredentialManager, tools: tools);
        var committed = false;
        try
        {
            var currentState = FileVerifiedInstallationLedger.Read(plan.Root.Value);
            if (plan.Targets.Any(t => currentState.Participants.ContainsKey(t.SiteName)))
                throw new IOException("A new target is already present in the verified state ledger.");
            journal.Record("PreparationStarted");
            var workspaceEvidence = registry.Acquire(plan.Composition.Version).Run();
            var workspace = Require(PreparationWorkspace.Transform(new(plan.Composition.Version, workspaceEvidence)));
            if (workspace.Composition != plan.Composition)
                throw new IOException("Verified source differs from the accepted standalone plan.");
            journal.Record("PinnedSourceAcquired");
            var builder = new DotnetArtifactBuilder(registry, generateEnvironmentTemplate: true,
                nugetCredentials: nugetCredentials, tools: tools);
            var prepared = new List<PreparedApplication>();
            foreach (var resource in plan.Composition.Topology.StartupOrder)
            {
                var application = plan.Composition.Topology.Applications.Single(a => a.Resource == resource);
                var siteName = plan.Targets.Single(t => t.Application.Resource == resource).SiteName;
                journal.Record("ArtifactRestoreStarted", siteName);
                builder.Restore(workspace, application, plan.Environment).Run();
                journal.Record("ArtifactBuildStarted", siteName);
                builder.Build(workspace, application, plan.Environment).Run();
                journal.Record("ArtifactPublishStarted", siteName);
                var observed = builder.Publish(workspace, application, plan.Environment).Run();
                prepared.Add(Require(PreparedApplication.Transform(new(workspace, application, plan.Environment, observed))));
                journal.Record("ArtifactPrepared", siteName);
            }
            var preparation = Require(PreparedComposition.Transform(new(workspace, plan.Environment,
                prepared.ToImmutableArray())));
            journal.Record("Prepared");

            // Source builds can take time. Never assume earlier observations
            // remain true at the point where external changes begin.
            RequireCleanCandidate(plan);
            journal.Record("ProvisioningStarted");
            Provision(plan);
            journal.Record("Provisioned");
            RequireProvisioned(plan);

            var materializers = new Dictionary<string, VerifiedArtifactMaterializer>(StringComparer.OrdinalIgnoreCase);
            foreach (var target in plan.Targets)
            {
                var artifact = preparation.Applications.Single(a => a.Application == target.Application);
                var materializer = new VerifiedArtifactMaterializer(artifact.Directory.Value,
                    target.Destination.Value, artifact.Manifest);
                materializer.Preflight();
                journal.Record("CopyStarted", target.SiteName);
                materializer.Copy();
                materializers.Add(target.SiteName, materializer);
                journal.Record("CopyVerified", target.SiteName);
            }

            journal.Record("ConfigurationHandoffStarted");
            var settings = plan.Targets.Select(t => Path.Combine(t.Destination.Value,
                $"appsettings.{plan.Environment.Value}.json")).ToArray();
            if (!confirmOwnerConfiguration(settings))
                throw new OperationCanceledException("Configuration handoff was not confirmed.");
            foreach (var target in plan.Targets)
                materializers[target.SiteName].VerifyAfterConfiguration(plan.Environment);
            journal.Record("ConfigurationConfirmed");

            foreach (var target in plan.Targets)
            {
                journal.Record("StartRequested", target.SiteName);
                StartObject("apppool", "apppool.name", target.Pool.Value);
                StartObject("site", "site.name", target.SiteName);
                VerifyHealth(target);
                journal.Record("HealthVerified", target.SiteName);
            }
            foreach (var target in plan.Targets) VerifyHealth(target);

            // Setup keeps both objects stopped until owner confirmation.
            // Persist automatic IIS restart only once health has passed.
            journal.Record("AutoStartFinalizationStarted");
            FinalizeAutoStart(plan);
            journal.Record("AutoStartFinalized");
            RequireFinalized(plan);
            foreach (var target in plan.Targets) VerifyHealth(target);
            journal.Record("AutoStartVerified");

            // Only publish installed provenance after all Hosting health
            // checks have passed, not after bytes were copied.
            journal.Record("ManifestWriting");
            foreach (var target in plan.Targets)
                WriteInstalledManifest(plan, target, journal.Id);
            RequireWrittenManifests(plan, journal.Id);

            WorkspaceCleanup.Complete(registry.DeleteOwnedWorkspaces, registry.ReleaseOwnedMappings,
                phase => journal.Record(phase), workspaceWarning, registry.PhysicalWorkspacePaths);
            // This is the commit point for installation evidence. A manifest
            // without this terminal journal event must remain unrecognized.
            journal.Record("Succeeded");
            RequireVerifiedInstallation(plan, journal.Id);
            foreach (var target in plan.Targets) VerifyHealth(target);
            committed = true;
            FileVerifiedInstallationLedger.Append(plan.Root.Value,
                plan.Composition.Version.Repository.Value, plan.Composition.Version.Tag.Value,
                plan.Composition.Version.TargetObject.Value,
                plan.Targets.Select(ToVerifiedEntry).ToArray());
            return journal.Id;
        }
        catch (Exception failure)
        {
            var mapped = true;
            try { registry.ReleaseOwnedMappings(); } catch { mapped = false; }
            var result = StandaloneFailure.FromAttempt(failure, journal.Id, journal.LastPhase, journal.LastTarget,
                journal.ProvisioningRequested, committed, journal.JournalPath,
                journal.RecordDiagnostic, () => journal.Record("InterventionRequired"));
            var paths = registry.PhysicalWorkspacePaths();
            var message = result.Message +
                (paths.Length == 0 ? "" : " Owned physical workspace locations: " + string.Join("; ", paths) + ".") +
                (mapped ? "" : " Warning [WKS08]: release of an owned virtual mapping could not be verified.");
            throw new PublisherOperatorException(message, result.Code, result.Disposition);
        }
    }

    // Storage projection. Installation authority remains the successful origin
    // journal plus manifests and independent live IIS/health observation.
    private static VerifiedInstallationEntry ToVerifiedEntry(StandaloneInstallationPlan.Target target) =>
        new(target.SiteName, target.Owner.Source.Repository.Value, target.Owner.Tag.Value,
            target.Owner.Source.Commit.Value, target.Destination.Value, target.Pool.Value,
            new Uri(target.Address.Value).Port, new Uri(target.Address.Value).Scheme);

    private static T Require<T>(Fin<T> value) =>
        value.Match(Succ: x => x, Fail: error => throw new InvalidOperationException(error.ToString()));

    private static PublisherOperatorException HostPrerequisiteFailure(Publisher.Spaces.Evidence.StandaloneIisObservation evidence)
    {
        var missing = new List<string>();
        if (!evidence.IsElevated) missing.Add("elevated execution");
        if (!evidence.IisAvailable) missing.Add("local IIS");
        if (!evidence.DotnetSdkAvailable) missing.Add(".NET SDK");
        if (!evidence.AspNetCoreModuleAvailable) missing.Add("IIS ASP.NET Core Module V2");
        if (!evidence.HostingRuntimeAvailable) missing.Add("ASP.NET Core 10 runtime");
        return new PublisherOperatorException("Unverified host prerequisites: " + string.Join(", ", missing) +
            ". No provisioning is authorized.", "APP11");
    }

    private static void RequireCleanCandidate(StandaloneInstallationPlan plan)
    {
        var observation = new StandaloneIisInspector().Observe(plan).Run();
        if (!observation.IsElevated || !observation.AspNetCoreModuleAvailable ||
            !observation.DotnetSdkAvailable || !observation.HostingRuntimeAvailable)
            throw HostPrerequisiteFailure(observation);
        var match = Require(StandaloneCoincidence.Transform(new(plan, observation)));
        if (!match.AllCreation)
            throw new PublisherOperatorException("One or more targets are not safe new-creation candidates. Run a fresh preview for resource-level conflicts.", "APP06");
        VerifiedArtifactMaterializer.RequireUnlinkedDirectory(plan.Root.Value);
    }

    private static void RequireProvisioned(StandaloneInstallationPlan plan)
    {
        var current = new StandaloneIisInspector().Observe(plan).Run();
        foreach (var target in plan.Targets)
        {
            var observed = current.Targets.Single(t => t.SiteName == target.SiteName);
            if (!observed.SiteExists || !observed.DirectoryExists || observed.Linked ||
                !observed.DedicatedPool || !observed.NoForeignApplications || !observed.BindingMatches ||
                !string.Equals(observed.IisPhysicalPath, target.Destination.Value, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(observed.IisPool, target.Pool.Value, StringComparison.OrdinalIgnoreCase) ||
                Directory.EnumerateFileSystemEntries(target.Destination.Value).Any() ||
                !observed.PoolConfigurationMatches || observed.SiteAutoStart || observed.PoolAutoStart ||
                observed.SiteStarted || observed.PoolStarted)
                throw new IOException("New IIS provisioning did not yield the expected stopped, empty, isolated destinations.");
        }
    }

    private static void RequireFinalized(StandaloneInstallationPlan plan)
    {
        var current = new StandaloneIisInspector().Observe(plan).Run();
        foreach (var target in plan.Targets)
        {
            var observed = current.Targets.Single(t => t.SiteName == target.SiteName);
            if (!observed.SiteExists || !observed.DirectoryExists || observed.Linked ||
                !observed.DedicatedPool || !observed.NoForeignApplications || !observed.BindingMatches ||
                !observed.PoolConfigurationMatches || !observed.SiteAutoStart || !observed.PoolAutoStart ||
                !observed.SiteStarted || !observed.PoolStarted ||
                !string.Equals(observed.IisPhysicalPath, target.Destination.Value,
                    StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(observed.IisPool, target.Pool.Value, StringComparison.OrdinalIgnoreCase))
                throw new IOException("IIS boot persistence was not verified for the owned started site and pool.");
        }
    }

    private void FinalizeAutoStart(StandaloneInstallationPlan plan)
    {
        var request = new StandaloneIisInput(plan.Root.Value,
            plan.Targets.Select(t => new StandaloneIisTargetInput(t.SiteName,
                t.Destination.Value, new Uri(t.Address.Value).Port, new Uri(t.Address.Value).Scheme,
                plan.HttpsCertificate.Match<string?>(Some: c => c.Value, None: () => null))).ToArray());
        var input = JsonSerializer.Serialize(request, PublisherIisJson.Default.StandaloneIisInput);
        var output = RunEmbeddedPowerShell("Publisher.Grounding.FinalizeStandaloneIis.ps1",
            input, syntheticIisDiagnostic);
        if (output != "STANDALONE_IIS_AUTOSTART_ENABLED")
            throw new IOException("IIS startup persistence has no verified completion evidence.");
    }

    private void Provision(StandaloneInstallationPlan plan)
    {
        var sites = plan.Targets.Select(t => new StandaloneProvisionSite(t.SiteName,
            t.Pool.Value, t.Destination.Value, new Uri(t.Address.Value).Port)).ToArray();
        var body = JsonSerializer.Serialize(new StandaloneProvisionInput(plan.Root.Value,
            plan.HttpsCertificate.Match<string?>(Some: c => c.Value, None: () => null), sites),
            PublisherIisJson.Default.StandaloneProvisionInput);
        var output = RunEmbeddedPowerShell("Publisher.Grounding.ProvisionStandaloneIis.ps1", body, syntheticIisDiagnostic);
        if (output != "STANDALONE_IIS_CREATED")
            throw new IOException("IIS provisioning did not produce confirmed success evidence.");
    }

    private static string RunEmbeddedPowerShell(string resource, string input,
        Action<string>? fixtureDiagnostic) =>
        StandalonePowerShell.Run(resource, input, 120_000,
            "Standalone IIS provisioning/finalization failed. No automatic cleanup.",
            fixtureDiagnostic);

    private void StartObject(string type, string property, string name)
    {
        var executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "inetsrv", "appcmd.exe");
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, RedirectStandardOutput = true,
            RedirectStandardError = true, CreateNoWindow = true
        };
        foreach (var option in new[] { "start", type, "/" + property + ":" + name })
            start.ArgumentList.Add(option);
        using var process = Process.Start(start) ?? throw new IOException("IIS startup unavailable.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30_000))
        {
            try { process.Kill(entireProcessTree: true); process.WaitForExit(); } catch { }
            throw new TimeoutException("IIS startup outcome is uncertain.");
        }
        string result = stdout.GetAwaiter().GetResult();
        string diagnostic = stderr.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            // Never expose IIS subprocess output in normal operator messages.
            // Only a disposable and explicitly enabled GitHub Actions IIS
            // fixture may capture these diagnostics through its injected sink.
            if (Environment.GetEnvironmentVariable("APP_PUBLISHER_TEST_IIS_EXECUTION") == "true" &&
                Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
                syntheticIisDiagnostic?.Invoke($"Synthetic IIS {type} startup failed (exit {process.ExitCode}): " +
                    (diagnostic.Length <= 2048 ? diagnostic : diagnostic[..2048]) + " / " +
                    (result.Length <= 512 ? result : result[..512]));
            throw new IOException("IIS startup failed.");
        }
    }

    private static void VerifyHealth(StandaloneInstallationPlan.Target target)
    {
        using var handler = LoopbackIisInstallation.CreateHealthHandler(target.HealthAddress);
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
        var watch = Stopwatch.StartNew();
        HttpStatusCode? lastStatus = null;
        while (watch.Elapsed < TimeSpan.FromSeconds(75))
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, target.HealthAddress);
                request.Version = HttpVersion.Version11;
                request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
                using var response = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead)
                    .GetAwaiter().GetResult();
                lastStatus = response.StatusCode;
                if (lastStatus == HttpStatusCode.OK) return;
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) { }
            Thread.Sleep(500);
        }
        throw new PublisherOperatorException($"Health verification failed for {target.SiteName}; endpoint: {target.HealthAddress}; " +
            (lastStatus is null ? "no HTTP response was obtained" : $"last observed HTTP status: {(int)lastStatus.Value}") +
            $"; elapsed {watch.ElapsedMilliseconds} ms; expected HTTP 200.",
            lastStatus is null ? "APP22" : "APP21", OperatorFailureDisposition.FailedWithoutProvisioning);
    }

    private static void WriteInstalledManifest(StandaloneInstallationPlan plan,
        StandaloneInstallationPlan.Target target, Guid attemptId)
    {
        var path = Path.Combine(target.Destination.Value, "publisher.manifest.json");
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteNumber("schemaVersion", 1);
            json.WriteString("attemptId", attemptId.ToString("N"));
            json.WriteString("repository", target.Owner.Source.Repository.Value);
            json.WriteString("version", target.Owner.Tag.Value);
            json.WriteString("commit", target.Owner.Source.Commit.Value);
            json.WriteBoolean("installationVerified", true);
            json.WriteStartObject("source");
            json.WriteString("composition", plan.Composition.Version.Repository.Value);
            json.WriteString("tag", plan.Composition.Version.Tag.Value);
            json.WriteEndObject();
            json.WriteEndObject();
            json.Flush();
        }
        stream.Flush(flushToDisk: true);
    }

    private static void RequireWrittenManifests(StandaloneInstallationPlan plan, Guid attemptId)
    {
        // Inspect each newly created manifest before committing the journal.
        // The IIS observer will intentionally refuse to recognize these
        // manifests until the Succeeded event has been durably recorded.
        foreach (var target in plan.Targets)
        {
            var path = Path.Combine(target.Destination.Value, "publisher.manifest.json");
            if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
                new FileInfo(path).Length > 16384)
                throw new IOException("New installation manifest is absent or not a regular bounded file.");
            using var data = JsonDocument.Parse(File.ReadAllBytes(path));
            var record = data.RootElement;
            if (record.GetProperty("schemaVersion").GetInt32() != 1 ||
                record.GetProperty("attemptId").GetString() != attemptId.ToString("N") ||
                record.GetProperty("repository").GetString() != target.Owner.Source.Repository.Value ||
                record.GetProperty("version").GetString() != target.Owner.Tag.Value ||
                record.GetProperty("commit").GetString() != target.Owner.Source.Commit.Value ||
                record.GetProperty("source").GetProperty("composition").GetString() !=
                    plan.Composition.Version.Repository.Value ||
                record.GetProperty("source").GetProperty("tag").GetString() !=
                    plan.Composition.Version.Tag.Value ||
                record.GetProperty("installationVerified").GetBoolean() != true)
                throw new IOException("New installation manifest provenance does not match the accepted source.");
            VerifyHealth(target);
        }
    }

    private static void RequireVerifiedInstallation(StandaloneInstallationPlan plan, Guid attemptId)
    {
        var current = new StandaloneIisInspector().Observe(plan).Run();
        var classified = Require(StandaloneCoincidence.Transform(new(plan, current)));
        if (classified.Items.Any(i => i.Kind != StandaloneCoincidenceKind.ExistingInstallationCandidate))
            throw new IOException("Installed manifests and IIS observations did not match.");
        foreach (var target in plan.Targets)
        {
            var manifest = current.Targets.Single(t => t.SiteName == target.SiteName).InstalledVersion;
            if (manifest is null || manifest.Commit != target.Owner.Source.Commit.Value ||
                manifest.Version != target.Owner.Tag.Value ||
                manifest.Composition != plan.Composition.Version.Repository.Value ||
                manifest.CompositionTag != plan.Composition.Version.Tag.Value ||
                !string.Equals(manifest.AttemptId, attemptId.ToString("N"), StringComparison.OrdinalIgnoreCase))
                throw new IOException("Installed version provenance differs from verified source.");
        }
    }
}

internal sealed record StandaloneProvisionSite(string Name, string Pool, string Path, int Port);
internal sealed record StandaloneProvisionInput(string Root, string? CertificateThumbprint,
    StandaloneProvisionSite[] Sites);
