using System.Diagnostics;

namespace Publisher.Grounding;

// Windows CreateProcess cannot accommodate a growing embedded PS script as
// -EncodedCommand. Execute it from a uniquely owned, ACL-restricted temporary
// file while retaining JSON over stdin. Never source a script from IIS,
// user-controlled deployment directories or an untrusted working directory.
internal static class StandalonePowerShell
{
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
                throw new TimeoutException("Standalone IIS operation timed out; actual state may be uncertain.");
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
                throw new IOException(failureMessage);
            }
            return result;
        }
        finally { OwnedWorkspace.Delete(workspace); }
    }
}
