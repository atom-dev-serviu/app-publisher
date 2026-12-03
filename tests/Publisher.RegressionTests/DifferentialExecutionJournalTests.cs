using System.Collections.Immutable;
using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;
using VSlices.Spaces;
using Publisher.Work.Preparation.Features;
using Publisher.Work.Publications.Features;

namespace Publisher.RegressionTests;

public sealed partial class DifferentialPlanningTests
{
    private static (StagedDifferentialPreparation Stage, PublicationAttempt Prior) JournalFixture()
    {
        var scenario = Scenario();
        var candidate = Evaluate(scenario.Objective, scenario.Bindings, [scenario.Prior],
            scenario.Observed, Iis(scenario.Bindings));
        var preparation = Require(PrepareDifferentialComposition.Get(new(candidate))
            .Run(new RecordingDifferentialBuilder(scenario.Objective))).Preparation;
        var stage = Require(StagedDifferentialPreparation.Transform(new(preparation, candidate,
            Iis(scenario.Bindings), ObservePrepared(preparation))));
        return (stage, scenario.Prior);
    }

    private static PublicationEvent JournalEvent(PublicationEventKind kind, DateTimeOffset time,
        ApplicationResourceReference? resource = null) =>
        Require(PublicationEvent.Transform(new(kind,
            resource is null ? Option<ApplicationResourceReference>.None : LanguageExt.Prelude.Some(resource),
            time)));

    [Fact]
    public void Differential_protocol_rejects_premature_success_wrong_resources_and_nonappend_evolution()
    {
        var (stage, _) = JournalFixture();
        var manifest = Require(DifferentialAttemptManifest.FromStage(stage));
        Assert.Equal(4, manifest.Conserved.Count());
        Assert.Single(manifest.Selected);
        Assert.Equal(5, manifest.Targets.Count());
        Assert.All(manifest.Conserved, conserved => Assert.Null(conserved.Artifact));
        Assert.NotNull(Assert.Single(manifest.Selected).Artifact);
        var id = Require(PublicationAttemptId.Transform(new(Guid.NewGuid())));
        var now = DateTimeOffset.UtcNow;
        var fresh = Require(DifferentialPublicationAttempt.Transform(new(id, manifest, now, [])));
        var selected = Assert.Single(manifest.Selected).Application.Resource;
        var conserved = manifest.Conserved.First().Application.Resource;
        var badTransitions = new[]
        {
            new[] { JournalEvent(PublicationEventKind.Succeeded, now.AddSeconds(1)) },
            new[] { JournalEvent(PublicationEventKind.CopyStarted, now.AddSeconds(1), conserved) },
            new[] { JournalEvent(PublicationEventKind.StartRequested, now.AddSeconds(1), selected) },
            new[] { JournalEvent(PublicationEventKind.CopyVerified, now.AddSeconds(1), selected) },
            new[] { JournalEvent(PublicationEventKind.ConservedReverified, now.AddSeconds(1)) }
        };
        foreach (var events in badTransitions)
            Assert.True(DifferentialPublicationAttempt.Transform(new(id, manifest, now,
                events.ToImmutableArray())).IsFail);

        var started = JournalEvent(PublicationEventKind.CopyStarted, now.AddSeconds(1), selected);
        var next = Require(fresh.Update(s => s with
        {
            Events = LanguageExt.Prelude.Seq<PublicationEvent>(started)
        }));
        Assert.True(DifferentialPublicationAttempt.Evolve(fresh.CurrentState, next.CurrentState).IsSucc);
        Assert.True(DifferentialPublicationAttempt.Evolve(next.CurrentState, fresh.CurrentState).IsFail);
        Assert.True(DifferentialPublicationAttempt.Evolve(next.CurrentState, next.CurrentState).IsFail);
    }

    [Fact]
    public void Complete_selective_history_requires_health_conservation_check_and_workspace_cleanup()
    {
        var (stage, _) = JournalFixture();
        var manifest = Require(DifferentialAttemptManifest.FromStage(stage));
        var resource = Assert.Single(manifest.Selected).Application.Resource;
        var id = Require(PublicationAttemptId.Transform(new(Guid.NewGuid())));
        var now = DateTimeOffset.UtcNow;
        var sequence = new (PublicationEventKind Kind, ApplicationResourceReference? Resource)[]
        {
            (PublicationEventKind.CopyStarted, resource),
            (PublicationEventKind.CopyVerified, resource),
            (PublicationEventKind.ConfigurationHandoffStarted, null),
            (PublicationEventKind.ConfigurationConfirmed, null),
            (PublicationEventKind.StartRequested, resource),
            (PublicationEventKind.HealthVerified, resource),
            (PublicationEventKind.ConservedReverified, null),
            (PublicationEventKind.WorkspaceCleanupStarted, null),
            (PublicationEventKind.WorkspaceCleanupVerified, null),
            (PublicationEventKind.Succeeded, null)
        };
        var all = sequence.Select((entry, i) =>
            JournalEvent(entry.Kind, now.AddSeconds(i + 1), entry.Resource)).ToImmutableArray();
        var successful = Require(DifferentialPublicationAttempt.Transform(new(id, manifest, now, all)));
        Assert.True(successful.Succeeded);
        Assert.False(successful.Unresolved);

        Assert.True(DifferentialPublicationAttempt.Transform(new(id, manifest, now,
            all.RemoveAt(6))).IsFail); // no conservation revalidation
        Assert.True(DifferentialPublicationAttempt.Transform(new(id, manifest, now,
            all.RemoveAt(8))).IsFail); // no verified cleanup
        Assert.True(DifferentialPublicationAttempt.Transform(new(id, manifest, now,
            all.RemoveAt(5))).IsFail); // selected health never verified

        var afterHandoff = all.Take(3).Append(JournalEvent(
            PublicationEventKind.FailedBeforeStartup, now.AddSeconds(20))).ToImmutableArray();
        Assert.True(DifferentialPublicationAttempt.Transform(new(id, manifest, now, afterHandoff)).IsFail);
        Assert.True(DifferentialPublicationAttempt.Transform(new(id, manifest, now,
            all.Add(JournalEvent(PublicationEventKind.CopyStarted, now.AddSeconds(20), resource)))).IsFail);
    }

