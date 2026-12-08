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
        const string usage = "Usage: init TAG --root WINDOWS_PATH --first-port PORT [--apply].";
        if (args.Length < 6 || args[0] != "init") return Fail(usage);
        var options = args.Skip(2).ToArray();
        var roots = options.Where((x, i) => i > 0 && options[i - 1] == "--root").ToArray();
        var ports = options.Where((x, i) => i > 0 && options[i - 1] == "--first-port").ToArray();
        var apply = options.Contains("--apply");
        if (roots.Length != 1 || ports.Length != 1 ||
            options.Count(x => x == "--root") != 1 ||
            options.Count(x => x == "--first-port") != 1 ||
            options.Count(x => x == "--apply") > 1 ||
            options.Length != 4 + (apply ? 1 : 0) ||
            !int.TryParse(ports[0], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var firstPort))
            return Fail(usage);
        var parsed = from repository in RepositoryReference.Transform(
                         new("atom-dev-serviu/api-gateway-security"))
                     from tag in PublicationTag.Transform(new(args[1]))
                     from root in WindowsInstallDirectory.Transform(new(roots[0]))
                     from seed in LaboratoryPort.Transform(new(firstPort))
                     select (repository, tag, root, seed);
        return parsed.Match(Succ: requested =>
        {
            var token = CommandLine.ReadSecret(input, "GitHub fine-grained PAT (hidden): ");
            if (!CommandLine.ValidSecret(token))
                return Fail("A nonempty GitHub fine-grained PAT is required.");
            using var nuget = apply
                ? CommandLine.ReadNuGetCredentials(["GitHub"], input) : null;
            if (apply && nuget is null)
                return Fail("Missing or invalid explicit GitHub Packages credentials.");
            string stage = "Git tag discovery";
            try
            {
                var reader = new GitTagReader(token);
                var observed = reader.Read(requested.repository).Run();
                stage = "tag resolution";
                var version = ResolvedPublicationTag.Transform(new(
                    requested.repository, requested.tag, observed))
                    .Match(Succ: x => x, Fail: e =>
                        throw new InvalidOperationException(e.ToString()));
                stage = "IIS target/port inspection";
                var installer = new SingleServiceInitialization(token: token, nugetCredentials: nuget);
                var candidate = installer.Inspect(version, requested.root, requested.seed, phase => stage = phase);
                output.WriteLine($"Verified single-service source: {version.Repository.Value} {version.Tag.Value} {version.TargetObject.Value}");
                output.WriteLine($"{candidate.Name}\t{candidate.Destination}\t{candidate.Address}\tInstall");
                if (!apply)
                {
                    output.WriteLine("Preview only. Existing IIS sites and pools are unchanged.");
                    return 0;
                }
                stage = "installation";
                var attempt = installer.Apply(candidate, paths =>
                {
                    output.WriteLine("New IIS site provisioned. Configure these files outside Publisher:");
                    foreach (var path in paths) output.WriteLine("  " + path);
                    output.WriteLine("The gateway IIS template uses passthrough without a daily-code secret or mandatory upstream.");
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
                    : DescribePreviewFailure(stage, ex, false));
            }
        }, Fail: e => Fail(e.ToString()));
    }

    // Only fixed, curated diagnostics are emitted. Git stderr and exception messages
    // may contain remote/credential data and must never reach the operator output.
    internal static string DescribePreviewFailure(string stage, Exception error, bool useGcm)
    {
        if (stage == "Git tag discovery")
        {
            if (error is InvalidOperationException git)
            {
                if (git.Message.Contains("Git Credential Manager is not installed", StringComparison.Ordinal))
                    return "Service init preview failed at Git tag discovery: Git Credential Manager is unavailable. Check 'git credential-manager --version'.";
                if (git.Message.Contains("No usable cached GitHub credential", StringComparison.Ordinal))
                    return "Service init preview failed at Git tag discovery: no cached credential is accessible to Git Credential Manager in Publisher's isolated session.";
                if (git.Message.Contains("GitHub rejected", StringComparison.Ordinal))
                    return "Service init preview failed at Git tag discovery: GitHub denied the credential. Verify repository access for this terminal.";
                if (git.Message.Contains("No Git credentials available", StringComparison.Ordinal) ||
                    git.Message.Contains("GitHub requires authentication", StringComparison.Ordinal))
                    return "Service init preview failed at Git tag discovery: explicit fine-grained PAT was rejected or unavailable.";
            }
            return "Service init preview failed at Git tag discovery (" + error.GetType().Name +
                "). Publisher isolates Git credentials; interactive git ls-remote does not establish that this session can authenticate. " +
                (useGcm ? "Check the cached Git Credential Manager identity." : "Check the supplied fine-grained PAT and repository permissions.");
        }
        if (stage == "tag resolution")
            return "Service init preview failed at tag resolution (" + error.GetType().Name +
                "). Verify the requested tag is the latest eligible publication tag.";
        if (stage == "IIS preflight" || stage == "IIS PowerShell inspection" ||
            stage == "IIS port parse" || stage == "IIS semantic plan validation")
            return "Service init preview failed at " + stage + " (" + error.GetType().Name +
                "). Inspect this stage; no IIS changes were made.";
        return "Service init preview failed before installation (" + error.GetType().Name + ").";
    }
}
