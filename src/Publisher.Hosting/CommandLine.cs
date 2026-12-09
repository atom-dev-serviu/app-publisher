using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;
using Publisher.Work.Profiles.Features;
using Publisher.Work.Profiles;
using Publisher.Work.Sources;
using Publisher.Work.Compositions;
using Publisher.Work.Compositions.Features;
using Publisher.Work.Sources.Features;
using Publisher.Work.Planning;
using Publisher.Work.Planning.Features;
using Publisher.Work.Preparation;
using Publisher.Work.Preparation.Features;
using Publisher.Work.Laboratory;
using Publisher.Work.Laboratory.Features;
using Publisher.Work.Prerequisites;
using Publisher.Work.Prerequisites.Features;
using Publisher.Work.Publications.Features;

namespace Publisher.Hosting;

public static class CommandLine
{
    public static int Run(string[] args, TextWriter output, TextWriter error, string? profileDirectory = null, TextReader? input = null)
    {
        if (args is ["--version"])
        {
            var assembly = typeof(CommandLine).Assembly;
            var information = (System.Reflection.AssemblyInformationalVersionAttribute?)
                Attribute.GetCustomAttribute(assembly, typeof(System.Reflection.AssemblyInformationalVersionAttribute));
            output.WriteLine("App Publisher " + (information?.InformationalVersion ?? assembly.GetName().Version?.ToString() ?? "unknown"));
            return 0;
        }
        if (args.Length > 0 && args[0] == "workspace")
            return WorkspaceCommandLine.Run(args, output, error);
        if (args.Length > 0 && args[0] is "attempt" or "state")
            return StandaloneHistoryCommandLine.Run(args, output, error);
        if (args.Length > 0 && args[0] == "config")
            return StandaloneLocalOptions.InitializeConfig(args, output, error);
        if (args.Length > 0 && args[0] == "init")
            return ServiceInitCommandLine.Run(args, output, error, input);
        if (args.Length > 0 && args[0] == "install")
            return StandaloneCommandLine.Run(args, output, error, input);

        if (args.Length == 0 || (args.Length == 1 && args[0] is "--help" or "-h" or "help"))
        {
            output.WriteLine("App Publisher");
            output.WriteLine("Standalone defaults: current working directory is the root; .publisher/config.yaml supplies first-port, git-path and node-path. Explicit CLI options override file values.");
            output.WriteLine("Usage: app-publisher [--help | --version | workspace list | workspace release DRIVE: LEASE_GUID --confirm-stopped | attempt list [--root PATH] | attempt status GUID [--root PATH] | state list [--root PATH] | config init [--root PATH] | init TAG [--root PATH] [--first-port PORT] [--git-path PATH] [--node-path PATH] [--apply] | install NAME TAG ENV [--root PATH] [--first-port PORT] [--git-path PATH] [--node-path PATH] [--https-certificate-thumbprint=THUMBPRINT] [--apply | --reconcile-attempt=GUID | --reconcile-ledger] | scope | profile create NAME OWNER/REPO ENV [ENV] | profile generate NAME OWNER/REPO TAG CONFIG [--github-token-stdin | --github-gcm] [--apply] | profile get NAME | profile list | profile bind NAME ENV RESOURCE SITE VIRTUAL_PATH BASE_ADDRESS PHYSICAL_PATH POOL | profile bindings NAME ENV | version resolve PROFILE TAG [--github-token-stdin | --github-gcm] | composition inspect DIRECTORY | composition inspect-tag PROFILE TAG [--github-token-stdin | --github-gcm] | host check PROFILE TAG ENV [--github-token-stdin | --github-gcm] [--absolve-iis-status] | configuration generate PROFILE TAG ENV [--github-token-stdin | --github-gcm] | publication list | publication status ATTEMPT_ID | publication diff list | publication diff status ATTEMPT_ID | plan-diff PROFILE TAG ENV [--github-token-stdin] | prepare-diff PROFILE TAG ENV --github-token-stdin --nuget-credentials-stdin SOURCE | plan PROFILE TAG ENV [--github-token-stdin | --github-gcm] [--absolve-iis-status] | prepare PROFILE TAG ENV [--github-token-stdin | --github-gcm] [--nuget-credentials-stdin SOURCE]... | stage PROFILE TAG ENV [--github-token-stdin | --github-gcm] [--nuget-credentials-stdin SOURCE]... [--absolve-iis-status] | publish PROFILE TAG ENV --apply [--absolve-iis-status] [--github-token-stdin | --github-gcm] [--nuget-credentials-stdin SOURCE]... | lab bootstrap NAME OWNER/REPO TAG NEW_ROOT FIRST_PORT [--https-certificate-thumbprint=THUMBPRINT] [--github-token-stdin | --github-gcm] [--apply]]");
            return 0;
        }

        if (args.Length == 1 && args[0] == "scope")
        {
            output.WriteLine("Cut 01: initial installation of a Composition on prepared Windows/IIS infrastructure.");
            output.WriteLine("Acceptance: all participating Hosting health checks.");
            output.WriteLine("Status: manual file publication and coordinated local loopback IIS installation (HTTP or trusted HTTPS) with explicit owner configuration handoff. Other IIS layouts require manual mode.");
            return 0;
        }

        int Fail(string message) { error.WriteLine(message); return 2; }
        const string IisHint = "For IIS status failures only, retry with --absolve-iis-status to use manual IIS configuration. Other prerequisites still apply.";
        const string IisWarning = "WARNING: IIS status explicitly absolved. IIS availability, target binding, pools, module and startup are not certified; configure IIS manually. Physical destinations and .NET requirements remain mandatory.";
        int CheckFailure(string message, bool absolve) => Fail(message + (absolve ? "" : Environment.NewLine + IisHint));
        int Print(Profile p) { output.WriteLine($"{p.Name.Value}\t{p.Repository.Value}\t{string.Join(",", p.Environments.Select(e => e.Value))}"); return 0; }
        string JournalDirectory() => profileDirectory is null
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppPublisher", "journal")
            : Path.Combine(profileDirectory, "journal");
        // The differential journal is intentionally separate from the
        // initial-only listing, which fails closed on an unresolved diff.
        if (args is ["publication", "diff", "list"])
        {
            try
            {
                var records = new FileDifferentialPublicationJournal(JournalDirectory()).List().Run();
                if (records.IsEmpty) output.WriteLine("No recorded differential publication attempts.");
                foreach (var record in records)
                {
                    var state = record.CurrentState;
                    var last = state.Events.LastOrDefault()?.Kind.Value ?? "Opened";
                    output.WriteLine($"{state.Id.Value:D}\t{state.OpenedAt:O}\t{state.Manifest.Bindings.Profile.Value}\t{state.Manifest.Bindings.Environment.Value}\t{last}\t{(record.RecoveryVerified ? "Recovered" : record.Succeeded ? "Recorded success; reconciliation required" : "Unresolved: intervention or recovery required")}");
                }
                return 0;
            }
            catch (Exception) { return Fail("Differential journal unavailable or invalid; do not assume an empty publication history."); }
        }
        if (args is ["publication", "diff", "status", var rawDiffId])
        {
            if (!Guid.TryParse(rawDiffId, out var parsedId))
                return Fail("Invalid differential attempt identity.");
            try
            {
                var id = PublicationAttemptId.Transform(new(parsedId)).Match(
                    Succ: value => value, Fail: _ => throw new InvalidOperationException("Invalid attempt identity."));
                var found = new FileDifferentialPublicationJournal(JournalDirectory()).CreateAlgebra().Find(id).Run();
                return found.Match(
                    Some: record =>
                    {
                        var state = record.CurrentState;
                        var manifest = state.Manifest;
                        output.WriteLine($"Differential attempt: {state.Id.Value:D}; phase: {state.Events.LastOrDefault()?.Kind.Value ?? "Opened"}");
                        output.WriteLine($"Source: {manifest.Objective.Version.Repository.Value} {manifest.Objective.Version.Tag.Value}; commit: {manifest.Objective.Version.TargetObject.Value}");
                        output.WriteLine($"Profile: {manifest.Bindings.Profile.Value}; environment: {manifest.Bindings.Environment.Value}");
                        foreach (var target in manifest.Targets)
                            output.WriteLine($"{target.Application.Resource.Value}\t{target.Operation.Value}\t{target.RequiredCommit}\t{target.Identity.Destination}");
                        foreach (var entry in state.Events)
                            output.WriteLine($"{entry.ObservedAt:O}\t{entry.Kind.Value}\t{entry.Resource.Match(Some: r => r.Value, None: () => "-")}");
                        output.WriteLine(record.RecoveryVerified
                            ? "Bounded recovery recorded; verify the actual target state independently."
                            : record.Succeeded
                                ? "Historical success recorded. Differential planner integration is not implemented: reconcile before further publishing."
                                : "Unresolved attempt. Do not retry, delete installed files or change SQL without reconciliation.");
                        return 0;
                    },
                    None: () => Fail("Differential attempt not found."));
            }
            catch (Exception) { return Fail("Differential journal is invalid or unavailable; no state was inferred."); }
        }
        if (args is ["publication", "list"])
        {
            return ListPublicationAttempts.Get(new()).Run(new FilePublicationJournal(JournalDirectory()).CreateListingAlgebra()).Match(
                Succ: r =>
                {
                    if (r.Attempts.IsEmpty) output.WriteLine("No recorded publication attempts.");
                    foreach (var attempt in r.Attempts)
                    {
                        var s = attempt.CurrentState;
                        var complete = attempt.Succeeded || attempt.FilesPublished || attempt.RecoveryVerified;
                        output.WriteLine($"{s.Id.Value:D}\t{s.OpenedAt:O}\t{s.Manifest.Bindings.Profile.Value}\t{s.Manifest.Bindings.Environment.Value}\t{s.Manifest.Preparation.Workspace.Composition.Version.Tag.Value}\t{attempt.LastRecordedPhase}\t{(complete ? "Recorded terminal outcome" : "Unresolved: do not start another attempt")}");
                    }
                    return 0;
                }, Fail: _ => Fail("Publication history is unavailable or invalid; do not infer an empty journal."));
        }
        if (args is ["publication", "status", var rawId])
        {
            if (!Guid.TryParse(rawId, out var parsed)) return Fail("Invalid publication attempt identity.");
            var journalRoot = JournalDirectory();
            return PublicationAttemptId.Transform(new(parsed)).Match(Succ: id =>
                GetPublicationAttempt.Get(new(id)).Run(new FilePublicationJournal(journalRoot).CreateAlgebra()).Match(
                    Succ: r =>
                    {
                        var attempt = r.Attempt;
                        var state = attempt.CurrentState;
                        output.WriteLine($"Attempt: {state.Id.Value:D}; phase: {attempt.LastRecordedPhase}");
                        output.WriteLine($"Profile: {state.Manifest.Bindings.Profile.Value}; environment: {state.Manifest.Bindings.Environment.Value}");
                        var version = state.Manifest.Preparation.Workspace.Composition.Version;
                        output.WriteLine($"Source: {version.Repository.Value} {version.Tag.Value}; commit: {version.TargetObject.Value}");
                        output.WriteLine("Workspace (recorded): " + state.Manifest.Preparation.Workspace.Directory.Value);
                        output.WriteLine(state.Manifest.IisStatusAbsolved ? "Mode: manual files; IIS not verified" : "Mode: coordinated IIS");
                        foreach (var target in state.Manifest.Bindings.Bindings)
                            output.WriteLine($"Target: {target.Resource.Value}\t{target.Destination.Value}\t{target.Application.SiteName}{target.Application.VirtualPath}\t{target.Pool.Value}");
                        foreach (var e in state.Events)
                            output.WriteLine($"{e.ObservedAt:O}\t{e.Kind.Value}\t{e.Resource.Match(Some: resource => resource.Value, None: () => "-")}");
                        if (attempt.OwnerConfigurationMayHaveChanged)
                            output.WriteLine(attempt.ConfigurationConfirmed
                                ? "Owner configuration confirmation recorded; effective values were not inspected."
                                : "Configuration handoff began but confirmation is not recorded; preserve owner-managed files.");
                        if (attempt.FilesPublished)
                            output.WriteLine("Files published; IIS status absolved. Manual configuration/startup/health pending. Not a completed IIS installation.");
                        else if (!attempt.Succeeded && !attempt.RecoveryVerified)
                        {
                            output.WriteLine("No completed installation or verified recovery is recorded. Another publication is blocked by this history.");
                            if (attempt.StartupMayHaveOccurred)
                                output.WriteLine("Startup or migration effects cannot be ruled out. Do not automatically remove files or change the database.");
                            if (attempt.OwnerConfigurationMayHaveChanged)
                                output.WriteLine("Preserve owner-managed configuration. Do not read or copy it into diagnostic artifacts.");
                            output.WriteLine("Inspect the recorded targets and workspace under exclusive operator control. This status is historical; it does not verify current IIS state, process liveness or authorize recovery.");
                        }
                        return 0;
                    }, Fail: _ => Fail("Publication journal missing or invalid; do not infer a clean installation.")),
                Fail: e => Fail(e.ToString()));
        }
        if (args.Length >= 5 && args[0] == "host" && args[1] == "check")
        {
            var flags = args.Skip(5).ToArray();
            if (!ValidIisFlags(flags)) return Fail("Use at most one of --github-token-stdin or --github-gcm; --absolve-iis-status is optional.");
            bool absolve = flags.Contains("--absolve-iis-status");
            bool useGitCredentialManager = flags.Contains("--github-gcm");
            string? token = flags.Contains("--github-token-stdin") ? ReadSecret(input) : null;
            if (flags.Contains("--github-token-stdin") && !ValidSecret(token)) return Fail("A nonempty GitHub token is required.");
            if (absolve) error.WriteLine(IisWarning);
            try
            {
                var root = profileDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppPublisher", "profiles");
                var profiles = new FileProfileRegistry(root).CreateAlgebra();
                var sources = new SourceAlgebra(profiles, new GitTagReader(token, useGitCredentialManager).Read);
                var inspect = new SourceInspectionAlgebra(sources, new TaggedCompositionInspector(token, useGitCredentialManager).Inspect);
                var bindings = new FileBindingRegistry(root).CreateAlgebra(profiles);
                var planning = new PlanningAlgebra(inspect, bindings, absolve ? new PhysicalDestinationInspector().Observe : new IisEnvironmentInspector().Observe);
                var runtime = new HostPrerequisiteAlgebra(planning, new IisHostPrerequisiteInspector().Observe);
                var request = from p in ProfileName.Transform(new(args[2]))
                              from tag in PublicationTag.Transform(new(args[3]))
                              from env in DeploymentEnvironment.Transform(new(args[4]))
                              select new CheckHostPrerequisites.Request(p, tag, env, absolve);
                return request.Match(Succ: req => CheckHostPrerequisites.Get(req).Run(runtime).Match(
                    Succ: r => { output.WriteLine($"Host prerequisites observed for {r.Evidence.Plan.Applications.Count()} applications. No IIS or SQL changes. Application runtime compatibility and external configuration remain prerequisites."); return 0; },
                    Fail: e => CheckFailure(e.ToString(), absolve)), Fail: e => Fail(e.ToString()));
            }
            catch (Exception) { return CheckFailure("Host preflight failed. Check the profile, Git access, IIS and local permissions.", absolve); }
        }
        if (args.Length >= 6 && args[0] == "profile" && args[1] == "generate")
        {
            var flags = args.Skip(6).ToArray();
            if (flags.Any(f => f is not ("--apply" or "--github-token-stdin" or "--github-gcm")) ||
                flags.Distinct(StringComparer.Ordinal).Count() != flags.Length ||
                flags.Contains("--github-token-stdin") && flags.Contains("--github-gcm"))
                return Fail("Use --apply and at most one of --github-token-stdin or --github-gcm.");
            try
            {
                var config = ProfileGenerationFile.Read(args[5]);
                var request = from name in ProfileName.Transform(new(args[2]))
                              from repository in RepositoryReference.Transform(new(args[3]))
                              from tag in PublicationTag.Transform(new(args[4]))
                              select new GenerateProfile.Request(name, repository, tag, config);
                return request.Match(Succ: req =>
                {
                    bool authenticated = flags.Contains("--github-token-stdin");
                    bool useGitCredentialManager = flags.Contains("--github-gcm");
                    string? token = authenticated ? ReadSecret(input) : null;
                    if (authenticated && !ValidSecret(token)) return Fail("A nonempty GitHub token is required.");
                    var generated = GenerateFromSource(req, token, useGitCredentialManager);
                    token = null;
                    return generated.Match(Succ: response =>
                    {
                        var proposed = response.Profile;
                        output.WriteLine($"Verified source: {proposed.Composition.Version.Repository.Value} {proposed.Composition.Version.Tag.Value} {proposed.Composition.Version.TargetObject.Value}");
                        foreach (var set in proposed.Environments)
                            foreach (var binding in set.Bindings)
                                output.WriteLine($"{set.Environment.Value}\t{binding.Resource.Value}\t{binding.Application.SiteName}\t{binding.Application.VirtualPath}\t{binding.Address.Value}\t{binding.Destination.Value}\t{binding.Pool.Value}");
                        if (!flags.Contains("--apply"))
                        {
                            output.WriteLine("Preview only. No profile or IIS resources created.");
                            return 0;
                        }
                        var root = profileDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "AppPublisher", "profiles");
                        return RegisterGeneratedProfile.Get(new(proposed)).Run(new FileProfileRegistry(root).CreateGenerationAlgebra()).Match(
                            Succ: _ => { output.WriteLine("Complete profile registered. IIS is unchanged."); return 0; },
                            Fail: e => Fail(e.ToString()));
                    }, Fail: e => Fail(e.ToString()));
                }, Fail: e => Fail(e.ToString()));
            }
            catch (Exception) { return Fail("Profile generation failed. Check the configuration file, source and profile storage."); }
        }
        if (args.Length >= 7 && args[0] == "lab" && args[1] == "bootstrap")
        {
            var flags = args.Skip(7).ToArray();
            const string certificateFlag = "--https-certificate-thumbprint=";
            var certificateFlags = flags.Where(f => f.StartsWith(certificateFlag, StringComparison.Ordinal)).ToArray();
            if (certificateFlags.Length > 1 || flags.Any(f => f is not ("--apply" or "--github-token-stdin" or "--github-gcm") &&
                !f.StartsWith(certificateFlag, StringComparison.Ordinal)) ||
                (flags.Distinct(StringComparer.Ordinal).Count() != flags.Length ||
                 flags.Contains("--github-token-stdin") && flags.Contains("--github-gcm")))
                return Fail("Use --apply, optional --https-certificate-thumbprint, and at most one of --github-token-stdin or --github-gcm.");
            var certificate = certificateFlags.Length == 0
                ? Fin.Succ(Option<LocalHttpsCertificateReference>.None)
                : LocalHttpsCertificateReference.Transform(new(certificateFlags[0][certificateFlag.Length..]))
                    .Map(c => LanguageExt.Prelude.Some(c));
            if (certificate.IsFail) return Fail(certificate.Match(Succ: _ => "", Fail: e => e.ToString()));
            bool apply = flags.Contains("--apply");
            bool authenticated = flags.Contains("--github-token-stdin");
            bool useGitCredentialManager = flags.Contains("--github-gcm");
            if (!int.TryParse(args[6], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int port))
                return Fail("First port must be a decimal integer.");
            try
            {
                var root = profileDirectory ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppPublisher", "profiles");
                var profiles = new FileProfileRegistry(root).CreateAlgebra();
                var bindings = new FileBindingRegistry(root).CreateAlgebra(profiles);
                var request = from name in ProfileName.Transform(new(args[2]))
                              from repository in RepositoryReference.Transform(new(args[3]))
                              from profile in Profile.Transform(new(name, repository, [DeploymentEnvironment.Staging]))
                              from tag in PublicationTag.Transform(new(args[4]))
                              from destination in WindowsInstallDirectory.Transform(new(args[5]))
                              from first in LaboratoryPort.Transform(new(port))
                              from https in certificate
                              select new PlanLaboratoryProfile.Request(profile, tag, destination, first, https);
                return request.Match(Succ: req =>
                {
                    string? token = authenticated ? ReadSecret(input) : null;
                    if (authenticated && !ValidSecret(token)) return Fail("A nonempty GitHub token is required.");
                    // Credential lifetime is confined to source acquisition. Neither the
                    // resulting plan nor the IIS provisioning runtime contains the token.
                    var planned = PlanLaboratoryFromSource(req, token, useGitCredentialManager);
                    token = null;
                    return planned.Match(Succ: result =>
                    {
                        var plan = result.Plan;
                        output.WriteLine($"New local Staging laboratory profile: {plan.Profile.Name.Value}");
                        output.WriteLine($"Verified source: {plan.Composition.Version.Repository.Value} {plan.Composition.Version.Tag.Value} {plan.Composition.Version.TargetObject.Value}");
                        output.WriteLine("New root: " + plan.Root.Value);
                        if (plan.HttpsCertificate.IsSome) output.WriteLine("HTTPS uses an existing owner-managed trusted localhost certificate; no trust or certificate installation.");
                        foreach (var target in plan.Targets)
                            output.WriteLine($"{target.Application.Resource.Value}\t{target.Binding.Application.SiteName}\t{target.Destination.Value}\t{target.Binding.Address.Value}");
                        if (!apply)
                        {
                            output.WriteLine("Preview only. Temporary source checkout removed. No profile, destination files or IIS resources were created.");
                            return 0;
                        }
                        // The bootstrap runtime has no source or credential capabilities.
                        var runtime = new LaboratoryAlgebra(profiles, bindings, bindings, new LaboratoryIisProvisioner().Provision);
                        return BootstrapLaboratoryProfile.Get(new(plan)).Run(runtime).Match(
                            Succ: _ => { output.WriteLine("Local IIS resources and Publisher profile created. No applications deployed or started."); return 0; },
                            Fail: e => Fail(e.ToString() + " Inspect the displayed resources before retrying; partial creation is possible."));
                    }, Fail: e => Fail("Source inspection failed: " + e.ToString()));
                }, Fail: e => Fail(e.ToString()));
            }
            catch (Exception) { return Fail("Laboratory bootstrap failed. Check source access, local prerequisites and the displayed plan; inspect partial resources before retrying."); }
        }
        if (args is ["composition", "inspect", var directory])
        {
            try
            {
                var runtime = new CompositionAlgebra(new AppHostInspector().Inspect);
                return LocalSourceDirectory.Transform(new(Path.GetFullPath(directory))).Match(
                    Succ: source => DiscoverComposition.Get(new(source)).Run(runtime).Match(
                        Succ: response =>
                        {
                            output.WriteLine("Local inspection only — no verified revision or deployment authorization.");
                            foreach (var app in response.Topology.Applications)
                                output.WriteLine($"{app.Resource.Value}\t{app.Project.Value}\t{app.Health.Value}\tWaitFor: {string.Join(",", app.ApplicationWaits.Select(x => x.Value))}\tExternal: {string.Join(",", app.InfrastructureWaits.Select(x => x.Value))}");
                            output.WriteLine("Startup order: " + string.Join(" -> ", response.Topology.StartupOrder.Select(x => x.Value)));
                            return 0;
                        }, Fail: e => Fail(e.ToString())), Fail: e => Fail(e.ToString()));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            { return Fail("Composition inspection failed: " + ex.Message); }
        }
        if (args.Length is 5 or 6 && args[0] == "configuration" && args[1] == "generate")
        {
            if (args.Length == 6 && args[5] is not ("--github-token-stdin" or "--github-gcm")) return Fail("Use --github-token-stdin or --github-gcm.");
            var request = from p in ProfileName.Transform(new(args[2]))
                          from tag in PublicationTag.Transform(new(args[3]))
                          from env in DeploymentEnvironment.Transform(new(args[4]))
                          select new GenerateConfigurationTemplates.Request(p, tag, env);
            return request.Match(Succ: req =>
            {
                try
                {
                    bool useGitCredentialManager = args.Length == 6 && args[5] == "--github-gcm";
                    string? token = args.Length == 6 && args[5] == "--github-token-stdin" ? ReadSecret(input) : null;
                    if (args.Length == 6 && args[5] == "--github-token-stdin" && !ValidSecret(token)) return Fail("A nonempty GitHub token is required.");
                    var root = profileDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppPublisher", "profiles");
                    var profiles = new FileProfileRegistry(root).CreateAlgebra();
                    var sources = new SourceAlgebra(profiles, new GitTagReader(token, useGitCredentialManager).Read);
                    var runtime = new ConfigurationTemplateAlgebra(sources,
                        new TaggedCompositionInspector(token, useGitCredentialManager).ReadConfigurationDeclaration, new FileConfigurationTemplates(root).Create);
                    return GenerateConfigurationTemplates.Get(req).Run(runtime).Match(
                        Succ: r =>
                        {
                            output.WriteLine($"Generated {r.Contract.Applications.Count()} null-only configuration templates:");
                            output.WriteLine(r.Directory);
                            output.WriteLine("No build, IIS, SQL or effective settings were modified. The environment owner supplies and validates actual configuration.");
                            return 0;
                        }, Fail: e => Fail(e.ToString()));
                }
                catch (Exception) { return Fail("Configuration template generation failed. Check profile, source access, declaration and existing template directory."); }
            }, Fail: e => Fail(e.ToString()));
        }
        if (args.Length >= 4 && args[0] is "stage" or "publish")
        {
            var flags = args.Skip(4).ToArray();
            bool publish = args[0] == "publish";
            if (publish)
            {
                if (flags.Count(f => f == "--apply") != 1)
                    return Fail("Explicit --apply is required exactly once. Use --absolve-iis-status only for manual file publication.");
                if (!flags.Contains("--absolve-iis-status") && (input is not null || Console.IsInputRedirected))
                    return Fail("Coordinated local IIS publication requires an interactive terminal for owner configuration confirmation. Use --absolve-iis-status for file-only publication.");
                flags = flags.Where(f => f != "--apply").ToArray();
            }
            if (!TryPreparationFlags(flags, allowIisAbsolution: true, out flags, out var feeds))
                return Fail("Invalid preparation flags. Use --github-token-stdin or --github-gcm, optional --absolve-iis-status and repeatable --nuget-credentials-stdin SOURCE.");
            bool absolve = flags.Contains("--absolve-iis-status");
            bool useGitCredentialManager = flags.Contains("--github-gcm");
            string? token = flags.Contains("--github-token-stdin") ? ReadSecret(input) : null;
            if (flags.Contains("--github-token-stdin") && !ValidSecret(token)) return Fail("A nonempty GitHub token is required on stdin.");
            using var nuget = ReadNuGetCredentials(feeds, input);
            if (nuget is null) return Fail("Invalid or missing NuGet credentials.");
            if (absolve) error.WriteLine(IisWarning);
            var diagnostic = new ProfilePreparationDiagnostics();
            try
            {
                var root = profileDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppPublisher", "profiles");
                var profiles = new FileProfileRegistry(root).CreateAlgebra();
                var sources = new SourceAlgebra(profiles, repo => diagnostic.Capture(new GitTagReader(token, useGitCredentialManager).Read(repo), "Git tag discovery: " + repo.Value));
                var inspect = new SourceInspectionAlgebra(sources, version => diagnostic.Capture(new TaggedCompositionInspector(token, useGitCredentialManager).Inspect(version), "Pinned source inspection"));
                var bindings = new FileBindingRegistry(root).CreateAlgebra(profiles);
                var planning = new PlanningAlgebra(inspect, bindings, absolve ? new PhysicalDestinationInspector().Observe : new IisEnvironmentInspector().Observe);
                var registry = new PreparationWorkspaceRegistry(token, useGitCredentialManager);
                var builder = new DotnetArtifactBuilder(registry, generateEnvironmentTemplate: publish, nugetCredentials: nuget);
                var preparation = new PreparationAlgebra(sources, version => diagnostic.Capture(registry.Acquire(version), "Source acquisition"),
                    (workspace, app, env) => diagnostic.Capture(builder.Restore(workspace, app, env), "Restore"),
                    (workspace, app, env) => diagnostic.Capture(builder.Build(workspace, app, env), "Build"),
                    (workspace, app, env) => diagnostic.Capture(builder.Publish(workspace, app, env), "Artifact publish"));
                var runtime = new StagingAlgebra(planning, preparation, builder.ObserveArtifacts);
                var request = from p in ProfileName.Transform(new(args[1]))
                              from tag in PublicationTag.Transform(new(args[2]))
                              from env in DeploymentEnvironment.Transform(new(args[3]))
                              select new StageInitialInstallation.Request(p, tag, env, absolve);
                return request.Match(Succ: req => StageInitialInstallation.Get(req).Run(runtime).Match(
                    Succ: r =>
                    {
                        output.WriteLine(absolve ? "Plan and complete artifacts matched; authorized physical destinations rechecked, IIS unverified." : "Plan and complete artifacts matched; current IIS target evidence rechecked.");
                        output.WriteLine("Physical workspace: " + registry.PhysicalPath(r.Stage.Preparation.Workspace,
                            r.Stage.Preparation.Workspace.Directory.Value));
                        var prerequisites = CheckStagedPrerequisites.Get(new(r.Stage)).Run(new StagedPrerequisiteInspector().CreateAlgebra());
                        if (prerequisites.IsFail)
                            return CheckFailure(prerequisites.Match(Succ: _ => "", Fail: e => e.ToString()), absolve);
                        var compatible = prerequisites.Match(Succ: x => x.Runtime, Fail: _ => throw new InvalidOperationException());
                        foreach (var selected in compatible.Selections)
                            output.WriteLine($"{selected.Resource.Value}: {selected.Framework} {selected.Required} -> observed {selected.Available}");
                        if (publish)
                        {
                            var journalRoot = profileDirectory is null
                                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppPublisher", "journal")
                                : Path.Combine(profileDirectory, "journal");
                            using var cancellation = new CancellationTokenSource();
                            ConsoleCancelEventHandler cancel = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
                            Console.CancelKeyPress += cancel;
                            try
                            {
                                var journal = new FilePublicationJournal(journalRoot).CreateAlgebra();
                                var execution = absolve
                                    ? new ManualFileInstallation(registry, root, journalRoot, cancellation.Token).CreateAlgebra(journal)
                                    : new LoopbackIisInstallation(registry, root, journalRoot, staged => IO.lift(() =>
                                    {
                                        output.WriteLine("All application files copied. IIS sites and pools remain stopped.");
                                        output.WriteLine("Complete the following environment configuration files outside Publisher. Do not enter values here:");
                                        foreach (var target in staged.Plan.Applications)
                                            output.WriteLine(Path.Combine(target.Destination.Value, $"appsettings.{staged.Preparation.Environment.Value}.json"));
                                        output.WriteLine("Confirm that configuration and external prerequisites are ready. Press Y to authorize startup, N or Escape to stop.");
                                        output.Flush();
                                        while (true)
                                        {
                                            cancellation.Token.ThrowIfCancellationRequested();
                                            if (!Console.KeyAvailable)
                                            {
                                                cancellation.Token.WaitHandle.WaitOne(100);
                                                continue;
                                            }
                                            var key = Console.ReadKey(intercept: true);
                                            if (key.Key == ConsoleKey.Y) return LanguageExt.Prelude.unit;
                                            if (key.Key is ConsoleKey.N or ConsoleKey.Escape) throw new OperationCanceledException();
                                        }
                                    }), cancellation.Token).CreateAlgebra(journal);
                                return ExecuteInitialInstallation.Get(new(r.Stage)).Run(execution).Match(
                                    Succ: installed =>
                                    {
                                        output.WriteLine($"{(installed.Attempt.FilesPublished ? "Files published" : "Coordinated local installation succeeded")}: {installed.Attempt.CurrentState.Id.Value:D}");
                                        foreach (var target in r.Stage.Plan.Applications)
                                            output.WriteLine(target.Application.Resource.Value + "\t" + target.Destination.Value);
                                        output.WriteLine(installed.Attempt.FilesPublished
                                            ? "IIS unverified. Complete appsettings, configure IIS and start/verify the applications manually. No full installation certified."
                                            : "All planned local Hosting health checks passed; owner-managed settings were not inspected.");
                                        if (installed.Attempt.CleanupUnverified)
                                            error.WriteLine("Warning [APP28]: temporary workspace cleanup was not verified; inspect the physical workspace shown above.");
                                        return 0;
                                    }, Fail: e => ProfilePublicationPresentation.Write(error, e));
                            }
                            finally { Console.CancelKeyPress -= cancel; }
                        }
                        output.WriteLine("No deployment performed or authorized. Staged host/runtime and directory-access checks passed. SQL and effective configuration are the environment owner's responsibility.");
                        return 0;
                    }, Fail: e => diagnostic.Write(error, "Staging rejected: verify profile, source, bindings and host observations.", e.Message)), Fail: e => Fail(e.ToString()));
            }
            catch (Exception ex)
            {
                // Publication may already have begun. Do not claim absence of effects.
                if (publish) return OperatorFailurePresentation.Write(error, new PublisherOperatorException(
                    "Publication command interrupted (" + ex.GetType().Name + "). Inspect journal and destination state before retry.",
                    "PUB10", OperatorFailureDisposition.EffectsUncertain));
                diagnostic.Remember(ex, "Staging");
                return diagnostic.Write(error, "Staging failed.");
            }
        }
        if (args.Length >= 4 && args[0] == "prepare")
        {
            if (!TryPreparationFlags(args.Skip(4).ToArray(), allowIisAbsolution: false, out var flags, out var feeds))
                return Fail("Invalid preparation flags. Use --github-token-stdin or --github-gcm and repeatable --nuget-credentials-stdin SOURCE.");
            bool useGitCredentialManager = flags.Contains("--github-gcm");
            string? token = flags.Contains("--github-token-stdin") ? ReadSecret(input) : null;
            if (flags.Contains("--github-token-stdin") && !ValidSecret(token))
                return Fail("A nonempty GitHub token is required on stdin.");
            using var nuget = ReadNuGetCredentials(feeds, input);
            if (nuget is null) return Fail("Invalid or missing NuGet credentials.");
            var diagnostic = new ProfilePreparationDiagnostics();
            try
            {
                var root = profileDirectory ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppPublisher", "profiles");
                var profiles = new FileProfileRegistry(root).CreateAlgebra();
                var sources = new SourceAlgebra(profiles, repo => diagnostic.Capture(new GitTagReader(token, useGitCredentialManager).Read(repo), "Git tag discovery: " + repo.Value));
                var registry = new PreparationWorkspaceRegistry(token, useGitCredentialManager);
                var builder = new DotnetArtifactBuilder(registry, nugetCredentials: nuget);
                var runtime = new PreparationAlgebra(sources, version => diagnostic.Capture(registry.Acquire(version), "Source acquisition"),
                    (workspace, app, env) => diagnostic.Capture(builder.Restore(workspace, app, env), "Restore"),
                    (workspace, app, env) => diagnostic.Capture(builder.Build(workspace, app, env), "Build"),
                    (workspace, app, env) => diagnostic.Capture(builder.Publish(workspace, app, env), "Artifact publish"));
                var request = from p in ProfileName.Transform(new(args[1]))
                              from tag in PublicationTag.Transform(new(args[2]))
                              from env in DeploymentEnvironment.Transform(new(args[3]))
                              select new PrepareComposition.Request(p, tag, env);
                return request.Match(Succ: req => PrepareComposition.Get(req).Run(runtime).Match(
                    Succ: r =>
                    {
                        output.WriteLine("All required artifacts prepared. No IIS application was modified.");
                        output.WriteLine("Owned physical diagnostic workspace: " + registry.PhysicalPath(r.Preparation.Workspace,
                            r.Preparation.Workspace.Directory.Value));
                        foreach (var a in r.Preparation.Applications)
                            output.WriteLine($"{a.Application.Resource.Value}\t{registry.PhysicalPath(r.Preparation.Workspace, a.Directory.Value)}\t{a.Manifest.Files.Count()} files");
                        output.WriteLine("Artifacts are retained for inspection; they do not authorize deployment.");
                        return 0;
                    }, Fail: e => diagnostic.Write(error, "Preparation rejected: verify the requested profile, tag and artifact evidence.", e.Message)), Fail: e => Fail(e.ToString()));
            }
            catch (Exception ex) { diagnostic.Remember(ex, "Preparation"); return diagnostic.Write(error, "Preparation failed."); }
        }
        if (args.Length >= 4 && args[0] == "prepare-diff")
        {
            if (!TryPreparationFlags(args.Skip(4).ToArray(), allowIisAbsolution: false, out var flags, out var feeds) ||
                !flags.SequenceEqual(["--github-token-stdin"]) || feeds.Length == 0)
                return Fail("Differential preparation requires --github-token-stdin and --nuget-credentials-stdin SOURCE; no --github-gcm, --apply, IIS absolution or deployment.");
            string? token = ReadSecret(input);
            if (!ValidSecret(token))
                return Fail("A nonempty GitHub fine-grained PAT is required on stdin.");
            using var nuget = ReadNuGetCredentials(feeds, input);
            if (nuget is null)
                return Fail("Missing or invalid explicit GitHub Packages credentials.");
            PreparationWorkspaceRegistry? registry = null;
            bool retained = false;
            var diagnostic = new ProfilePreparationDiagnostics();
            try
            {
                var root = profileDirectory ?? Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData), "AppPublisher", "profiles");
                var profiles = new FileProfileRegistry(root).CreateAlgebra();
                var sources = new SourceAlgebra(profiles, repo => diagnostic.Capture(new GitTagReader(token).Read(repo), "Git tag discovery: " + repo.Value));
                var inspect = new SourceInspectionAlgebra(sources, version => diagnostic.Capture(new TaggedCompositionInspector(token).Inspect(version), "Pinned source inspection"));
                var bindings = new FileBindingRegistry(root).CreateAlgebra(profiles);
                var journal = new FilePublicationJournal(JournalDirectory()).CreateListingAlgebra();
                var planning = new DifferentialPlanningAlgebra(inspect, bindings, journal,
                    new IisEnvironmentInspector().Observe, new InstalledApplicationInspector().Observe);
                registry = new PreparationWorkspaceRegistry(token);
                var builder = new DotnetArtifactBuilder(registry, generateEnvironmentTemplate: true, nugetCredentials: nuget);
                var preparation = new PreparationAlgebra(sources, version => diagnostic.Capture(registry.Acquire(version), "Source acquisition"),
                    (workspace, app, env) => diagnostic.Capture(builder.Restore(workspace, app, env), "Restore"),
                    (workspace, app, env) => diagnostic.Capture(builder.Build(workspace, app, env), "Build"),
                    (workspace, app, env) => diagnostic.Capture(builder.Publish(workspace, app, env), "Artifact publish"));
                var runtime = new DifferentialStagingAlgebra(planning, preparation, builder.ObserveArtifacts);
                var request = from profile in ProfileName.Transform(new(args[1]))
                              from tag in PublicationTag.Transform(new(args[2]))
                              from env in DeploymentEnvironment.Transform(new(args[3]))
                              select new StageDifferentialPreparation.Request(profile, tag, env);
                return request.Match(Succ: req => StageDifferentialPreparation.Get(req).Run(runtime).Match(
                    Succ: result =>
                    {
                        if (result.NoChangesRequired)
                        {
                            output.WriteLine("NoChangesRequired: all participants were reobserved as conserved; no artifacts or deployment effects were produced.");
                            return 0;
                        }
                        var staged = result.Stage.Match(Some: x => x,
                            None: () => throw new InvalidOperationException("Missing differential stage."));
                        var outputArtifacts = staged.Preparation;
                        output.WriteLine($"Differential stage: {outputArtifacts.Scope.Candidate.Bindings.Profile.Value} {outputArtifacts.Scope.Candidate.Objective.Version.Tag.Value}");
                        foreach (var selected in outputArtifacts.Scope.Candidate.Decisions)
                            output.WriteLine($"{selected.Application.Resource.Value}\t{selected.Operation.Value}");
                        output.WriteLine("Owned physical diagnostic workspace: " + registry.PhysicalPath(outputArtifacts.Workspace,
                            outputArtifacts.Workspace.Directory.Value));
                        foreach (var artifact in outputArtifacts.Applications)
                            output.WriteLine($"Prepared: {artifact.Application.Resource.Value}\t{registry.PhysicalPath(outputArtifacts.Workspace, artifact.Directory.Value)}\t{artifact.Manifest.Files.Count()} files");
                        output.WriteLine("Changed artifacts re-observed and all previously conserved applications checked again.");
                        output.WriteLine("No IIS files, services, configuration, SQL or journal were modified. This is not deployment authorization.");
                        retained = true;
                        return 0;
                    }, Fail: e => diagnostic.Write(error, "Differential preparation rejected: verify live installations, source, journal and re-observation.", e.Message)),
                    Fail: e => Fail(e.ToString()));
            }
            catch (Exception ex)
            {
                diagnostic.Remember(ex, "Differential preparation");
                return diagnostic.Write(error, "Differential preparation failed.");
            }
            finally
            {
                if (!retained && registry is not null && !diagnostic.HasFailure)
                {
                    // Clean only workspaces acquired in this invocation, never IIS or
                    // an operator's installation. Diagnostic artifacts are retained
                    // only after successful full differential revalidation.
                    try { registry.DeleteOwnedWorkspaces(); }
                    catch (Exception) { error.WriteLine("Warning [APP28]: owned workspace cleanup failed; inspect the retained temporary directory."); }
                }
            }
        }
        if (args.Length is 4 or 5 && args[0] == "plan-diff")
        {
            if (args.Length == 5 && args[4] != "--github-token-stdin")
                return Fail("Differential planning accepts only --github-token-stdin. No --apply or IIS absolution.");
            string? token = args.Length == 5 ? ReadSecret(input) : null;
            if (args.Length == 5 && !ValidSecret(token))
                return Fail("A nonempty GitHub token is required on stdin.");
            try
            {
                var root = profileDirectory ?? Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData), "AppPublisher", "profiles");
                var profiles = new FileProfileRegistry(root).CreateAlgebra();
                var sources = new SourceAlgebra(profiles, new GitTagReader(token).Read);
                var inspect = new SourceInspectionAlgebra(sources, new TaggedCompositionInspector(token).Inspect);
                var bindings = new FileBindingRegistry(root).CreateAlgebra(profiles);
                var journal = new FilePublicationJournal(JournalDirectory()).CreateListingAlgebra();
                var runtime = new DifferentialPlanningAlgebra(inspect, bindings, journal,
                    new IisEnvironmentInspector().Observe, new InstalledApplicationInspector().Observe);
                var request = from p in ProfileName.Transform(new(args[1]))
                              from tag in PublicationTag.Transform(new(args[2]))
                              from env in DeploymentEnvironment.Transform(new(args[3]))
                              select new PlanDifferentialPublication.Request(p, tag, env);
                return request.Match(Succ: req => PlanDifferentialPublication.Get(req).Run(runtime).Match(
                    Succ: response =>
                    {
                        var plan = response.Plan;
                        output.WriteLine($"Differential candidate: {plan.Bindings.Profile.Value} {plan.Objective.Version.Tag.Value} {plan.Bindings.Environment.Value}");
                        foreach (var decision in plan.Decisions)
                            output.WriteLine($"{decision.Application.Resource.Value}\t{decision.Operation.Value}\t{decision.Explanation}");
                        output.WriteLine("Read-only observation. No preparation, publishing, restart, configuration or SQL change was performed.");
                        if (plan.HasBlocks)
                            return Fail("Differential candidate is blocked. No publication is authorized.");
                        return 0;
                    }, Fail: _ => Fail("Differential planning could not verify the source, journal, installed files or live health.")),
                    Fail: e => Fail(e.ToString()));
            }
            catch (Exception) { return Fail("Differential observation failed. Verify profile, Git source, protected journal, IIS and local permissions."); }
        }
        if (args.Length >= 4 && args[0] == "plan")
        {
            var flags = args.Skip(4).ToArray();
            if (!ValidIisFlags(flags)) return Fail("Use at most one of --github-token-stdin or --github-gcm; --absolve-iis-status is optional.");
            bool absolve = flags.Contains("--absolve-iis-status");
            bool useGitCredentialManager = flags.Contains("--github-gcm");
            string? token = flags.Contains("--github-token-stdin") ? ReadSecret(input) : null;
            if (flags.Contains("--github-token-stdin") && !ValidSecret(token)) return Fail("A nonempty GitHub token is required on stdin.");
            if (absolve) error.WriteLine(IisWarning);
            try
            {
                var root = profileDirectory ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppPublisher", "profiles");
                var profiles = new FileProfileRegistry(root).CreateAlgebra();
                var source = new SourceAlgebra(profiles, new GitTagReader(token, useGitCredentialManager).Read);
                var inspect = new SourceInspectionAlgebra(source, new TaggedCompositionInspector(token, useGitCredentialManager).Inspect);
                var bindings = new FileBindingRegistry(root).CreateAlgebra(profiles);
                var runtime = new PlanningAlgebra(inspect, bindings, absolve ? new PhysicalDestinationInspector().Observe : new IisEnvironmentInspector().Observe);
                var request = from p in ProfileName.Transform(new(args[1]))
                              from tag in PublicationTag.Transform(new(args[2]))
                              from env in DeploymentEnvironment.Transform(new(args[3]))
                              select new PlanInitialInstallation.Request(p, tag, env, absolve);
                return request.Match(Succ: req => PlanInitialInstallation.Get(req).Run(runtime).Match(
                    Succ: r =>
                    {
                        var plan = r.Plan;
                        output.WriteLine($"Candidate initial installation: {plan.Bindings.Profile.Value} {plan.Composition.Version.Tag.Value} {plan.Bindings.Environment.Value}");
                        foreach (var application in plan.Applications)
                            output.WriteLine($"{application.Application.Resource.Value}\t{application.Destination.Value}\t{application.Pool.Value}\t{application.HealthAddress}");
                        output.WriteLine("Pending checks before deployment: external app configuration, permissions, hosting runtime and artifact disk capacity. SQL is the environment owner's responsibility.");
                        output.WriteLine("Read-only candidate. No publication or authorization was performed.");
                        return 0;
                    }, Fail: e => CheckFailure(e.ToString(), absolve)), Fail: e => Fail(e.ToString()));
            }
            catch (Exception) { return CheckFailure("Planning failed. Check source access, configured IIS bindings and prerequisites.", absolve); }
        }
        if (args.Length is 4 or 5 && args[0] == "composition" && args[1] == "inspect-tag")
        {
            if (args.Length == 5 && args[4] is not ("--github-token-stdin" or "--github-gcm"))
                return Fail("Use --github-token-stdin or --github-gcm.");
            bool useGitCredentialManager = args.Length == 5 && args[4] == "--github-gcm";
            string? token = args.Length == 5 && args[4] == "--github-token-stdin" ? ReadSecret(input) : null;
            if (args.Length == 5 && args[4] == "--github-token-stdin" && !ValidSecret(token))
                return Fail("A nonempty GitHub token is required on stdin.");
            try
            {
                var root = profileDirectory ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppPublisher", "profiles");
                var profiles = new FileProfileRegistry(root).CreateAlgebra();
                var sources = new SourceAlgebra(profiles, new GitTagReader(token, useGitCredentialManager).Read);
                var runtime = new SourceInspectionAlgebra(sources, new TaggedCompositionInspector(token, useGitCredentialManager).Inspect);
                var request = from p in ProfileName.Transform(new(args[2]))
                              from tag in PublicationTag.Transform(new(args[3]))
                              select new InspectTaggedComposition.Request(p, tag);
                return request.Match(Succ: req => InspectTaggedComposition.Get(req).Run(runtime).Match(
                    Succ: r =>
                    {
                        var c = r.Composition;
                        output.WriteLine($"Verified source: {c.Version.Repository.Value} {c.Version.Tag.Value} {c.Version.TargetObject.Value}");
                        foreach (var p in c.Participants)
                            output.WriteLine($"{p.Source.Path.Value}\t{p.Source.Repository.Value}\t{p.Tag.Value}\t{p.Source.Commit.Value}");
                        foreach (var app in c.Topology.Applications)
                            output.WriteLine($"{app.Resource.Value}\t{app.Project.Value}\t{app.Health.Value}");
                        output.WriteLine("Startup order: " + string.Join(" -> ", c.Topology.StartupOrder.Select(x => x.Value)));
                        output.WriteLine("Source inspection only. No publication was performed.");
                        return 0;
                    }, Fail: e => Fail(e.ToString())), Fail: e => Fail(e.ToString()));
            }
            catch (Exception) { return Fail("Tagged inspection failed. Check repository access, Git and participant declarations."); }
        }
        if (args.Length is 4 or 5 && args[0] == "version" && args[1] == "resolve")
        {
            if (args.Length == 5 && args[4] is not ("--github-token-stdin" or "--github-gcm"))
                return Fail("Use --github-token-stdin or --github-gcm.");
            bool useGitCredentialManager = args.Length == 5 && args[4] == "--github-gcm";
            string? token = null;
            if (args.Length == 5 && args[4] == "--github-token-stdin")
            {
                token = ReadSecret(input);
                if (!ValidSecret(token))
                    return Fail("A nonempty GitHub token is required on stdin.");
            }
            try
            {
                var root = profileDirectory ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppPublisher", "profiles");
                var profiles = new FileProfileRegistry(root).CreateAlgebra();
                var runtime = new SourceAlgebra(profiles, new GitTagReader(token, useGitCredentialManager).Read);
                var request = from name in ProfileName.Transform(new(args[2]))
                              from tag in PublicationTag.Transform(new(args[3]))
                              select new ResolvePublicationTag.Request(name, tag);
                return request.Match(Succ: req => ResolvePublicationTag.Get(req).Run(runtime).Match(
                    Succ: r =>
                    {
                        output.WriteLine($"Repository: {r.Version.Repository.Value}");
                        output.WriteLine($"Tag: {r.Version.Tag.Value}");
                        output.WriteLine($"Tag object: {r.Version.TagObject.Value}");
                        output.WriteLine($"Target object (not yet verified as commit): {r.Version.TargetObject.Value}");
                        return 0;
                    },
                    Fail: e => Fail(e.ToString())), Fail: e => Fail(e.ToString()));
            }
            catch (Exception) { return Fail("Version resolution failed. Check the profile, Git availability and repository access."); }
        }
        if (args.Length >= 2 && args[0] == "profile")
        {
            try
            {
                var root = profileDirectory ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppPublisher", "profiles");
                var algebra = new FileProfileRegistry(root).CreateAlgebra();

                if (args.Length >= 4 && args[1] == "create")
                {
                    // Parse independently so both input errors are visible.
                    var name = ProfileName.Transform(new(args[2]));
                    var repo = RepositoryReference.Transform(new(args[3]));
                    var errors = new List<string>();
                    name.Match(Succ: _ => 0, Fail: e => { errors.Add(e.ToString()); return 0; });
                    repo.Match(Succ: _ => 0, Fail: e => { errors.Add(e.ToString()); return 0; });
                    var environments = System.Collections.Immutable.ImmutableArray.CreateBuilder<DeploymentEnvironment>();
                    foreach (var rawEnvironment in args.Skip(4))
                        DeploymentEnvironment.Transform(new(rawEnvironment)).Match(
                            Succ: e => { environments.Add(e); return 0; },
                            Fail: e => { errors.Add(e.ToString()); return 0; });
                    if (errors.Count != 0) return Fail(string.Join(Environment.NewLine, errors));
                    var profile = from n in name from r in repo from p in Profile.Transform(new(n, r, environments.ToImmutable())) select p;
                    return profile.Match(
                        Succ: p => CreateProfile.Get(new(p)).Run(algebra).Match(Succ: r => Print(r.Profile), Fail: e => Fail(e.ToString())),
                        Fail: e => Fail(e.ToString()));
                }

                if (args is ["profile", "get", var key])
                    return ProfileName.Transform(new(key)).Match(
                        Succ: n => GetProfile.Get(new(n)).Run(algebra).Match(Succ: r => Print(r.Profile), Fail: e => Fail(e.ToString())),
                        Fail: e => Fail(e.ToString()));

                var bindings = new FileBindingRegistry(root).CreateAlgebra(algebra);
                if (args is ["profile", "bind", var profileName, var environment, var resource, var site, var virtualPath, var baseAddress, var physicalPath, var applicationPool])
                {
                    var binding = from p in ProfileName.Transform(new(profileName))
                                  from env in DeploymentEnvironment.Transform(new(environment))
                                  from r in ApplicationResourceReference.Transform(new(resource))
                                  from iis in IisApplicationReference.Transform(new(site, virtualPath))
                                  from address in ApplicationBaseAddress.Transform(new(baseAddress))
                                  from destination in WindowsInstallDirectory.Transform(new(physicalPath))
                                  from pool in IisApplicationPoolReference.Transform(new(applicationPool))
                                  from accepted in DeploymentBinding.Transform(new(p, env, r, iis, address, destination, pool))
                                  select accepted;
                    return binding.Match(
                        Succ: b => BindApplication.Get(new(b)).Run(bindings).Match(
                            Succ: r => { output.WriteLine($"Bound {r.Binding.Resource.Value} to {r.Binding.Application.SiteName}{r.Binding.Application.VirtualPath} in {r.Binding.Environment.Value}."); return 0; },
                            Fail: e => Fail(e.ToString())),
                        Fail: e => Fail(e.ToString()));
                }

                if (args is ["profile", "bindings", var named, var envName])
                {
                    var request = from p in ProfileName.Transform(new(named))
                                  from env in DeploymentEnvironment.Transform(new(envName))
                                  select new ListBindings.Request(p, env);
                    return request.Match(Succ: req => ListBindings.Get(req).Run(bindings).Match(
                        Succ: r =>
                        {
                            foreach (var b in r.Bindings)
                                output.WriteLine($"{b.Resource.Value}\t{b.Application.SiteName}\t{b.Application.VirtualPath}\t{b.Address.Value}\t{b.Destination.Value}\t{b.Pool.Value}");
                            return 0;
                        }, Fail: e => Fail(e.ToString())), Fail: e => Fail(e.ToString()));
                }

                if (args is ["profile", "list"])
                    return ListProfiles.Get(new()).Run(algebra).Match(
                        Succ: r => { foreach (var p in r.Profiles) Print(p); return 0; },
                        Fail: e => Fail(e.ToString()));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            { return Fail($"Profile storage failure: {ex.Message}"); }
        }

        return Fail("Unsupported command. No publication was performed. Use --help.");
    }
    private static bool TryPreparationFlags(string[] arguments, bool allowIisAbsolution,
        out string[] flags, out string[] feeds)
    {
        var ordinary = new List<string>();
        var sources = new List<string>();
        var seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        flags = [];
        feeds = [];
        for (int i = 0; i < arguments.Length; i++)
        {
            var flag = arguments[i];
            if (flag == "--nuget-credentials-stdin")
            {
                if (++i >= arguments.Length || !NuGetBuildCredentials.ValidSource(arguments[i]) || !seen.Add(arguments[i]))
                    return false;
                sources.Add(arguments[i]);
            }
            else if (flag is "--github-token-stdin" or "--github-gcm" || (allowIisAbsolution && flag == "--absolve-iis-status"))
                ordinary.Add(flag);
            else return false;
        }
        if (!ValidIisFlags(ordinary.ToArray())) return false;
        flags = ordinary.ToArray();
        feeds = sources.ToArray();
        return true;
    }

    internal static NuGetBuildCredentials? ReadNuGetCredentials(string[] sources, TextReader? input)
    {
        var credentials = new NuGetBuildCredentials();
        bool complete = false;
        try
        {
            foreach (var source in sources)
            {
                var username = ReadVisibleValue(input, $"NuGet {source} username: ");
                if (!NuGetBuildCredentials.ValidValue(username)) return null;
                var password = ReadSecret(input, $"NuGet {source} password/token (hidden): ");
                if (!credentials.TryAdd(source, username, password)) return null;
            }
            complete = true;
            return credentials;
        }
        finally
        {
            if (!complete) credentials.Dispose();
        }
    }

    private static string? ReadVisibleValue(TextReader? input, string prompt)
    {
        if (input is not null || Console.IsInputRedirected) return (input ?? Console.In).ReadLine();
        Console.Error.Write(prompt);
        return Console.ReadLine();
    }

    private static bool ValidIisFlags(string[] flags) =>
        flags.All(f => f is "--github-token-stdin" or "--github-gcm" or "--absolve-iis-status") &&
        flags.Distinct(StringComparer.Ordinal).Count() == flags.Length &&
        !(flags.Contains("--github-token-stdin") && flags.Contains("--github-gcm"));

    private static Fin<GenerateProfile.Response> GenerateFromSource(GenerateProfile.Request request, string? token, bool useGitCredentialManager)
    {
        var source = new SourceDiscoveryAlgebra(new GitTagReader(token, useGitCredentialManager).Read, new TaggedCompositionInspector(token, useGitCredentialManager).Inspect);
        return GenerateProfile.Get(request).Run(new ProfileGenerationAlgebra(source));
    }

    private static Fin<PlanLaboratoryProfile.Response> PlanLaboratoryFromSource(PlanLaboratoryProfile.Request request, string? token, bool useGitCredentialManager)
    {
        var source = new SourceDiscoveryAlgebra(new GitTagReader(token, useGitCredentialManager).Read, new TaggedCompositionInspector(token, useGitCredentialManager).Inspect);
        return PlanLaboratoryProfile.Get(request).Run(new LaboratoryPlanningAlgebra(source));
    }

    internal static bool ValidSecret(string? value) =>
        !string.IsNullOrWhiteSpace(value) && !value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c));

    // A caller may pipe the secret, or an operator may type it without terminal echo.
    // Never accept a credential as a literal command-line argument.
    internal static string? ReadSecret(TextReader? input, string prompt = "GitHub token (hidden): ")
    {
        if (input is not null || Console.IsInputRedirected) return (input ?? Console.In).ReadLine();
        Console.Error.Write(prompt);
        var characters = new List<char>();
        try
        {
            while (true)
            {
                var key = Console.ReadKey(intercept: true);
                if (key.Key == ConsoleKey.Enter) return new string(characters.ToArray());
                if (key.Key == ConsoleKey.Escape) return null;
                if (key.Key == ConsoleKey.Backspace)
                {
                    if (characters.Count > 0)
                    {
                        characters.RemoveAt(characters.Count - 1);
                        Console.Error.Write("\b \b");
                    }
                }
                else if (!char.IsControl(key.KeyChar))
                {
                    characters.Add(key.KeyChar);
                    Console.Error.Write('*');
                }
            }
        }
        finally
        {
            for (int n = 0; n < characters.Count; n++) characters[n] = '\0';
            Console.Error.WriteLine();
        }
    }

}
