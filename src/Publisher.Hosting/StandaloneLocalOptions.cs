using System.Globalization;
using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;

namespace Publisher.Hosting;

// Root selection precedes configuration discovery; the file cannot redirect
// the deployment root or authorize an apply/reconciliation.
internal sealed record StandaloneLocalOptions(WindowsInstallDirectory Root, int FirstPort,
    PublisherToolchain Tools, bool Apply, string? Certificate, Guid? ReconcileAttempt, bool ReconcileLedger)
{
    internal static WindowsInstallDirectory ResolveRoot(string? explicitRoot, string currentDirectory) =>
        WindowsInstallDirectory.Transform(new(explicitRoot ?? currentDirectory)).Match(
            Succ: x => x, Fail: _ => throw new PublisherOperatorException(
                "Invalid installation root: expected a non-root canonical local Windows directory. Use --root PATH or run from the installation directory.", "ARG03"));

    internal static StandaloneLocalOptions Parse(string[] options, bool composition, string currentDirectory)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < options.Length; i++)
        {
            var arg = options[i];
            string key, value;
            if (arg is "--root" or "--first-port" or "--git-path" or "--node-path")
            {
                key = arg;
                if (i + 1 >= options.Length || options[i + 1].StartsWith("--", StringComparison.Ordinal))
                    throw new PublisherOperatorException("Missing value for " + key + ".", "ARG02");
                value = options[++i];
            }
            else if (arg == "--apply" || (composition && arg == "--reconcile-ledger")) { key = arg; value = "true"; }
            else if (composition && (arg.StartsWith("--https-certificate-thumbprint=", StringComparison.Ordinal) ||
                                      arg.StartsWith("--reconcile-attempt=", StringComparison.Ordinal)))
            {
                var split = arg.IndexOf('=');
                key = arg[..split];
                value = arg[(split + 1)..];
            }
            else throw new PublisherOperatorException("Unknown or unsupported Standalone option. See --help.", "ARG01");
            if (!values.TryAdd(key, value))
                throw new PublisherOperatorException("Duplicate option: " + key + ".", "ARG04");
        }
        var apply = values.ContainsKey("--apply");
        var reconcileLedger = values.ContainsKey("--reconcile-ledger");
        if (reconcileLedger && (apply || values.ContainsKey("--reconcile-attempt")))
            throw new PublisherOperatorException("--reconcile-ledger, --apply and --reconcile-attempt are mutually exclusive.", "ARG04");
        Guid? reconcile = null;
        if (values.TryGetValue("--reconcile-attempt", out var rawAttempt))
        {
            if (apply || !Guid.TryParse(rawAttempt, out var id) || id == Guid.Empty)
                throw new PublisherOperatorException("Reconciliation requires one valid --reconcile-attempt=GUID, without --apply.", "ARG04");
            reconcile = id;
        }

        var root = ResolveRoot(values.GetValueOrDefault("--root"), currentDirectory);
        // Standalone is Windows-only. Existing cross-platform parser fixtures
        // use syntactic Windows paths, not an actual local deployment root.
        var config = OperatingSystem.IsWindows()
            ? PublisherLocalConfiguration.Read(root.Value) : PublisherLocalConfiguration.Empty;
        int? port = config.FirstPort;
        if (values.TryGetValue("--first-port", out var rawPort))
        {
            if (!int.TryParse(rawPort, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ||
                n is < 1024 or > 65535)
                throw new PublisherOperatorException("Invalid --first-port: expected an integer from 1024 to 65535.", "ARG03");
            port = n;
        }
        if (!port.HasValue)
            throw new PublisherOperatorException("Missing first port. Set first-port in .publisher/config.yaml or pass --first-port PORT.", "ARG02");

        var tools = PublisherToolchain.Resolve(root.Value,
            values.GetValueOrDefault("--git-path") ?? config.GitPath,
            values.GetValueOrDefault("--node-path") ?? config.NodePath);
        return new(root, port.Value, tools, apply, values.GetValueOrDefault("--https-certificate-thumbprint"), reconcile, reconcileLedger);
    }

    internal void Describe(TextWriter output)
    {
        output.WriteLine("Installation root: " + Root.Value);
        output.WriteLine("First port: " + FirstPort);
        output.WriteLine("Git: " + (Tools.GitExecutable ?? "system executable lookup"));
        output.WriteLine("Node/npm: " + (Tools.NodeDirectory ?? "inherited process PATH (if needed)"));
    }

    internal static int InitializeConfig(string[] args, TextWriter output, TextWriter error)
    {
        if (args is not ["config", "init"] && args is not ["config", "init", "--root", _])
        { error.WriteLine("Usage: config init [--root PATH]."); return 2; }
        try
        {
            if (!OperatingSystem.IsWindows())
                throw new PublisherOperatorException("Standalone configuration initialization requires Windows.", "CFG02");
            var root = ResolveRoot(args.Length == 4 ? args[3] : null, Directory.GetCurrentDirectory());
            var created = PublisherLocalConfiguration.Initialize(root.Value);
            output.WriteLine((created ? "Created: " : "NoChangesRequired; existing configuration: ") +
                PublisherLocalConfiguration.ConfigPath(root.Value));
            output.WriteLine("Edit this file with your local paths and first-port. Never store credentials in it.");
            return 0;
        }
        catch (PublisherOperatorException failure)
        {
            error.WriteLine($"Rejected [{failure.Code}]: {failure.Message}");
            return 2;
        }
    }
}
