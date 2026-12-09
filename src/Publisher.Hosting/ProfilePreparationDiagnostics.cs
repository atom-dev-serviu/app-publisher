using LanguageExt;
using Publisher.Grounding;

namespace Publisher.Hosting;

// Observe curated exceptions before LanguageExt projects them to its Error
// channel; never replace a failed effect with a successful response.
internal sealed class ProfilePreparationDiagnostics
{
    private PublisherOperatorException? failure;

    internal IO<T> Capture<T>(IO<T> operation, string stage) => IO.lift(() =>
    {
        try { return operation.Run(); }
        catch (Exception ex)
        {
            Remember(ex, stage);
            throw;
        }
    });

    internal void Remember(Exception ex, string stage)
    {
        var preparation = StandaloneFailure.Find<PreparationCommandFailedException>(ex);
        failure = preparation is not null
            ? new PublisherOperatorException(preparation.Message +
                " No Publisher deployment was requested by preparation; inspect the retained workspace before retry.",
                StandaloneFailure.BuildCode(preparation.Diagnostic), OperatorFailureDisposition.FailedWithoutProvisioning)
            : StandaloneFailure.Find<PublisherOperatorException>(ex) ??
              new PublisherOperatorException(stage + " failed (" + ex.GetType().Name + "). No Publisher deployment was requested by this stage.",
                "ExecutionFailed", OperatorFailureDisposition.FailedWithoutProvisioning);
    }

    internal int Write(TextWriter error, string fallback) =>
        OperatorFailurePresentation.Write(error, failure ?? new PublisherOperatorException(fallback, "APP02"));

    internal bool HasFailure => failure is not null;
}
