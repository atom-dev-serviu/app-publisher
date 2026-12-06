using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Work.Publications;
using Publisher.Work.Publications.Features;

namespace Publisher.RegressionTests;

public sealed partial class DifferentialPlanningTests
{
    private sealed class SimulatedDifferentialExecutor(StagedDifferentialPreparation stage,
        string failure = "", bool denyJournal = false)
    {
        private DifferentialPublicationAttempt? current;
        private int writes;
        public List<string> Effects { get; } = [];
        public DifferentialPublicationAttempt? Recorded => current;

        private static IO<Unit> Perform(Action action) => IO.lift(() =>
        {
            action();
            return LanguageExt.Prelude.unit;
        });

        public DifferentialExecutionAlgebra Algebra()
        {
            var journal = new DifferentialJournalAlgebra(
                () => IO.lift(Guid.NewGuid),
                () => IO.lift(() => DateTimeOffset.UtcNow),
                attempt => IO.lift(() =>
                {
                    Effects.Add("journal:open");
                    if (current is not null) return false;
                    current = attempt;
                    return true;
                }),
                id => IO.lift(() => current is not null && current.CurrentState.Id == id
                    ? LanguageExt.Prelude.Some(current) : Option<DifferentialPublicationAttempt>.None),
                (expected, next) => IO.lift(() =>
                {
                    writes++;
                    if (denyJournal && writes == 2) return false;
                    if (current != expected) return false;
                    current = next;
                    Effects.Add("journal:" + next.CurrentState.Events.Last().Kind.Value);
                    return true;
                }),
                () => IO.lift(() => current is null
                    ? ImmutableArray<DifferentialPublicationAttempt>.Empty
                    : ImmutableArray.Create(current)));

            return new DifferentialExecutionAlgebra(journal,
                observed => Perform(() =>
                {
                    Assert.Same(stage, observed);
                    Effects.Add("revalidate");
                    if (failure == "revalidate") throw new InvalidOperationException();
                }),
                target => Perform(() =>
                {
                    Effects.Add("copy:" + target.Application.Resource.Value);
                    if (failure == "copy") throw new InvalidOperationException();
                }),
                observed => Perform(() =>
                {
                    Effects.Add("owner-handoff");
                    if (failure == "owner") throw new InvalidOperationException();
                }),
                target => Perform(() =>
                {
                    Effects.Add("start:" + target.Application.Resource.Value);
                    if (failure == "start") throw new InvalidOperationException();
                }),
                target => Perform(() =>
                {
                    Effects.Add("health:" + target.Application.Resource.Value);
                    if (failure == "health") throw new InvalidOperationException();
                }),
                observed => Perform(() =>
                {
                    Effects.Add("verify-conserved");
                    if (failure == "conservation") throw new InvalidOperationException();
                }),
                observed => Perform(() => Effects.Add("recover")),
                workspace => Perform(() => Effects.Add("cleanup")),
                () => IO.lift(() => false));
        }
    }

    [Fact]
    public void Selective_executor_journals_new_host_only_and_reverifies_four_conserved()
    {
        var (stage, _) = JournalFixture();
        var fake = new SimulatedDifferentialExecutor(stage);
        var response = Require(ExecuteDifferentialInstallation.Get(new(stage)).Run(fake.Algebra()));
        Assert.True(response.Attempt.Succeeded);
        Assert.False(response.Attempt.Unresolved);
        Assert.Equal(response.Attempt, fake.Recorded);
        Assert.Equal(4, stage.Candidate.Decisions.Count(d => d.Operation == DifferentialOperationKind.Conserve));

        var copied = fake.Effects.Where(e => e.StartsWith("copy:", StringComparison.Ordinal)).ToArray();
        var started = fake.Effects.Where(e => e.StartsWith("start:", StringComparison.Ordinal)).ToArray();
        Assert.Equal(new[] { "copy:" + Management.Resource }, copied);
        Assert.Equal(new[] { "start:" + Management.Resource }, started);
        Assert.Equal(2, fake.Effects.Count(e => e == "health:" + Management.Resource));
        Assert.Equal(1, fake.Effects.Count(e => e == "verify-conserved"));
        Assert.Equal(1, fake.Effects.Count(e => e == "cleanup"));

        Assert.True(fake.Effects.IndexOf("journal:open") < fake.Effects.IndexOf("copy:" + Management.Resource));
        Assert.True(fake.Effects.IndexOf("journal:CopyStarted") < fake.Effects.IndexOf("copy:" + Management.Resource));
        Assert.True(fake.Effects.IndexOf("journal:ConfigurationHandoffStarted") < fake.Effects.IndexOf("owner-handoff"));
        Assert.True(fake.Effects.IndexOf("journal:StartRequested") < fake.Effects.IndexOf("start:" + Management.Resource));
        Assert.True(fake.Effects.IndexOf("verify-conserved") < fake.Effects.IndexOf("journal:ConservedReverified"));
        Assert.True(fake.Effects.IndexOf("journal:WorkspaceCleanupStarted") < fake.Effects.IndexOf("cleanup"));
        Assert.Equal("journal:Succeeded", fake.Effects.Last());
    }

    [Theory]
    [InlineData("revalidate", false, false, false)]
    [InlineData("copy", true, false, true)]
    [InlineData("owner", true, true, false)]
    [InlineData("start", true, true, false)]
    [InlineData("health", true, true, false)]
    [InlineData("conservation", true, true, false)]
    public void Failure_never_claims_success_and_only_recovers_before_owner_handoff(
        string failure, bool journalOpened, bool intervention, bool recover)
    {
        var (stage, _) = JournalFixture();
        var fake = new SimulatedDifferentialExecutor(stage, failure);
        Assert.True(ExecuteDifferentialInstallation.Get(new(stage)).Run(fake.Algebra()).IsFail);
        Assert.Equal(journalOpened, fake.Recorded is not null);
        if (!journalOpened)
        {
            Assert.DoesNotContain(fake.Effects, e => e.StartsWith("journal:", StringComparison.Ordinal));
            return;
        }

        Assert.False(fake.Recorded!.Succeeded);
        Assert.Equal(intervention, fake.Recorded.InterventionRequired);
        Assert.Equal(recover, fake.Recorded.RecoveryVerified);
        Assert.Equal(recover, fake.Effects.Contains("recover"));
        Assert.DoesNotContain(fake.Effects, e => e == "journal:Succeeded");
        Assert.DoesNotContain(fake.Effects, e => e.StartsWith("start:", StringComparison.Ordinal) &&
            failure is "copy" or "owner");
        if (intervention) Assert.DoesNotContain("recover", fake.Effects);
    }

    [Fact]
    public void Journal_uncertainty_forbids_recovery_or_any_subsequent_mutation()
    {
        var (stage, _) = JournalFixture();
        var fake = new SimulatedDifferentialExecutor(stage, denyJournal: true);
        Assert.True(ExecuteDifferentialInstallation.Get(new(stage)).Run(fake.Algebra()).IsFail);
        Assert.NotNull(fake.Recorded);
        Assert.True(fake.Recorded!.Unresolved);
        Assert.Equal(new[] { "revalidate", "journal:open", "journal:CopyStarted",
            "copy:" + Management.Resource }, fake.Effects);
        Assert.DoesNotContain("recover", fake.Effects);
        Assert.DoesNotContain("owner-handoff", fake.Effects);
        Assert.DoesNotContain("cleanup", fake.Effects);
    }
}
