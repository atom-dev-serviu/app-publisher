using Publisher.Grounding;

namespace Publisher.Hosting;

internal static class WorkspaceCommandLine
{
    internal static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (args is not ["workspace", "list"] &&
            args is not ["workspace", "release", _, _, "--confirm-stopped"])
        {
            error.WriteLine("Usage: workspace list | workspace release DRIVE: LEASE_GUID --confirm-stopped");
            return 2;
        }
        try
        {
            if (args is ["workspace", "list"])
            {
                var mappings = WorkspaceDriveInspection.List();
                if (mappings.Count == 0) output.WriteLine("No visible SUBST mappings in this execution context.");
                foreach (var m in mappings)
                    output.WriteLine($"{m.Drive}\t{m.State}\t{m.LeaseId?.ToString("D") ?? "-"}\t{m.PhysicalPath ?? "-"}");
                output.WriteLine("An inactive Publisher lease does not prove child processes have stopped. Unattributed mappings are never released by Publisher.");
                return 0;
            }
            if (!Guid.TryParse(args[3], out var id) || id == Guid.Empty)
            { error.WriteLine("Expected a nonempty workspace lease GUID."); return 2; }
            var path = WorkspaceDriveInspection.Release(args[2].ToUpperInvariant(), id, true);
            output.WriteLine("Succeeded: released the verified inactive workspace mapping. Physical workspace retained: " + path);
            return 0;
        }
        catch (PublisherOperatorException failure) { return OperatorFailurePresentation.Write(error, failure); }
        catch (Exception ex)
        {
            return OperatorFailurePresentation.Write(error, new PublisherOperatorException(
                "Workspace operation could not be verified (" + ex.GetType().Name + "). Inspect current mappings; no physical workspace deletion was requested.",
                "WKS10", args[1] == "release" ? OperatorFailureDisposition.EffectsUncertain : OperatorFailureDisposition.FailedWithoutProvisioning));
        }
    }
}
