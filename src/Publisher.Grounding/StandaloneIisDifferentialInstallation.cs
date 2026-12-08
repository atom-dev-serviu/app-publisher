using System.Collections.Immutable;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

// This partial shares only verified pure creation primitives with the existing
// Standalone installer. All mutations target the selected *new* applications.
// Previously installed Compositions keep their own manifests, journals,
// settings, IIS sites, workers and port bindings.
public sealed partial class StandaloneIisInstaller
{
    public IO<Guid> InstallDifferential(StandaloneDifferentialCandidate candidate) =>
        candidate.AllCreation
            ? Install(candidate.Plan)
            : IO.lift(() => InstallDifferentialCore(candidate));

    private Guid InstallDifferentialCore(StandaloneDifferentialCandidate candidate)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new PlatformNotSupportedException("Selective Standalone IIS installation requires x64 Windows.");
        if (candidate.HasBlocks || !candidate.RequiresChanges || candidate.AllCreation)
            throw new InvalidOperationException("Selective Standalone installation needs verified conserved targets and at least one new target.");

        var plan = candidate.Plan;
        plan.HttpsCertificate.Match(
            Some: certificate => { LocalHttpsCertificateInspector.RequireTrusted(certificate, "localhost"); return true; },
            None: () => true);

        // No journal or target mutation before this safety check.
        RequireDifferentialCandidate(candidate);
        using var journal = StandalonePublicationJournal.Open(plan); // Exclusive root lock for the entire attempt.
        var registry = differentialRegistryFactory?.Invoke() ??
            new PreparationWorkspaceRegistry(token: differentialToken,
                useGitCredentialManager: differentialUseGcm);
        var newTargets = candidate.Selected.ToArray();
        var retained = candidate.Conserved.ToArray();
        var committed = false;
        try
        {
            RequireDifferentialCandidate(candidate);
            var originals = ObserveConservedFiles(retained, plan.Environment);
            VerifyConserved(candidate, originals);
            // A legacy successful journal can establish a baseline without
            // touching the four existing IIS services. Never treat the
            // persisted state as a substitute for the observations above.
            var ledger = FileVerifiedInstallationLedger.Read(plan.Root.Value);
            if (ledger.HeadId is null)
            {
                FileVerifiedInstallationLedger.Append(plan.Root.Value,
                    plan.Composition.Version.Repository.Value, plan.Composition.Version.Tag.Value,
                    plan.Composition.Version.TargetObject.Value,
                    retained.Select(ToVerifiedEntry).ToArray(), baseline: true);
                journal.Record("ExistingBaselineVerified");
            }
            else if (retained.Any(target =>
                !ledger.Participants.TryGetValue(target.SiteName, out var recorded) ||
                recorded != ToVerifiedEntry(target)))
                throw new IOException("Current verified state ledger does not cover conserved IIS installations.");

            if (newTargets.Any(t => ledger.Participants.ContainsKey(t.SiteName)))
                throw new IOException("A new target is already present in the verified state ledger.");

            journal.Record("PreparationStarted");
            var observedWorkspace = registry.Acquire(plan.Composition.Version).Run();
            var workspace = Require(PreparationWorkspace.Transform(new(plan.Composition.Version, observedWorkspace)));
            if (workspace.Composition != plan.Composition)
                throw new IOException("Pinned checkout differs from the accepted standalone Composition.");
            journal.Record("PinnedSourceAcquired");

            var builder = new DotnetArtifactBuilder(registry, generateEnvironmentTemplate: true,
                nugetCredentials: differentialNuGetCredentials);
            var prepared = new Dictionary<string, PreparedApplication>(StringComparer.OrdinalIgnoreCase);
            foreach (var target in newTargets)
            {
                journal.Record("ArtifactRestoreStarted", target.SiteName);
                builder.Restore(workspace, target.Application, plan.Environment).Run();
                journal.Record("ArtifactBuildStarted", target.SiteName);
                builder.Build(workspace, target.Application, plan.Environment).Run();
                journal.Record("ArtifactPublishStarted", target.SiteName);
                var output = builder.Publish(workspace, target.Application, plan.Environment).Run();
                prepared.Add(target.SiteName,
                    Require(PreparedApplication.Transform(new(workspace, target.Application, plan.Environment, output))));
                journal.Record("ArtifactPrepared", target.SiteName);
            }
            journal.Record("Prepared");

            // Build duration is unbounded relative to IIS state. Repeat the
            // entire verified candidate and conserved hash/health checks.
            RequireDifferentialCandidate(candidate);
            VerifyConserved(candidate, originals);
            foreach (var target in newTargets)
            {
                var bytes = prepared[target.SiteName].Manifest.Files.Sum(f => (decimal)f.Length);
                var available = new DriveInfo(Path.GetPathRoot(target.Destination.Value)!).AvailableFreeSpace;
                if (bytes > available)
                    throw new IOException("Insufficient free disk capacity for a selected standalone installation.");
            }

            journal.Record("ProvisioningStarted");
            ProvisionNewTargets(plan, newTargets);
            journal.Record("Provisioned");
            RequireNewTargetsProvisioned(plan, newTargets);
            VerifyConserved(candidate, originals);

            var materializers = new Dictionary<string, VerifiedArtifactMaterializer>(StringComparer.OrdinalIgnoreCase);
            foreach (var target in newTargets)
            {
                var artifact = prepared[target.SiteName];
                var materializer = new VerifiedArtifactMaterializer(
                    artifact.Directory.Value, target.Destination.Value, artifact.Manifest);
                materializer.Preflight();
                journal.Record("CopyStarted", target.SiteName);
                materializer.Copy();
                materializers.Add(target.SiteName, materializer);
                journal.Record("CopyVerified", target.SiteName);
            }

            journal.Record("ConfigurationHandoffStarted");
            var paths = newTargets.Select(t => Path.Combine(t.Destination.Value,
                $"appsettings.{plan.Environment.Value}.json")).ToArray();
            if (!differentialConfigurationHandoff(paths))
                throw new OperationCanceledException("Owner declined selected configuration handoff.");
            foreach (var target in newTargets)
                materializers[target.SiteName].VerifyAfterConfiguration(plan.Environment);
            journal.Record("ConfigurationConfirmed");

            foreach (var target in newTargets)
            {
                journal.Record("StartRequested", target.SiteName);
                StartObject("apppool", "apppool.name", target.Pool.Value);
                StartObject("site", "site.name", target.SiteName);
                VerifyHealth(target);
                journal.Record("HealthVerified", target.SiteName);
            }
            foreach (var target in newTargets) VerifyHealth(target);
            VerifyConserved(candidate, originals);

            journal.Record("AutoStartFinalizationStarted");
            FinalizeNewTargets(plan, newTargets);
            journal.Record("AutoStartFinalized");
            RequireNewTargetsFinalized(plan, newTargets);
            foreach (var target in newTargets) VerifyHealth(target);
            VerifyConserved(candidate, originals);

            journal.Record("ManifestWriting");
            foreach (var target in newTargets)
                WriteInstalledManifest(plan, target, journal.Id);
            VerifyNewManifests(plan, newTargets, journal.Id);
            foreach (var target in retained)
                journal.Record("ConservedVerified", target.SiteName);

            journal.Record("WorkspaceCleanupStarted");
            registry.DeleteOwnedWorkspaces();
            journal.Record("WorkspaceCleanupVerified");
            VerifyConserved(candidate, originals);
            journal.Record("Succeeded");

            // The observer refuses manifest provenance until Succeeded is
            // durable. Prove all targets now resolve as conserved.
            var final = new StandaloneIisInspector().Observe(plan).Run();
            var resulting = Require(StandaloneDifferentialCandidate.Transform(new(plan, final)));
            if (!resulting.AllConserved)
                throw new IOException("Final selected manifests or formerly conserved installations are not verified.");
            foreach (var target in plan.Targets) VerifyHealth(target);
            committed = true;
            FileVerifiedInstallationLedger.Append(plan.Root.Value,
                plan.Composition.Version.Repository.Value, plan.Composition.Version.Tag.Value,
                plan.Composition.Version.TargetObject.Value,
                newTargets.Select(ToVerifiedEntry).ToArray());
            return journal.Id;
        }
        catch (Exception failure)
        {
            if (committed)
                throw new IOException("Differential installation and origin journal succeeded, but verified state ledger write failed. Explicit ledger reconciliation is required; do not rerun the installation.", failure);
            var phase = journal.LastPhase;
            var details = failure is PreparationCommandFailedException buildFailure ? buildFailure.Message : "";
            var diagnosticStatus = "";
            // Do not let a diagnostic write failure mask the original failure.
            if (failure is PreparationCommandFailedException preparationFailure)
                try { journal.RecordDiagnostic(preparationFailure.Diagnostic); diagnosticStatus = " Diagnostic saved for this attempt."; }
                catch { diagnosticStatus = " Diagnostic persistence failed; use the information shown here."; }
            try { journal.Record("InterventionRequired"); } catch { /* stop; journal uncertainty remains */ }
            var category = failure switch
            {
                PreparationCommandFailedException build => build.Diagnostic.Failure,
                OperationCanceledException => "OwnerDeclined",
                TimeoutException => "Timeout",
                UnauthorizedAccessException => "AccessDenied",
                IOException => "IOFailure",
                InvalidDataException => "InvalidData",
                InvalidOperationException => "InvalidOperation",
                _ => "UnexpectedFailure"
            };
            throw new PublisherOperatorException($"Standalone attempt {journal.Id:D} failed after {phase} ({category}). {details}{diagnosticStatus} " +
                (journal.ProvisioningRequested ? "External effects may exist; reconcile IIS and disk before retry." :
                    "No Publisher IIS provisioning was requested; reobserve targets before retry."));
        }
    }

    private static void RequireDifferentialCandidate(StandaloneDifferentialCandidate accepted)
    {
        var plan = accepted.Plan;
        var current = new StandaloneIisInspector().Observe(plan).Run();
        if (!current.IsElevated || !current.DotnetSdkAvailable ||
            !current.AspNetCoreModuleAvailable || !current.HostingRuntimeAvailable)
            throw new IOException("Standalone differential execution requires elevated x64 IIS, ANCM, SDK and ASP.NET Core runtime.");
        var refreshed = Require(StandaloneDifferentialCandidate.Transform(new(plan, current)));
        if (refreshed.HasBlocks || !refreshed.RequiresChanges ||
            !refreshed.Decisions.Select(d => (d.Target.SiteName, d.Operation.Value))
                .SequenceEqual(accepted.Decisions.Select(d => (d.Target.SiteName, d.Operation.Value))))
            throw new IOException("Standalone installation state changed before the selected publication effects.");
        VerifiedArtifactMaterializer.RequireUnlinkedDirectory(plan.Root.Value);
    }

    private static void ProvisionNewTargets(StandaloneInstallationPlan plan,
        IReadOnlyList<StandaloneInstallationPlan.Target> selected)
    {
        var sites = selected.Select(t => new StandaloneProvisionSite(t.SiteName, t.Pool.Value,
            t.Destination.Value, new Uri(t.Address.Value).Port)).ToArray();
        var payload = JsonSerializer.Serialize(new StandaloneProvisionInput(plan.Root.Value,
            plan.HttpsCertificate.Match<string?>(Some: x => x.Value, None: () => null), sites),
            PublisherIisJson.Default.StandaloneProvisionInput);
        var observed = RunEmbeddedPowerShell("Publisher.Grounding.ProvisionStandaloneIis.ps1",
            payload, null);
        if (observed != "STANDALONE_IIS_CREATED")
            throw new IOException("New selective IIS provisioning lacked completion evidence.");
    }

    private static void FinalizeNewTargets(StandaloneInstallationPlan plan,
        IReadOnlyList<StandaloneInstallationPlan.Target> selected)
    {
        var request = new StandaloneIisInput(plan.Root.Value,
            selected.Select(t => new StandaloneIisTargetInput(t.SiteName, t.Destination.Value,
                new Uri(t.Address.Value).Port, new Uri(t.Address.Value).Scheme,
                plan.HttpsCertificate.Match<string?>(Some: x => x.Value, None: () => null))).ToArray());
        var payload = JsonSerializer.Serialize(request, PublisherIisJson.Default.StandaloneIisInput);
        var result = RunEmbeddedPowerShell("Publisher.Grounding.FinalizeStandaloneIis.ps1", payload, null);
        if (result != "STANDALONE_IIS_AUTOSTART_ENABLED")
            throw new IOException("Selective IIS auto-start finalization lacked completion evidence.");
    }

    private static void RequireNewTargetsProvisioned(StandaloneInstallationPlan plan,
        IReadOnlyList<StandaloneInstallationPlan.Target> selected)
    {
        var current = new StandaloneIisInspector().Observe(plan).Run();
        foreach (var target in selected)
        {
            var seen = current.Targets.Single(t => t.SiteName == target.SiteName);
            if (!seen.SiteExists || !seen.DirectoryExists || seen.Linked || !seen.DedicatedPool ||
                !seen.NoForeignApplications || !seen.BindingMatches || !seen.PoolConfigurationMatches ||
                seen.SiteAutoStart || seen.PoolAutoStart || seen.SiteStarted || seen.PoolStarted ||
                seen.IisPhysicalPath?.Equals(target.Destination.Value, StringComparison.OrdinalIgnoreCase) != true ||
                !string.Equals(seen.IisPool, target.Pool.Value, StringComparison.OrdinalIgnoreCase) ||
                Directory.EnumerateFileSystemEntries(target.Destination.Value).Any())
                throw new IOException("Provisioned new standalone target is not stopped, isolated or empty.");
        }
    }

    private static void RequireNewTargetsFinalized(StandaloneInstallationPlan plan,
        IReadOnlyList<StandaloneInstallationPlan.Target> selected)
    {
        var current = new StandaloneIisInspector().Observe(plan).Run();
        foreach (var target in selected)
        {
            var seen = current.Targets.Single(t => t.SiteName == target.SiteName);
            if (!seen.SiteExists || !seen.DirectoryExists || seen.Linked || !seen.DedicatedPool ||
                !seen.NoForeignApplications || !seen.BindingMatches || !seen.PoolConfigurationMatches ||
                !seen.SiteAutoStart || !seen.PoolAutoStart || !seen.SiteStarted || !seen.PoolStarted)
                throw new IOException("New standalone site did not preserve an isolated healthy auto-start configuration.");
        }
    }

    private static void VerifyNewManifests(StandaloneInstallationPlan plan,
        IReadOnlyList<StandaloneInstallationPlan.Target> selected, Guid attemptId)
    {
        foreach (var target in selected)
        {
            var path = Path.Combine(target.Destination.Value, "publisher.manifest.json");
            if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
                new FileInfo(path).Length > 16384)
                throw new IOException("Selected installation manifest is absent or linked.");
            using var data = JsonDocument.Parse(File.ReadAllBytes(path));
            var raw = data.RootElement;
            if (raw.GetProperty("schemaVersion").GetInt32() != 1 ||
                raw.GetProperty("attemptId").GetString() != attemptId.ToString("N") ||
                raw.GetProperty("repository").GetString() != target.Owner.Source.Repository.Value ||
                raw.GetProperty("commit").GetString() != target.Owner.Source.Commit.Value ||
                raw.GetProperty("version").GetString() != target.Owner.Tag.Value ||
                raw.GetProperty("source").GetProperty("composition").GetString() !=
                    plan.Composition.Version.Repository.Value ||
                raw.GetProperty("source").GetProperty("tag").GetString() !=
                    plan.Composition.Version.Tag.Value ||
                !raw.GetProperty("installationVerified").GetBoolean())
                throw new IOException("Selected artifact lacks verified standalone provenance.");
            VerifyHealth(target);
        }
    }

    // The previous Standalone installer has no artifact hash manifest. We can
    // establish non-interference during this attempt, NOT reconstruct the
    // historical byte identity of its original published artifact.
    private sealed record ConservedEntry(string RelativePath, string? Sha256);
    private static Dictionary<string, ImmutableArray<ConservedEntry>> ObserveConservedFiles(
        IReadOnlyList<StandaloneInstallationPlan.Target> retained, DeploymentEnvironment environment)
    {
        var evidence = new Dictionary<string, ImmutableArray<ConservedEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in retained)
        {
            VerifiedArtifactMaterializer.RequireUnlinkedDirectory(target.Destination.Value);
            var entries = ImmutableArray.CreateBuilder<ConservedEntry>();
            bool environmentFile = false, publisherManifest = false;
            void Traverse(string location)
            {
                foreach (var item in new DirectoryInfo(location).EnumerateFileSystemInfos())
                {
                    if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Linked retained installation content prevents selective publication.");
                    if (item is DirectoryInfo folder) { Traverse(folder.FullName); continue; }
                    if ((item.Attributes & FileAttributes.Device) != 0)
                        throw new IOException("Unexpected device entry in retained installation.");
                    var relative = Path.GetRelativePath(target.Destination.Value, item.FullName).Replace('\\','/');
                    bool isConfig = !relative.Contains('/') &&
                        (relative.Equals("appsettings.json", StringComparison.OrdinalIgnoreCase) ||
                         relative.StartsWith("appsettings.", StringComparison.OrdinalIgnoreCase) &&
                         relative.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
                    if (relative.Equals($"appsettings.{environment.Value}.json",
                        StringComparison.OrdinalIgnoreCase))
                        environmentFile = true;
                    if (relative.Equals("publisher.manifest.json", StringComparison.OrdinalIgnoreCase))
                        publisherManifest = true;
                    using var stream = isConfig ? null : File.OpenRead(item.FullName);
                    entries.Add(new(relative, isConfig ? null :
                        Convert.ToHexString(SHA256.HashData(stream!))));
                }
            }
            Traverse(target.Destination.Value);
            if (!environmentFile || !publisherManifest)
                throw new IOException("Conserved installation lacks its operator configuration or provenance manifest.");
            evidence.Add(target.SiteName, entries.OrderBy(e => e.RelativePath,
                StringComparer.OrdinalIgnoreCase).ToImmutableArray());
        }
        return evidence;
    }

    private static void VerifyConserved(StandaloneDifferentialCandidate candidate,
        Dictionary<string, ImmutableArray<ConservedEntry>> baseline)
    {
        var current = new StandaloneIisInspector().Observe(candidate.Plan).Run();
        var classification = Require(StandaloneDifferentialCandidate.Transform(new(candidate.Plan, current)));
        foreach (var target in candidate.Conserved)
        {
            var accepted = classification.Decisions.Single(d => d.Target.SiteName == target.SiteName);
            if (accepted.Operation != DifferentialOperationKind.Conserve)
                throw new IOException("Conserved IIS source provenance, binding or runtime state changed.");
            VerifyHealth(target);
        }
        var now = ObserveConservedFiles(candidate.Conserved.ToArray(), candidate.Plan.Environment);
        foreach (var (site, original) in baseline)
        {
            if (!now.TryGetValue(site, out var currentFiles) ||
                !original.SequenceEqual(currentFiles))
                throw new IOException("Conserved nonsecret files or configuration presence changed during publication.");
        }
    }
}
