namespace Publisher.Work.Publications;

// Numeric Error identities remain in Eff's failure channel. Hosting
// projects them to its public command codes; no exception text is forwarded.
public static class InitialPublicationFailures
{
    public const int RevalidationRejected = 6103;
    public const int AdmissionRejected = 6104;
    public const int PreviousStateRestored = 6106;
    public const int RecoveryUncertain = 6107;
    public const int HandoffRequiresIntervention = 6108;
    public const int StartupMayHaveOccurred = 6109;
    public const int JournalUncertain = 6110;
    public const int CancelledAndRecovered = 6111;
    public const int CancelledAfterHandoff = 6112;
    public const int CancelledWithPossibleStartup = 6113;
}
