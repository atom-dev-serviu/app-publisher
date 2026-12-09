using LanguageExt.Common;
using Publisher.Grounding;
using Publisher.Work.Publications;

namespace Publisher.Hosting;

internal static class ProfilePublicationPresentation
{
    internal static int Write(TextWriter error, Error failure)
    {
        // Only the explicitly owned, fixed-language Work error identities
        // permit presentation of their message. Unknown effect errors are not
        // arbitrary process/configuration diagnostics safe to print.
        var (code, disposition) = failure.Code switch
        {
            InitialPublicationFailures.RevalidationRejected => ("PUB03", OperatorFailureDisposition.Rejected),
            InitialPublicationFailures.AdmissionRejected => ("PUB04", OperatorFailureDisposition.Rejected),
            InitialPublicationFailures.PreviousStateRestored => ("PUB06", OperatorFailureDisposition.FailedWithKnownEffects),
            InitialPublicationFailures.RecoveryUncertain => ("PUB07", OperatorFailureDisposition.EffectsUncertain),
            InitialPublicationFailures.HandoffRequiresIntervention => ("PUB08", OperatorFailureDisposition.EffectsUncertain),
            InitialPublicationFailures.StartupMayHaveOccurred => ("PUB09", OperatorFailureDisposition.EffectsUncertain),
            InitialPublicationFailures.JournalUncertain => ("PUB10", OperatorFailureDisposition.EffectsUncertain),
            InitialPublicationFailures.CancelledAndRecovered => ("PUB06", OperatorFailureDisposition.Cancelled),
            InitialPublicationFailures.CancelledAfterHandoff => ("PUB08", OperatorFailureDisposition.Cancelled),
            InitialPublicationFailures.CancelledWithPossibleStartup => ("PUB09", OperatorFailureDisposition.Cancelled),
            _ => ("PUB00", OperatorFailureDisposition.EffectsUncertain)
        };
        return OperatorFailurePresentation.Write(error, new PublisherOperatorException(
            code == "PUB00" ? "Publication result could not be classified. Inspect journal and authorized destinations; no automatic retry is authorized." :
                failure.Message, code, disposition));
    }
}
