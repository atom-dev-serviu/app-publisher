using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;
using Publisher.Work.Sources;
using Publisher.Work.Sources.Features;

namespace Publisher.Hosting;

// Preview is read-only and intentionally isolated from the legacy profile CLI.
// --apply is not admitted until installation journaling and IIS revalidation
// can give a verified, restart-safe outcome.
internal static class StandaloneCommandLine
{
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        int Fail(string message) { error.WriteLine(message); return 2; }
        if (args.Length < 8 || args[0] != "install")
            return Fail("Usage: install OWNER/REPO TAG ENV --root WINDOWS_PATH --first-port PORT [--github-gcm] [--https-certificate-thumbprint=THUMBPRINT]. Preview only.");
        var options = args.Skip(4).ToArray();
        if (options.Contains("--apply"))
            return Fail("Standalone --apply is unavailable in this increment. No IIS changes were made.");
        var root = options.Where((v, i) => i > 0 && options[i - 1] == "--root").ToArray();
        var ports = options.Where((v, i) => i > 0 && options[i - 1] == "--first-port").ToArray();
        var cert = options.Where(s => s.StartsWith("--https-certificate-thumbprint=", StringComparison.Ordinal)).ToArray();
        bool gcm = options.Contains("--github-gcm");
        if (root.Length != 1 || ports.Length != 1 || cert.Length > 1 ||
            options.Count(x => x == "--root") != 1 || options.Count(x => x == "--first-port") != 1 ||
            options.Count(x => x == "--github-gcm") > 1 ||
            options.Length != 4 + (gcm ? 1 : 0) + cert.Length ||
            !int.TryParse(ports[0], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var port))
            return Fail("Specify exactly one --root and --first-port and optional --github-gcm or HTTPS certificate reference.");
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
            try
            {
                var source = new SourceDiscoveryAlgebra(
                    new GitTagReader(useGitCredentialManager: gcm).Read,
                    new TaggedCompositionInspector(useGitCredentialManager: gcm).Inspect);
                return InspectCompositionSource.Get(new(request.repository, request.tag)).Run(source).Match(
                    Succ: discovered => StandaloneInstallationPlan.Transform(new(discovered.Composition,
                        request.environment, request.destination, request.first, request.https)).Match(
                        Succ: plan =>
                        {
                            output.WriteLine($"Verified Composition: {plan.Composition.Version.Repository.Value} {plan.Composition.Version.Tag.Value} {plan.Composition.Version.TargetObject.Value}");
                            var observation = new StandaloneIisInspector().Observe(plan).Run();
                            return StandaloneCoincidence.Transform(new(plan, observation)).Match(
                                Succ: coincidence =>
                                {
                                    foreach (var item in coincidence.Items)
                                        output.WriteLine($"{item.Target.SiteName}\t{item.Target.Owner.Source.Repository.Value}\t{item.Target.Owner.Source.Commit.Value}\t{item.Target.Destination.Value}\t{item.Kind}\t{item.Diagnostic}");
                                    output.WriteLine("Preview only. No IIS, files or application configuration changed.");
                                    return coincidence.AllCreation ? 0 : Fail("Standalone installation is not a clean creation candidate for every application.");
                                }, Fail: e => Fail(e.ToString()));
                        }, Fail: e => Fail(e.ToString())),
                    Fail: e => Fail("Composition verification failed: " + e));
            }
            catch (Exception)
            {
                return Fail("Standalone preview failed. Check Git access, IIS access, paths and host prerequisites.");
            }
        }, Fail: e => Fail(e.ToString()));
    }
}
