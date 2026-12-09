using System.Collections.Immutable;
using LanguageExt;
using Publisher.Hosting;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Publications;
using Publisher.Work.Publications.Features;

namespace Publisher.RegressionTests;

public sealed partial class DifferentialPlanningTests
{
    private static StagedInitialInstallation InitialOutcomeFixture()
    {
        var landing = Versioned(false);
        var bindings = Bindings(landing, "initial-outcome");
        var prior = SuccessfulLanding(landing, bindings);
        var preparation = prior.CurrentState.Manifest.Preparation;
        var iis = Iis(bindings, allEmpty: true);
        var plan = Require(InitialInstallationCandidate.Transform(new(landing, bindings, iis)));
        var artifacts = preparation.Applications.Select(a => new ArtifactObservation(a.Application.Resource.Value,
            a.Directory.Value, a.Environment.Value, a.Manifest.Files.Select(x =>
                new ArtifactFileObservation(x.RelativePath, x.Sha256, x.Length)).ToImmutableArray())).ToImmutableArray();
        return Require(StagedInitialInstallation.Transform(new(plan, preparation, iis, artifacts)));
    }

    [Theory]
    [InlineData("revalidate", "PUB03", 3)]
    [InlineData("admission", "PUB04", 3)]
    [InlineData("copy", "PUB06", 5)]
    [InlineData("recovery", "PUB07", 7)]
    [InlineData("handoff", "PUB08", 6)]
    [InlineData("start", "PUB09", 7)]
    [InlineData("journal", "PUB10", 7)]
    public void Profile_publication_failure_keeps_outcome_and_curated_reason(string mode, string code, int exit)
    {
        var stage = InitialOutcomeFixture();
        PublicationAttempt? recorded = null;
        var effects = new List<string>();
        var now = DateTimeOffset.UtcNow;
        var journal = new PublicationJournalAlgebra(() => IO.lift(Guid.NewGuid),
            () => IO.lift(() => now = now.AddSeconds(1)),
            a => IO.lift(() => { if (mode == "admission") return false; recorded = a; return true; }),
            _ => IO.lift(() => recorded is null ? Option<PublicationAttempt>.None : LanguageExt.Prelude.Some(recorded)),
            (_, next) => IO.lift(() => { if (mode == "journal") return false; recorded = next; return true; }));
        IO<Unit> Effect(string phase) => IO.lift(() =>
        {
            effects.Add(phase);
            if (mode == phase || mode == "recovery" && phase == "copy")
                throw phase == "handoff" ? new OperationCanceledException("private") : new IOException("private");
            return LanguageExt.Prelude.unit;
        });
        var alg = new InstallationExecutionAlgebra(journal, _ => Effect("revalidate"), (_, _) => Effect("copy"),
            _ => Effect("start"), _ => Effect("health"), _ => Effect("recovery"),
            _ => Effect("cleanup"), () => IO.lift(() => false), _ => Effect("handoff"));
        var result = ExecuteInitialInstallation.Get(new(stage)).Run(alg);
        Assert.True(result.IsFail);
        using var writer = new StringWriter();
        Assert.Equal(exit, result.Match(Succ: _ => -1, Fail: e => ProfilePublicationPresentation.Write(writer, e)));
        Assert.Contains(code, writer.ToString());
        Assert.DoesNotContain("private", writer.ToString());
        if (mode is "revalidate" or "admission" or "journal") Assert.DoesNotContain("copy", effects);
        if (mode is "handoff" or "start" or "journal") Assert.DoesNotContain("recovery", effects);
        if (mode == "copy") Assert.True(recorded!.RecoveryVerified);
        if (mode is "recovery" or "handoff" or "start") Assert.True(recorded!.InterventionRequired);
    }

    [Fact]
    public void Profile_cleanup_warning_is_durable_and_final_health_is_still_required()
    {
        var stage = InitialOutcomeFixture();
        foreach (var finalHealthFails in new[] { false, true })
        {
            PublicationAttempt? recorded = null;
            var now = DateTimeOffset.UtcNow;
            var journal = new PublicationJournalAlgebra(() => IO.lift(Guid.NewGuid),
                () => IO.lift(() => now = now.AddSeconds(1)),
                a => IO.lift(() => { recorded = a; return true; }),
                _ => IO.lift(() => recorded is null ? Option<PublicationAttempt>.None : LanguageExt.Prelude.Some(recorded)),
                (_, next) => IO.lift(() => { recorded = next; return true; }));
            bool cleanup = false;
            IO<Unit> Ok() => IO.lift(() => LanguageExt.Prelude.unit);
            var alg = new InstallationExecutionAlgebra(journal, _ => Ok(), (_, _) => Ok(),
                _ => Ok(), _ => IO.lift(() =>
                {
                    if (cleanup && finalHealthFails) throw new IOException("private");
                    return LanguageExt.Prelude.unit;
                }), _ => throw new InvalidOperationException("Recovery is not authorized after startup."),
                _ => IO.lift<Unit>(() => { cleanup = true; throw new IOException("cleanup failed"); }),
                () => IO.lift(() => false), _ => Ok());
            var result = ExecuteInitialInstallation.Get(new(stage)).Run(alg);
            Assert.Equal(!finalHealthFails, result.IsSucc);
            Assert.True(recorded!.CleanupUnverified);
            Assert.Equal(!finalHealthFails, recorded.Succeeded);
            Assert.Equal(finalHealthFails, recorded.InterventionRequired);
            Assert.DoesNotContain(recorded.CurrentState.Events, e => e.Kind == PublicationEventKind.WorkspaceCleanupVerified);
        }
    }
}
