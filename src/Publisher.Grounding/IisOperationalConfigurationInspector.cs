using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Prerequisites;

namespace Publisher.Grounding;

// Read only declared pool settings after preparation. No credentials enter
// the accepted observation, journal, profiles, build processes or errors.
public sealed class IisOperationalConfigurationInspector(PreparationWorkspaceRegistry registry, string? sqlAuditConnection = null)
{
    public OperationalConfigurationAlgebra CreateAlgebra() => new(registry.ReadOperationalConfiguration, Observe);

    public IO<OperationalConfigurationObservation> Observe(StagedInitialInstallation stage, OperationalConfigurationContract contract) =>
        IO.lift(() =>
        {
            if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
                throw new PlatformNotSupportedException("Operational configuration observation requires 64-bit Windows IIS.");
            _ = registry.RequireOwned(stage.Preparation.Workspace);
            var current = new IisEnvironmentInspector().Observe(stage.Plan.Bindings).Run();
            var artifacts = new DotnetArtifactBuilder(registry).ObserveArtifacts(stage.Preparation).Run();
            _ = FileProfileRegistry.Require(StagedInitialInstallation.Transform(new(stage.Plan, stage.Preparation, current, artifacts)));
            return Inspect(stage, contract, ReadPool, sqlAuditConnection, fixture: false);
        });

    internal static OperationalConfigurationObservation Inspect(StagedInitialInstallation stage,
        OperationalConfigurationContract contract,
        Func<PlannedApplication, string[], Dictionary<string, string>> readPool, string? audit, bool fixture)
    {
        if (stage.Plan.Composition != contract.Composition)
            throw new InvalidOperationException("Configuration contract belongs to another version.");
        var all = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        var observations = ImmutableArray.CreateBuilder<ApplicationConfigurationObservation>();
        var sql = new List<string>();
        try
        {
            foreach (var requirements in contract.Applications)
            {
                var app = stage.Plan.Applications.Single(a => a.Application.Resource == requirements.Resource);
                var artifact = stage.Preparation.Applications.Single(a => a.Application == app.Application);
                string[] names = requirements.Variables.Select(v => v.Value).ToArray();
                var values = new Dictionary<string, string>(readPool(app, names), StringComparer.OrdinalIgnoreCase);
                all.Add(requirements.Resource.Value, values);
                if (values.Keys.Any(v => !names.Contains(v, StringComparer.OrdinalIgnoreCase)))
                    throw new InvalidOperationException();
                bool present = names.All(n => values.TryGetValue(n, out var value) && !string.IsNullOrWhiteSpace(value));
                bool publicValues = requirements.PublicValues.All(v => values.TryGetValue(v.Variable.Value, out var observed) && observed == v.Value);
                bool endpoints = requirements.Endpoints.All(v => values.TryGetValue(v.Variable.Value, out var observed) &&
                    ApplicationBaseAddress.Transform(new(observed)).Match(
                        Succ: address => address == stage.Plan.Bindings.Bindings.Single(b => b.Resource == v.Target).Address,
                        Fail: _ => false));
                bool noOverrides = NoArtifactOverrides(artifact);
                observations.Add(new(requirements.Resource.Value, present, publicValues, endpoints, noOverrides));
                foreach (var connection in requirements.SqlConnections)
                    if (values.TryGetValue(connection.Value, out var value) && !string.IsNullOrWhiteSpace(value)) sql.Add(value);
            }
            bool shared = contract.SharedValues.All(group =>
            {
                var first = group.First();
                return all[first.Resource.Value].TryGetValue(first.Variable.Value, out var expected) &&
                    !string.IsNullOrWhiteSpace(expected) && group.All(m =>
                        all[m.Resource.Value].TryGetValue(m.Variable.Value, out var actual) && actual == expected);
            });
            // No DB contact until all static requirements have been met.
            bool complete = shared && observations.All(a => a.RequiredValuesPresent && a.PublicValuesMatch && a.EndpointsMatch && a.NoArtifactOverrides);
            int checkedConnections = complete ? SharedInitialDatabaseInspector.Verify(audit, sql, fixture) : 0;
            return new OperationalConfigurationObservation(stage.Preparation.Workspace.Id.Value,
                stage.Plan.Composition.Version.TargetObject.Value, observations.ToImmutable(), shared,
                checkedConnections, checkedConnections > 0);
        }
        catch (Exception)
        {
            throw new InvalidOperationException("Operational configuration observation failed. Verify the authorized pool settings, artifact startup configuration and SQL audit requirements.");
        }
        finally
        {
            foreach (var values in all.Values) values.Clear();
            sql.Clear();
        }
    }

