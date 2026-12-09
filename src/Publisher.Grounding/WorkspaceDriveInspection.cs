namespace Publisher.Grounding;

public sealed record WorkspaceMappingObservation(string Drive, Guid? LeaseId, string? PhysicalPath, string State);

public static class WorkspaceDriveInspection
{
    public static IReadOnlyList<WorkspaceMappingObservation> List() => SourceWorkspaceDrive.ObserveMappings();

    // This is an explicit owner-authorized release, not automatic recovery.
    // The inactive lease alone cannot prove child processes are absent.
    public static string Release(string drive, Guid id, bool confirmStopped)
    {
        if (!confirmStopped)
            throw new PublisherOperatorException("Confirm all Publisher child processes and other uses of this drive have stopped before requesting release.", "WKS10");
        return SourceWorkspaceDrive.ReleaseInactiveMapping(drive, id);
    }
}
