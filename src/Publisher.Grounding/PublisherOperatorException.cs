namespace Publisher.Grounding;

// Disposition is evidence about effects, not a CLI exit code.
public enum OperatorFailureDisposition
{
    Rejected, FailedWithoutProvisioning, EffectsUncertain, Cancelled, RecordIncomplete, FailedWithKnownEffects
}

// Only curated text, never arbitrary inner exception or subprocess output.
public sealed class PublisherOperatorException(
    string message, string code = "APP04",
    OperatorFailureDisposition disposition = OperatorFailureDisposition.Rejected) : IOException(message)
{
    public string Code { get; } = code;
    public OperatorFailureDisposition Disposition { get; } = disposition;
}