    // Support standard framework-dependent ANCM in-process launch only.
    internal static bool NoArtifactOverrides(PreparedApplication artifact)
    {
        var root = artifact.Directory.Value;
        VerifiedArtifactMaterializer.RequireUnlinkedDirectory(root);
        var config = Path.Combine(root, "web.config");
        if ((File.GetAttributes(config) & FileAttributes.ReparsePoint) != 0) return false;
        using var reader = XmlReader.Create(config, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var xml = XDocument.Load(reader);
        var entries = xml.Descendants("aspNetCore").ToArray();
        if (entries.Length != 1) return false;
        var ancm = entries[0];
        if (!string.Equals((string?)ancm.Attribute("processPath"), "dotnet", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals((string?)ancm.Attribute("hostingModel"), "inprocess", StringComparison.OrdinalIgnoreCase))
            return false;
        var args = (string?)ancm.Attribute("arguments");
        if (args is null || !args.StartsWith(@".\", StringComparison.Ordinal)) return false;
        var assembly = args[2..];
        if (!assembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || assembly.Contains('/') || assembly.Contains('\\') ||
            assembly.Any(char.IsWhiteSpace) || !artifact.Manifest.Files.Any(f => f.RelativePath == assembly))
            return false;
        var variables = ancm.Descendants("environmentVariable").ToArray();
        return variables.Length == 1 && (string?)variables[0].Attribute("name") == "ASPNETCORE_ENVIRONMENT" &&
            (string?)variables[0].Attribute("value") == artifact.Environment.Value;
    }

    private static Dictionary<string, string> ReadPool(PlannedApplication app, string[] names)
    {
        using var resource = typeof(IisOperationalConfigurationInspector).Assembly.GetManifestResourceStream("Publisher.Grounding.ReadPoolConfiguration.ps1")
            ?? throw new IOException("Embedded pool observation missing.");
        using var reader = new StreamReader(resource);
        var powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32",
            "WindowsPowerShell", "v1.0", "powershell.exe");
        var start = new ProcessStartInfo(powershell) { UseShellExecute = false, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8 };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand",
            Convert.ToBase64String(Encoding.Unicode.GetBytes("[Console]::OutputEncoding = [System.Text.Encoding]::UTF8\n" + reader.ReadToEnd())) })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Unable to observe pool configuration.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.StandardInput.Write(JsonSerializer.Serialize(new
        {
            Site = app.Binding.Application.SiteName, Pool = app.Pool.Value,
            VirtualPath = app.Binding.Application.VirtualPath, Path = app.Destination.Value, Keys = names
        }));
        process.StandardInput.Close();
        if (!process.WaitForExit(30_000))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            throw new TimeoutException("Pool observation timed out.");
        }
        _ = stderr.GetAwaiter().GetResult();
        if (process.ExitCode != 0) throw new IOException("Pool observation failed.");
        var response = stdout.GetAwaiter().GetResult().Trim();
        if (response.Length > 4 * 1024 * 1024) throw new IOException("Pool observation exceeds supported size.");
        using var document = JsonDocument.Parse(response);
        ProfileGenerationFile.RejectDuplicates(document.RootElement);
        return document.RootElement.Deserialize<Dictionary<string, string>>() ?? throw new IOException("Missing pool observation.");
    }
}
