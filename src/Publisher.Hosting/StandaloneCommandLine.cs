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
        if (args.Length < 8 || args[0] != "install")
            return Fail("Usage: install OWNER/REPO TAG ENV --root WINDOWS_PATH --first-port PORT --github-token-stdin [--nuget-credentials-stdin SOURCE] [--https-certificate-thumbprint=THUMBPRINT] [--apply].");
        var options = args.Skip(4).ToArray();
        bool apply = options.Contains("--apply");
        var root = options.Where((v, i) => i > 0 && options[i - 1] == "--root").ToArray();
        var ports = options.Where((v, i) => i > 0 && options[i - 1] == "--first-port").ToArray();
        var cert = options.Where(s => s.StartsWith("--https-certificate-thumbprint=", StringComparison.Ordinal)).ToArray();
        var feeds = new List<string>();
        var regular = new List<string>();
        for (int index = 0; index < options.Length; index++)
        {
            if (options[index] == "--nuget-credentials-stdin")
            {
                if (++index >= options.Length || !NuGetBuildCredentials.ValidSource(options[index]) ||
                    feeds.Contains(options[index], StringComparer.OrdinalIgnoreCase))
                    return Fail("Each NuGet source must be named once after --nuget-credentials-stdin.");
                feeds.Add(options[index]);
            }
            else regular.Add(options[index]);
        }
        if (root.Length != 1 || ports.Length != 1 || cert.Length > 1 ||
            options.Count(x => x == "--root") != 1 || options.Count(x => x == "--first-port") != 1 ||
            regular.Count(x => x == "--github-token-stdin") != 1 || (apply && feeds.Count == 0) || (!apply && feeds.Count != 0) ||
            regular.Contains("--github-gcm") || regular.Count(x => x == "--apply") > 1 ||
            regular.Count != 5 + (apply ? 1 : 0) + cert.Length ||
            !int.TryParse(ports[0], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var port))
            return Fail("Specify --root, --first-port and --github-token-stdin; --nuget-credentials-stdin SOURCE is required only with --apply; --github-gcm is forbidden for Standalone.");
        var certificate = cert.Length == 0
            ? Fin.Succ(Option<LocalHttpsCertificateReference>.None)
            : LocalHttpsCertificateReference.Transform(new(cert[0]["--https-certificate-thumbprint=".Length..]))
                .Map(c => LanguageExt.Prelude.Some(c));
        var parsed = from repository in RepositoryReference.Transform(new(args[1]))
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
            using var nuget = apply ? CommandLine.ReadNuGetCredentials(feeds.ToArray(), input) : null;
            if (apply && nuget is null)
                return Fail("Missing or invalid explicit GitHub Packages credentials.");
            try
            {
                var source = new SourceDiscoveryAlgebra(
                    new GitTagReader(token).Read,
                    new TaggedCompositionInspector(token).Inspect);
                var runtime = new StandaloneInspectionAlgebra(source, new StandaloneIisInspector().Observe);
                var inspection = new InspectStandaloneDifferentialInstallation.Request(request.repository, request.tag,
                    request.environment, request.destination, request.first, request.https);
                if (apply)
                {
                    var installer = new StandaloneIisInstaller(false, settings =>
                    {
                        output.WriteLine("IIS sites and application artifacts were provisioned. Configure owner-managed settings in a separate terminal/editor:");
                        foreach (var setting in settings) output.WriteLine("  " + setting);
                        output.WriteLine("Application startup is blocked until confirmation. Type CONFIGURED to continue; any other input leaves the journal unresolved.");
                        return string.Equals((input ?? Console.In).ReadLine(), "CONFIGURED", StringComparison.Ordinal);
                    }, token: token, nugetCredentials: nuget);
                    var execution = new StandaloneExecutionAlgebra(runtime, installer.Install, installer.InstallDifferential);
                    return ExecuteStandaloneDifferentialInstallation.Get(new(inspection)).Run(execution).Match(
                        Succ: result =>
                        {
                            output.WriteLine($"Standalone installation completed and verified. Attempt: {result.AttemptId:D}");
                            return 0;
                        },
                        Fail: _ => Fail("Standalone installation did not complete. Do not retry automatically; inspect the durable journal under ROOT\\.publisher\\attempts and the current IIS state."));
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
                            ? Fail("One or more Standalone resources have unverified origin, incorrect bindings or conflicting targets. No install is authorized.")
                            : 0;
                    }, Fail: e => Fail("Standalone differential inspection failed: " + e));
            }
            catch (Exception)
            {
                return Fail(apply
                    ? "Standalone apply failed. Inspect the durable journal and IIS state before further action."
                    : "Standalone preview failed. Check Git access, IIS access, paths and host prerequisites.");
            }
        }, Fail: e => Fail(e.ToString()));
    }
}
