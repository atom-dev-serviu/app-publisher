using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;

namespace Publisher.Hosting;

// Explicit root and initial port prevent accidental installation into a guessed IIS location.
internal static class ServiceInitCommandLine
{
    public static int Run(string[] args, TextWriter output, TextWriter error, TextReader? input = null)
    {
        int Fail(string message) { error.WriteLine(message); return 2; }
        const string usage = "Usage: init OWNER/REPO TAG --root WINDOWS_PATH --first-port PORT [--github-gcm] [--apply].";
        if (args.Length < 7 || args[0] != "init") return Fail(usage);
        var options = args.Skip(3).ToArray();
        var roots = options.Where((x, i) => i > 0 && options[i - 1] == "--root").ToArray();
        var ports = options.Where((x, i) => i > 0 && options[i - 1] == "--first-port").ToArray();
        var gcm = options.Contains("--github-gcm");
        var apply = options.Contains("--apply");
        if (roots.Length != 1 || ports.Length != 1 ||
            options.Count(x => x == "--root") != 1 ||
            options.Count(x => x == "--first-port") != 1 ||
            options.Count(x => x == "--github-gcm") > 1 ||
            options.Count(x => x == "--apply") > 1 ||
            options.Length != 4 + (gcm ? 1 : 0) + (apply ? 1 : 0) ||
            !int.TryParse(ports[0], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var firstPort))
            return Fail(usage);
        var parsed = from repository in RepositoryReference.Transform(new(args[1]))
                     from tag in PublicationTag.Transform(new(args[2]))
                     from root in WindowsInstallDirectory.Transform(new(roots[0]))
                     from seed in LaboratoryPort.Transform(new(firstPort))
                     select (repository, tag, root, seed);
        return parsed.Match(Succ: requested =>
        {
            try
            {
                var reader = new GitTagReader(useGitCredentialManager: gcm);
                var observed = reader.Read(requested.repository).Run();
                var version = ResolvedPublicationTag.Transform(new(
                    requested.repository, requested.tag, observed))
                    .Match(Succ: x => x, Fail: e =>
                        throw new InvalidOperationException(e.ToString()));
                var installer = new SingleServiceInitialization(gcm);
                var candidate = installer.Inspect(version, requested.root, requested.seed);
                output.WriteLine($"Verified single-service source: {version.Repository.Value} {version.Tag.Value} {version.TargetObject.Value}");
                output.WriteLine($"{candidate.Name}\t{candidate.Destination}\t{candidate.Address}\tInstall");
                if (!apply)
                {
                    output.WriteLine("Preview only. Existing IIS sites and pools are unchanged.");
                    return 0;
                }
                var attempt = installer.Apply(candidate, paths =>
                {
                    output.WriteLine("New IIS site provisioned. Configure these files outside Publisher:");
                    foreach (var path in paths) output.WriteLine("  " + path);
                    output.WriteLine("For api-gateway-segurity set GATEWAY_MASTER_SECRET and a private GATEWAY_UPSTREAM_URL in web.config.");
                    output.WriteLine("Type CONFIGURED only after saving the settings. No other response proceeds.");
                    return string.Equals((input ?? Console.In).ReadLine(), "CONFIGURED", StringComparison.Ordinal);
                });
                output.WriteLine($"Single-service initialization completed. Attempt: {attempt:D}");
                return 0;
            }
            catch (Exception ex)
            {
                // Avoid raw subprocess output or operator configuration in diagnostics.
                return Fail(apply
                    ? "Service init did not complete (" + ex.GetType().Name + "). Inspect ROOT\\.publisher\\attempts and IIS before any retry."
                    : "Service init preview failed (" + ex.GetType().Name + "). Check the tag, source access, IIS privileges, existing sites and available ports.");
            }
        }, Fail: e => Fail(e.ToString()));
    }
}
