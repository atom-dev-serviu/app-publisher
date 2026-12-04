using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

// Read-only IIS, directory, manifest and binding inspection. Never reuses
// an existing resource solely because its short repository name matches.
public sealed class StandaloneIisInspector
{
    public IO<StandaloneIisObservation> Observe(StandaloneInstallationPlan plan) => IO.lift(() =>
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new PlatformNotSupportedException("Standalone IIS inspection requires x64 Windows.");
        var assembly = typeof(StandaloneIisInspector).Assembly;
        using var stream = assembly.GetManifestResourceStream("Publisher.Grounding.ObserveStandaloneIis.ps1")
            ?? throw new IOException("Embedded standalone IIS observer is missing.");
        using var reader = new StreamReader(stream);
        var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.Windows), "System32", "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand",
            Convert.ToBase64String(Encoding.Unicode.GetBytes(reader.ReadToEnd())) })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Standalone IIS observer could not start.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.StandardInput.Write(JsonSerializer.Serialize(new StandaloneIisInput(plan.Root.Value,
            plan.Targets.Select(t => new StandaloneIisTargetInput(t.SiteName,
                t.Destination.Value, new Uri(t.Address.Value).Port,
                new Uri(t.Address.Value).Scheme,
                plan.HttpsCertificate.Match<string?>(Some: c => c.Value, None: () => null))).ToArray()),
            PublisherIisJson.Default.StandaloneIisInput));
        process.StandardInput.Close();
        if (!process.WaitForExit(30000))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            throw new TimeoutException("Read-only standalone IIS observation timed out.");
        }
        _ = stderr.GetAwaiter().GetResult();
        if (process.ExitCode != 0) throw new IOException("Standalone IIS observation failed; check IIS permissions.");
        var text = stdout.GetAwaiter().GetResult();
        var evidence = JsonSerializer.Deserialize(text, PublisherIisJson.Default.StandaloneIisObservation)
            ?? throw new InvalidDataException("IIS observer produced no evidence.");
        return evidence;
    });
}

internal sealed record StandaloneIisInput(string Root, StandaloneIisTargetInput[] Targets);
internal sealed record StandaloneIisTargetInput(string SiteName, string Path, int Port,
    string Scheme, string? CertificateThumbprint);
