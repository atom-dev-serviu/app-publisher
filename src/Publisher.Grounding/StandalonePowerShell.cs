using System.Diagnostics;

namespace Publisher.Grounding;

// Windows CreateProcess cannot accommodate a growing embedded PS script as
// -EncodedCommand. Execute it from a uniquely owned, ACL-restricted temporary
// file while retaining JSON over stdin. Never source a script from IIS,
// user-controlled deployment directories or an untrusted working directory.
internal static class StandalonePowerShell
{
    internal static PublisherOperatorException DescribeFailure(string resourceName, string failureMessage, int exitCode, string diagnostic)
    {
        var (code, prefix, phases, disposition) = resourceName switch
        {
            "Publisher.Grounding.ProvisionStandaloneIis.ps1" => ("APP12", "Standalone IIS provisioning failed at ",
                new[] { "preflight", "provisioning", "commit IIS", "ACL identity resolution", "ACL", "verify ACL", "verify IIS" },
                OperatorFailureDisposition.EffectsUncertain),
            "Publisher.Grounding.FinalizeStandaloneIis.ps1" => ("APP23", "Standalone IIS startup finalization failed at ",
                new[] { "preflight", "enable IIS automatic start", "verify persisted IIS auto start" },
                OperatorFailureDisposition.EffectsUncertain),
            _ => ("INS18", "", Array.Empty<string>(), OperatorFailureDisposition.FailedWithoutProvisioning)
        };
        var stage = phases.FirstOrDefault(phase => diagnostic.Split('\n').Any(line =>
            line.TrimEnd('\r').Equals(prefix + phase, StringComparison.Ordinal)));
        return new PublisherOperatorException(failureMessage + " PowerShell exit: " + exitCode +
            (stage is null ? "; substage not established." : "; substage: " + stage + "."), code, disposition);
    }

    public static string Run(string resourceName, string json, int timeoutMs,
        string failureMessage, Action<string>? syntheticDiagnostic = null)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new PlatformNotSupportedException("Standalone PowerShell requires x64 Windows.");
        using var resource = typeof(StandalonePowerShell).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new IOException("Required embedded standalone PowerShell script is missing.");
        var workspace = OwnedWorkspace.Create("app-publisher-standalone-script-");
        try
        {
            var scriptPath = Path.Combine(workspace.FullName, "invoke.ps1");
            using (var writer = new FileStream(scriptPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                resource.CopyTo(writer);
                writer.Flush(flushToDisk: true);
            }

            var executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-File", scriptPath })
                start.ArgumentList.Add(arg);
            using var process = Process.Start(start)
                ?? throw new IOException("Standalone PowerShell could not start.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            process.StandardInput.Write(json);
            process.StandardInput.Close();
            if (!process.WaitForExit(timeoutMs))
            {
                try { process.Kill(entireProcessTree: true); process.WaitForExit(); } catch { }
                throw new PublisherOperatorException("Standalone IIS operation timed out; actual state may be uncertain.",
                    "IIS02", OperatorFailureDisposition.EffectsUncertain);
            }
            var result = stdout.GetAwaiter().GetResult().Trim();
            var diagnostic = stderr.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
            {
                // Raw stderr can contain host information or effective settings.
                // An explicitly injected sink may receive it only inside CI's
                // disposable synthetic IIS fixture, never in a real deployment.
                if (syntheticDiagnostic is not null &&
                    Environment.GetEnvironmentVariable("APP_PUBLISHER_TEST_IIS_EXECUTION") == "true" &&
                    Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
                    syntheticDiagnostic(diagnostic);
                throw DescribeFailure(resourceName, failureMessage, process.ExitCode, diagnostic);
            }
            return result;
        }
        finally { OwnedWorkspace.Delete(workspace); }
    }
}
