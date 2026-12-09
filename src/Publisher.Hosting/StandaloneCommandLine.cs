using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;
using Publisher.Work.Sources;
using Publisher.Work.Sources.Features;
using Publisher.Work.Standalone;
using Publisher.Work.Standalone.Features;

namespace Publisher.Hosting;

// Standalone is independent of legacy profiles and deployment bindings.
// Apply requires fresh observation, journal admission and operator configuration handoff.
internal static class StandaloneCommandLine
{
    public static int Run(string[] args, TextWriter output, TextWriter error, TextReader? input = null)
    {
        int Fail(string message) { error.WriteLine(message); return 2; }
        if (args.Length < 4 || args[0] != "install")
            return Fail("Usage: install NAME TAG ENV [--root PATH] [--first-port PORT] [--git-path PATH] [--node-path PATH] [--https-certificate-thumbprint=THUMBPRINT] [--apply | --reconcile-attempt=GUID | --reconcile-ledger].");
        StandaloneLocalOptions local;
        try { local = StandaloneLocalOptions.Parse(args.Skip(4).ToArray(), true, Directory.GetCurrentDirectory()); }
        catch (PublisherOperatorException failure) { return Fail($"Rejected [{failure.Code}]: {failure.Message}"); }
        var apply = local.Apply;
        var certificate = local.Certificate is null
            ? Fin.Succ(Option<LocalHttpsCertificateReference>.None)
            : LocalHttpsCertificateReference.Transform(new(local.Certificate))
                .Map(c => LanguageExt.Prelude.Some(c));
        var parsed = from repository in ResolveCompositionRepository(args[1])
                     from tag in PublicationTag.Transform(new(args[2]))
                     from environment in DeploymentEnvironment.Transform(new(args[3]))
                     from first in LaboratoryPort.Transform(new(local.FirstPort))
                     from https in certificate
                     select (repository, tag, environment, destination: local.Root, first, https);
        return parsed.Match(Succ: request =>
        {
            local.Describe(output);
            // Credentials are entered via the console/stdin and never argv.
            var token = CommandLine.ReadSecret(input, "GitHub fine-grained PAT (hidden): ");
            if (!CommandLine.ValidSecret(token))
                return Fail("A nonempty GitHub fine-grained PAT is required.");
            using var nuget = apply
                ? CommandLine.ReadNuGetCredentials(["GitHub"], input) : null;
            if (apply && nuget is null)
                return Fail("Missing or invalid explicit GitHub Packages credentials.");
            // Composition roots use GitHub; existing owner projects call the same
            // registry serviu_private. Restore must authenticate both source names.
            if (apply && !nuget!.TryAddAlias("GitHub", "serviu_private"))
                return Fail("Could not prepare the private owner NuGet source alias.");
            PublisherOperatorException? safeFailure = null;
            string stage = "source/plan validation";
            IO<T> Capture<T>(IO<T> operation, string at, bool effectsPossible = false) => IO.lift(() =>
            {
                stage = at;
                try { return operation.Run(); }
                catch (Exception ex)
                {
                    safeFailure = FindOperatorFailure(ex) ?? new PublisherOperatorException(
                        $"{at} failed ({ex.GetType().Name}). " +
                        (effectsPossible ? "Inspect IIS and the current journal before retry." : "No Publisher deployment effects were requested by this stage."),
                        "ExecutionFailed", effectsPossible ? OperatorFailureDisposition.EffectsUncertain :
                            OperatorFailureDisposition.FailedWithoutProvisioning);
                    throw;
                }
            });
            int OperationalFailure(string fallback, bool effectsPossible = false) =>
                OperatorFailurePresentation.Write(error, safeFailure ?? new PublisherOperatorException(
                    fallback, "ExecutionFailed", effectsPossible ? OperatorFailureDisposition.EffectsUncertain :
                        OperatorFailureDisposition.Rejected));
            try
            {
                var source = new SourceDiscoveryAlgebra(
                    repo => Capture(new GitTagReader(token, tools: local.Tools).Read(repo), "Git tag discovery: " + repo.Value),
                    version => Capture(new TaggedCompositionInspector(token, tools: local.Tools).Inspect(version), "Pinned source inspection: " + version.Repository.Value));
                var runtime = new StandaloneInspectionAlgebra(source,
                    plan => Capture(new StandaloneIisInspector().Observe(plan), "IIS observation"));
                var inspection = new InspectStandaloneDifferentialInstallation.Request(request.repository, request.tag,
                    request.environment, request.destination, request.first, request.https);
                if (local.ReconcileLedger)
                {
                    var recovery = new StandaloneReconciliationAlgebra(runtime,
                        StandaloneIisInstaller.ReconcileBeforeProvisioning,
                        candidate => Capture(StandaloneIisInstaller.ReconcileLedger(candidate), "Ledger reconciliation"));
                    return ReconcileStandaloneLedger.Get(new(inspection)).Run(recovery).Match(
                        Succ: result =>
                        {
                            output.WriteLine(result.AddedParticipants == 0
                                ? "NoChangesRequired: all requested verified targets already have matching ledger entries."
                                : $"Succeeded: appended current reconciliation evidence for {result.AddedParticipants} previously unrecorded participants.");
                            output.WriteLine("No IIS installation, restart, configuration or migration was requested by reconciliation. Historical records were preserved.");
                            return 0;
                        },
                        Fail: _ => OperationalFailure("Ledger reconciliation refused: verify that all requested targets have matching successful provenance."));
                }
                if (local.ReconcileAttempt is Guid attempt)
                {
                    var recovery = new StandaloneReconciliationAlgebra(runtime, (candidate, id) => Capture(StandaloneIisInstaller.ReconcileBeforeProvisioning(candidate, id), "Attempt reconciliation"));
                    return ReconcileStandaloneAttempt.Get(new(inspection, attempt)).Run(recovery).Match(
                        Succ: result =>
                        {
                            output.WriteLine($"Attempt {result.AttemptId:D} closed without an attributed installation. Reconciliation requested no IIS or deployment changes.");
                            output.WriteLine("Run a fresh preview before a separate --apply. Existing installations and source workspaces were not modified.");
                            return 0;
                        },
                        Fail: _ => OperationalFailure("Reconciliation refused: verify exact attempt, pinned source and absent new targets. Only recognized preparation or HTTP pre-handoff history can be closed; configuration/startup and unknown effects require owner investigation."));
                }
                if (apply)
                {
                    var installer = new StandaloneIisInstaller(false, settings =>
                    {
                        output.WriteLine("IIS sites and application artifacts were provisioned. Configure owner-managed settings in a separate terminal/editor:");
                        foreach (var setting in settings) output.WriteLine("  " + setting);
                        output.WriteLine("Application startup is blocked until confirmation. Type CONFIGURED to continue; any other input leaves the journal unresolved.");
                        return string.Equals((input ?? Console.In).ReadLine(), "CONFIGURED", StringComparison.Ordinal);
                    }, token: token, nugetCredentials: nuget, tools: local.Tools,
                        reportWarning: message => error.WriteLine(message));
                    var execution = new StandaloneExecutionAlgebra(runtime,
                        plan => Capture(installer.Install(plan), "Initial installation", true),
                        candidate => Capture(installer.InstallDifferential(candidate), "Differential installation", true),
                        candidate => Capture(installer.VerifyConservedOnly(candidate), "Conserved target verification"));
                    return ExecuteStandaloneDifferentialInstallation.Get(new(inspection)).Run(execution).Match(
                        Succ: result =>
                        {
                            if (result.NoChangesRequired)
                                output.WriteLine("NoChangesRequired: all pinned targets were reverified; no installation attempt or ledger delta was created.");
                            else
                                output.WriteLine("Succeeded: Standalone installation completed and verified. Attempt: " +
                                    result.AttemptId.Match(Some: id => id.ToString("D"), None: () => "unavailable"));
                            return 0;
                        },
                        Fail: e => safeFailure is null && e.Message.StartsWith("Standalone plan blocked: ", StringComparison.Ordinal)
                            ? OperatorFailurePresentation.Write(error, new PublisherOperatorException(e.Message, "APP02"))
                            : OperationalFailure($"Standalone installation rejected during {stage}; run preview for target conditions."));
                }
                return InspectStandaloneDifferentialInstallation.Get(inspection).Run(runtime).Match(
                    Succ: result =>
                    {
                        var candidate = result.Candidate;
                        var version = candidate.Plan.Composition.Version;
                        output.WriteLine($"Verified Composition: {version.Repository.Value} {version.Tag.Value} {version.TargetObject.Value}");
                        foreach (var item in candidate.Decisions)
                            output.WriteLine($"{item.Target.SiteName}\t{item.Target.Owner.Source.Repository.Value}\t{item.Target.Owner.Source.Commit.Value}\t{item.Target.Destination.Value}\t{item.Target.Address.Value}\t{item.Operation.Value}\t{item.Explanation}");
                        output.WriteLine("Preview only; any conserved installations keep their original paths, ports, processes and origin manifests.");
                        if (candidate.AllConserved)
                        {
                            output.WriteLine("All pinned applications are verified as conserved; there is nothing to install.");
                            return 0;
                        }
                        return candidate.HasBlocks
                            ? OperatorFailurePresentation.Write(error, new PublisherOperatorException(
                                "Preview completed with blocked resources; see the conditions above. No install is authorized.", "APP02"))
                            : 0;
                    }, Fail: _ => OperationalFailure($"Standalone inspection rejected during {stage}; verify the requested tag, composition and target conditions."));
            }
            catch (Exception ex)
            {
                safeFailure ??= FindOperatorFailure(ex);
                return OperationalFailure($"Unexpected failure during {stage} ({ex.GetType().Name}). Inspect current evidence before retry.",
                    apply && stage.Contains("installation", StringComparison.OrdinalIgnoreCase));
            }
        }, Fail: e => Fail(e.ToString()));
    }

    private static PublisherOperatorException? FindOperatorFailure(Exception failure)
    {
        for (Exception? current = failure; current is not null; current = current.InnerException)
            if (current is PublisherOperatorException curated) return curated;
        return null;
    }

    // Internal deployment convention. NAME must be a bare, lowercase
    // composition prefix, never an arbitrary owner/repository or remote URL.
    internal static Fin<RepositoryReference> ResolveCompositionRepository(string name)
    {
        if (name.Length is < 1 or > 64 ||
            !name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')
            || name[0] == '-' || name[^1] == '-' || name.Contains("--", StringComparison.Ordinal))
            return Fin.Fail<RepositoryReference>("Invalid internal Composition name.");
        return RepositoryReference.Transform(new("atom-dev-serviu/" + name + "-composition"));
    }
}
