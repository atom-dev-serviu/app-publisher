using System.Diagnostics;

namespace Publisher.Grounding;

internal static class PreparationProcess
{
    internal static void Run(ProcessStartInfo start, string phase, string participant,
        string project, string physicalWorkspace, int timeoutMs)
    {
        var watch = Stopwatch.StartNew();
        Process process;
        try { process = Process.Start(start) ?? throw new InvalidOperationException("Process did not start."); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            throw new PreparationCommandFailedException(new(phase, participant, project, null,
                watch.ElapsedMilliseconds, "ProcessStartFailed", [], [], physicalWorkspace));
        }
        using (process)
        {
            var stdout = SafeBuildOutputCodes.Drain(process.StandardOutput, start.WorkingDirectory);
            var stderr = SafeBuildOutputCodes.Drain(process.StandardError, start.WorkingDirectory);
            bool timedOut = !process.WaitForExit(timeoutMs);
            if (timedOut)
            {
                try { process.Kill(entireProcessTree: true); process.WaitForExit(5000); }
                catch { }
            }
            bool drained;
            try { drained = Task.WaitAll(new Task[] { stdout, stderr }, 5000); }
            catch (AggregateException) { drained = false; }
            var results = new[] { stdout, stderr }.Where(t => t.IsCompletedSuccessfully).Select(t => t.Result).ToArray();
            var codes = results.SelectMany(x => x.Codes).Distinct(StringComparer.Ordinal)
                .OrderBy(x => x, StringComparer.Ordinal).Take(16).ToArray();
            var details = results.SelectMany(x => x.Details).Distinct().Take(16).ToArray();
            if (timedOut || !drained || process.ExitCode != 0)
            {
                var classification = timedOut ? "ProcessTimeout" : !drained ? "DiagnosticStreamIncomplete" :
                    SafeBuildOutputCodes.Failure(phase, false, codes, results.Any(x => x.HasFrontendFailure));
                throw new PreparationCommandFailedException(new(phase, participant, project,
                    timedOut ? null : process.ExitCode, watch.ElapsedMilliseconds,
                    classification, codes, details, physicalWorkspace));
            }
        }
    }
}
