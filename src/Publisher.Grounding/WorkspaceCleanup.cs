namespace Publisher.Grounding;

// Cleanup affects private temporary resources, not the installation objective.
// A durable warning is distinct from verified cleanup. Journal persistence
// failures still propagate; this helper cannot certify an installation.
internal static class WorkspaceCleanup
{
    internal static void Complete(Action cleanup, Action releaseMappings,
        Action<string> record, Action<string>? report, Func<string[]> physicalPaths)
    {
        record("WorkspaceCleanupStarted");
        try { cleanup(); }
        catch (Exception)
        {
            var releaseFailed = false;
            try { releaseMappings(); } catch { releaseFailed = true; }
            record("WorkspaceCleanupWarning");
            var paths = physicalPaths();
            var message = "Warning [APP28]: temporary workspace cleanup could not be verified." +
                (paths.Length == 0 ? "" : " Owned physical workspace locations: " + string.Join("; ", paths) + ".") +
                (releaseFailed ? " Virtual drive release also could not be verified. Do not remove an unrecognized mapping." : "") +
                " Final installation checks will still run.";
            try { report?.Invoke(message); } catch { /* warning remains durable */ }
            return;
        }
        record("WorkspaceCleanupVerified");
    }
}
