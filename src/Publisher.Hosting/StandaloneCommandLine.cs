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
        if (args.Length < 7 || args[0] != "install")
            return Fail("Usage: install NAME TAG ENV --root WINDOWS_PATH --first-port PORT [--https-certificate-thumbprint=THUMBPRINT] [--apply | --reconcile-attempt=GUID].");
        var options = args.Skip(4).ToArray();
        bool apply = options.Contains("--apply");
        var reconcile = options.Where(s => s.StartsWith("--reconcile-attempt=", StringComparison.Ordinal)).ToArray();
        Guid attempt = Guid.Empty;
        if (reconcile.Length > 1 || (reconcile.Length == 1 &&
            (apply || !Guid.TryParse(reconcile[0]["--reconcile-attempt=".Length..], out attempt) ||
             attempt == Guid.Empty)))
            return Fail("Reconciliation requires one valid --reconcile-attempt=GUID, without --apply.");
        var root = options.Where((v, i) => i > 0 && options[i - 1] == "--root").ToArray();
        var ports = options.Where((v, i) => i > 0 && options[i - 1] == "--first-port").ToArray();
        var cert = options.Where(s => s.StartsWith("--https-certificate-thumbprint=", StringComparison.Ordinal)).ToArray();
        if (root.Length != 1 || ports.Length != 1 || cert.Length > 1 ||
            options.Count(x => x == "--root") != 1 || options.Count(x => x == "--first-port") != 1 ||
            options.Count(x => x == "--apply") > 1 ||
            options.Length != 4 + (apply ? 1 : 0) + cert.Length + reconcile.Length ||
            !int.TryParse(ports[0], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var port))
            return Fail("Specify --root and --first-port, with optional --apply and HTTPS certificate reference. Authentication is prompted automatically.");
        var certificate = cert.Length == 0
            ? Fin.Succ(Option<LocalHttpsCertificateReference>.None)
            : LocalHttpsCertificateReference.Transform(new(cert[0]["--https-certificate-thumbprint=".Length..]))
                .Map(c => LanguageExt.Prelude.Some(c));
        var parsed = from repository in ResolveCompositionRepository(args[1])
                     from tag in PublicationTag.Transform(new(args[2]))
                     from environment in DeploymentEnvironment.Transform(new(args[3]))
                     from destination in WindowsInstallDirectory.Transform(new(root[0]))
                     from first in LaboratoryPort.Transform(new(port))
                     from https in certificate
                     select (repository, tag, environment, destination, first, https);
        return parsed.Match(Succ: request =>
        {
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
                    repo => Capture(new GitTagReader(token).Read(repo), "Git tag discovery: " + repo.Value),
                    version => Capture(new TaggedCompositionInspector(token).Inspect(version), "Pinned source inspection: " + version.Repository.Value));
                var runtime = new StandaloneInspectionAlgebra(source,
                    plan => Capture(new StandaloneIisInspector().Observe(plan), "IIS observation"));
                var inspection = new InspectStandaloneDifferentialInstallation.Request(request.repository, request.tag,
                    request.environment, request.destination, request.first, request.https);
                if (reconcile.Length == 1)
                {
                    var recovery = new StandaloneReconciliationAlgebra(runtime, (candidate, id) => Capture(StandaloneIisInstaller.ReconcileBeforeProvisioning(candidate, id), "Attempt reconciliation"));
                    return ReconcileStandaloneAttempt.Get(new(inspection, attempt)).Run(recovery).Match(
                        Succ: result =>
                        {
                            output.WriteLine($"Attempt {result.AttemptId:D} closed without installation. No deployment state was created by recovery.");
                            output.WriteLine("Run a fresh preview before a separate --apply. Existing installations and source workspaces were not modified.");
                            return 0;
                        },
                        Fail: _ => OperationalFailure("Reconciliation refused: verify the exact attempt, pinned source, phase history and current IIS/disk state."));
                }
                if (apply)
                {
                    var installer = new StandaloneIisInstaller(false, settings =>
                    {
                        output.WriteLine("IIS sites and application artifacts were provisioned. Configure owner-managed settings in a separate terminal/editor:");
                        foreach (var setting in settings) output.WriteLine("  " + setting);
                        output.WriteLine("Application startup is blocked until confirmation. Type CONFIGURED to continue; any other input leaves the journal unresolved.");
                        return string.Equals((input ?? Console.In).ReadLine(), "CONFIGURED", StringComparison.Ordinal);
                    }, token: token, nugetCredentials: nuget);
                    var execution = new StandaloneExecutionAlgebra(runtime,
                        plan => Capture(installer.Install(plan), "Initial installation", true),
                        candidate => Capture(installer.InstallDifferential(candidate), "Differential installation", true));
                    return ExecuteStandaloneDifferentialInstallation.Get(new(inspection)).Run(execution).Match(
                        Succ: result =>
                        {
                            output.WriteLine($"Standalone installation completed and verified. Attempt: {result.AttemptId:D}");
                            return 0;
                        },
                        Fail: _ => OperationalFailure($"Standalone installation rejected during {stage}; run preview for target conditions."));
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
