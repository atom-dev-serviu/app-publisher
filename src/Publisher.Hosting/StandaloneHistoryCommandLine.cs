using Publisher.Grounding;

namespace Publisher.Hosting;

internal static class StandaloneHistoryCommandLine
{
    internal static int Run(string[] args, TextWriter output, TextWriter error)
    {
        int Fail(string message) { error.WriteLine(message); return 2; }
        string? explicitRoot = null;
        if (args.Length >= 2 && args[^2] == "--root")
        {
            explicitRoot = args[^1];
            args = args[..^2];
        }
        if (args is not ["attempt", "list"] && args is not ["attempt", "status", _] &&
            args is not ["state", "list"])
            return Fail("Usage: attempt list | attempt status GUID | state list [--root PATH].");
        Guid id = Guid.Empty;
        if (args is ["attempt", "status", var raw] && (!Guid.TryParse(raw, out id) || id == Guid.Empty))
            return Fail("Invalid attempt identity; expected a nonempty GUID.");
        try
        {
            if (!OperatingSystem.IsWindows())
                throw new PublisherOperatorException("Standalone history inspection requires a local Windows installation root.", "HIS01");
            var root = StandaloneLocalOptions.ResolveRoot(explicitRoot, Directory.GetCurrentDirectory()).Value;
            output.WriteLine("Installation root: " + root);
            if (args is ["state", "list"])
            {
                var state = StandaloneHistory.State(root);
                output.WriteLine("Recorded ledger head: " + (state.Head ?? "none"));
                foreach (var site in state.Sites)
                    output.WriteLine($"{site.Site}\t{site.Commit}\t{site.Scheme}:{site.Port}");
                output.WriteLine("Historical verified-state ledger only; current IIS, files and health were not inspected.");
                return 0;
            }
            IReadOnlyList<StandaloneHistory.Attempt> attempts = id == Guid.Empty
                ? StandaloneHistory.List(root) : [StandaloneHistory.Find(root, id)];
            if (attempts.Count == 0) output.WriteLine("No recorded standalone attempts.");
            foreach (var attempt in attempts)
            {
                output.WriteLine($"{attempt.Id:D}\t{attempt.Kind}\t{attempt.Events[^1].Phase}\t{string.Join(", ", attempt.Targets)}");
                output.WriteLine(attempt.Closed ? "Recorded closure without installation." :
                    attempt.Events[^1].Phase == "Succeeded" ? "Recorded origin success; current operational state is not inferred." :
                    attempt.PreparationOnly ? "Recognized preparation-only history; reobserve the requested targets before retry." :
                    "Unresolved or incomplete history; inspect effects before retry.");
                if (id != Guid.Empty)
                    foreach (var e in attempt.Events)
                        output.WriteLine($"{e.At:O}\t{e.Phase}\t{e.Target ?? "-"}");
                if (attempt.Events.Any(e => e.Phase == "WorkspaceCleanupWarning"))
                    output.WriteLine("Warning [APP28]: workspace cleanup was not verified in this attempt.");
                output.WriteLine("Diagnostic file: " + (attempt.DiagnosticFile ?? "not recorded"));
            }
            return 0; // Successfully observing a failed attempt is a successful query.
        }
        catch (PublisherOperatorException failure) { return OperatorFailurePresentation.Write(error, failure); }
    }
}
