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
        if (failure is not null) return;
        var preparation = Find<PreparationCommandFailedException>(ex);
        failure = preparation is not null
            ? new PublisherOperatorException(preparation.Message +
                " No Publisher deployment was requested by preparation; inspect the retained workspace before retry.",
                preparation.Diagnostic.ReasonCode, OperatorFailureDisposition.FailedWithoutProvisioning)
            : Find<PublisherOperatorException>(ex) ??
              new PublisherOperatorException(stage + " failed (" + ex.GetType().Name + "). No Publisher deployment was requested by this stage.",
                "ExecutionFailed", OperatorFailureDisposition.FailedWithoutProvisioning);
    }

    internal int Write(TextWriter error, string fallback, string? modelMessage = null) =>
        OperatorFailurePresentation.Write(error, failure ?? (modelMessage switch
        {
            "Requested environment is not configured for this profile." =>
                new PublisherOperatorException("Requested environment is not configured for this profile.", "PRO01"),
            _ => new PublisherOperatorException(fallback, "APP02")
        }));

    internal bool HasFailure => failure is not null;

    private static T? Find<T>(Exception failure) where T : Exception
    {
        for (Exception? current = failure; current is not null; current = current.InnerException)
            if (current is T found) return found;
        return null;
    }
}