    [Fact]
    public void Durable_differential_journal_records_intent_and_fails_closed_against_initial_publication()
    {
        var fixture = Directory.CreateTempSubdirectory("publisher-diff-journal-");
        try
        {
            var (stage, prior) = JournalFixture();
            var directory = Path.Combine(fixture.FullName, "journal");
            var initial = new FilePublicationJournal(directory).CreateAlgebra();

            // Reconstruct a normal first-cut success through the actual protected
            // journal and CAS transitions; avoid injecting a fake successful file.
            var current = Require(PublicationAttempt.Transform(new(prior.CurrentState.Id,
                prior.CurrentState.Manifest, prior.CurrentState.OpenedAt, [])));
            Assert.True(initial.TryCreate(current).Run());
            foreach (var @event in prior.CurrentState.Events)
            {
                var next = Require(current.Update(state => state with
                {
                    Events = LanguageExt.Prelude.Seq<PublicationEvent>(
                        state.Events.Append(@event).ToArray())
                }));
                Assert.True(initial.TryAdvance(current, next).Run());
                current = next;
            }
            Assert.True(current.Succeeded);

            var journal = new FileDifferentialPublicationJournal(directory);
            var alg = journal.CreateAlgebra();
            var opened = Require(OpenDifferentialAttempt.Get(new(stage)).Run(alg)).Attempt;
            var found = Assert.Single(journal.List().Run());
            Assert.Equal(opened, found);
            Assert.False(found.Succeeded);
            Assert.True(found.Unresolved);

            // A second open for the same target is denied at the shared gate.
            Assert.True(OpenDifferentialAttempt.Get(new(stage)).Run(alg).IsFail);
            Assert.Single(journal.List().Run());
            Assert.ThrowsAny<Exception>(() => new FilePublicationJournal(directory)
                .CreateListingAlgebra().List().Run());

            var resource = Assert.Single(found.CurrentState.Manifest.Selected).Application.Resource;
            var started = Require(RecordDifferentialEvent.Get(new(opened.CurrentState.Id,
                PublicationEventKind.CopyStarted, LanguageExt.Prelude.Some(resource))).Run(alg)).Attempt;
            Assert.Single(started.CurrentState.Events);

            // CAS rejects a stale append even if the proposed event is valid.
            var stale = Require(opened.Update(state => state with
            {
                Events = LanguageExt.Prelude.Seq<PublicationEvent>(
                    JournalEvent(PublicationEventKind.CopyStarted,
                        DateTimeOffset.UtcNow.AddSeconds(2), resource))
            }));
            Assert.False(alg.TryAdvance(opened, stale).Run());

            var failed = Require(RecordDifferentialEvent.Get(new(opened.CurrentState.Id,
                PublicationEventKind.FailedBeforeStartup,
                Option<ApplicationResourceReference>.None)).Run(alg)).Attempt;
            Assert.False(failed.RecoveryVerified);
            _ = Require(RecordDifferentialEvent.Get(new(opened.CurrentState.Id,
                PublicationEventKind.RecoveryStarted, Option<ApplicationResourceReference>.None)).Run(alg));
            var recovered = Require(RecordDifferentialEvent.Get(new(opened.CurrentState.Id,
                PublicationEventKind.RecoveryVerified, Option<ApplicationResourceReference>.None)).Run(alg)).Attempt;
            Assert.True(recovered.RecoveryVerified);
            Assert.False(recovered.Unresolved);
            Assert.Equal(recovered, Assert.Single(new FileDifferentialPublicationJournal(directory).List().Run()));
            Assert.Single(new FilePublicationJournal(directory).CreateListingAlgebra().List().Run());
        }
        finally { fixture.Delete(recursive: true); }
    }

    [Fact]
    public void Differential_admission_rejects_missing_or_changed_prior_provenance()
    {
        var (stage, prior) = JournalFixture();
        var manifest = Require(DifferentialAttemptManifest.FromStage(stage));
        var id = Require(PublicationAttemptId.Transform(new(Guid.NewGuid())));
        var attempt = Require(DifferentialPublicationAttempt.Transform(new(id, manifest,
            DateTimeOffset.UtcNow, [])));
        Assert.True(DifferentialAttemptAdmission.Transform(new(attempt, [prior],
            ImmutableArray<DifferentialPublicationAttempt>.Empty)).IsSucc);
        Assert.True(DifferentialAttemptAdmission.Transform(new(attempt,
            ImmutableArray<PublicationAttempt>.Empty,
            ImmutableArray<DifferentialPublicationAttempt>.Empty)).IsFail);
        var pending = Require(PublicationAttempt.Transform(new(prior.CurrentState.Id,
            prior.CurrentState.Manifest, prior.CurrentState.OpenedAt, [])));
        Assert.True(DifferentialAttemptAdmission.Transform(new(attempt, [pending],
            ImmutableArray<DifferentialPublicationAttempt>.Empty)).IsFail);
        Assert.True(DifferentialAttemptAdmission.Transform(new(attempt, [prior], [attempt])).IsFail);
    }
}
