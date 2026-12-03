using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LanguageExt;
using Publisher.Spaces.Definitions;

namespace Publisher.Grounding;

// Only new empty local IIS sites and pools. The embedded script is fixed;
// plan data travels over stdin, not through shell interpolation.
public sealed class LaboratoryIisProvisioner
{
    public IO<Unit> Provision(LaboratoryProfilePlan plan) => IO.lift(() =>
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new PlatformNotSupportedException("Laboratory IIS provisioning requires 64-bit Windows.");
        plan.HttpsCertificate.Match(
            Some: certificate => { LocalHttpsCertificateInspector.RequireTrusted(certificate, "localhost"); return true; },
            None: () => true);
        var assembly = typeof(LaboratoryIisProvisioner).Assembly;
        using var stream = assembly.GetManifestResourceStream("Publisher.Grounding.ProvisionLaboratoryIis.ps1")
            ?? throw new InvalidOperationException("Embedded IIS provisioner is missing.");
        using var reader = new StreamReader(stream);
        string script = reader.ReadToEnd();
        string powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
        var start = new ProcessStartInfo(powershell)
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, CreateNoWindow = true
        };
        foreach (string arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand",
            Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Windows PowerShell.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.StandardInput.Write(JsonSerializer.Serialize(new
        {
            Root = plan.Root.Value,
            CertificateThumbprint = plan.HttpsCertificate.Match<string?>(Some: c => c.Value, None: () => null),
            Sites = plan.Targets.Select(t => new
            {
                Name = t.Binding.Application.SiteName,
                Pool = t.Pool.Value,
                Path = t.Destination.Value,
                Port = new Uri(t.Binding.Address.Value).Port
            }).ToArray()
        }));
        process.StandardInput.Close();
        if (!process.WaitForExit(120_000))
        {
            // Do not terminate a possibly in-progress IIS configuration commit.
            throw new TimeoutException("IIS provisioning timed out; the process may still be running. Inspect resources before retrying.");
        }
        var output = stdout.GetAwaiter().GetResult().Trim();
        var error = stderr.GetAwaiter().GetResult().Trim();
        if (process.ExitCode != 0 || output != "LAB_IIS_CREATED")
            throw new InvalidOperationException("Laboratory IIS provisioning failed: " +
                (error.Length <= 1800 ? error : error[..1800]) +
                ". If any resources were created, inspect them before retrying; nothing is automatically removed.");
        return LanguageExt.Prelude.unit;
    });
}
