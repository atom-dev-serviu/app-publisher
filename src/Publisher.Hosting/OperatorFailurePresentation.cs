using Publisher.Grounding;

namespace Publisher.Hosting;

internal static class OperatorFailurePresentation
{
    internal static int Write(TextWriter error, PublisherOperatorException failure)
    {
        var (outcome, exit) = failure.Disposition switch
        {
            OperatorFailureDisposition.Rejected => ("Rejected", 3),
            OperatorFailureDisposition.FailedWithoutProvisioning => ("Failed", 4),
            OperatorFailureDisposition.FailedWithKnownEffects => ("Failed", 5),
            OperatorFailureDisposition.EffectsUncertain => ("Uncertain", 7),
            OperatorFailureDisposition.Cancelled => ("Cancelled", 6),
            OperatorFailureDisposition.RecordIncomplete => ("PartiallyCompleted", 8),
            _ => ("Failed", 1)
        };
        error.WriteLine($"{outcome} [{failure.Code}]: {failure.Message}");
        return exit;
    }
}
