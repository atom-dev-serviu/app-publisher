using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Planning.Features;
using Publisher.Work.Preparation;
using Publisher.Work.Preparation.Features;

namespace Publisher.RegressionTests;

public sealed partial class DifferentialPlanningTests
{
    private static VerifiedCompositionObservation SourceObservation(VersionedComposition composition) =>
        new(composition.Version.TagObject.Value, composition.Version.TargetObject.Value,
            new AppHostObservation(composition.Topology.Applications.Select(a =>
                new ApplicationDeclaration(a.Resource.Value, a.Project.Value, a.Health.Value,
                    a.ApplicationWaits.Select(x => x.Value).ToImmutableArray(),
                    a.InfrastructureWaits.Select(x => x.Value).ToImmutableArray())).ToImmutableArray()),
            composition.Sources.Select(s =>
                new GitlinkObservation(s.Path.Value, s.Repository.Value, s.Commit.Value,
                    s.Commit.Value, s.Direct)).ToImmutableArray(),
            composition.Participants.Select(p =>
                new ParticipantTagObservation(p.Source.Path.Value, p.Tag.Value,
                    p.TagObject.Value, p.Source.Commit.Value)).ToImmutableArray());

    private sealed class RecordingDifferentialBuilder(VersionedComposition checkout,
        string? failingBuild = null) : PrepareDifferentialComposition.Algebra
    {
        public List<string> Effects { get; } = [];

        public IO<SourceWorkspaceObservation> Acquire(ResolvedPublicationTag version) => IO.lift(() =>
        {
            Effects.Add("acquire");
            return new SourceWorkspaceObservation(Guid.NewGuid(),
                Path.Combine(Path.GetTempPath(), "publisher-selective-" + Guid.NewGuid().ToString("N")),
                SourceObservation(checkout));
        });

        public IO<Unit> Restore(PreparationWorkspace workspace, CompositionApplication app,
            DeploymentEnvironment env) => IO.lift(() =>
        {
            Effects.Add(app.Resource.Value + ":restore");
            return LanguageExt.Prelude.unit;
        });
        public IO<Unit> Build(PreparationWorkspace workspace, CompositionApplication app,
            DeploymentEnvironment env) => IO.lift(() =>
        {
            Effects.Add(app.Resource.Value + ":build");
            if (app.Resource.Value == failingBuild)
                throw new InvalidOperationException("Deliberately failing synthetic build.");
            return LanguageExt.Prelude.unit;
        });
        public IO<ArtifactObservation> Publish(PreparationWorkspace workspace, CompositionApplication app,
            DeploymentEnvironment env) => IO.lift(() =>
        {
            Effects.Add(app.Resource.Value + ":publish");
            return new ArtifactObservation(app.Resource.Value,
                Path.Combine(workspace.Directory.Value, "artifacts", app.Resource.Value),
                env.Value, Files());
        });
    }

    private static ImmutableArray<ArtifactObservation> ObservePrepared(PreparedDifferentialComposition prepared) =>
        prepared.Applications.Select(a => new ArtifactObservation(a.Application.Resource.Value,
            a.Directory.Value, a.Environment.Value,
            a.Manifest.Files.Select(f => new ArtifactFileObservation(f.RelativePath, f.Sha256, f.Length))
                .ToImmutableArray())).ToImmutableArray();

    [Fact]
    public void Selective_preparation_builds_only_the_new_product_and_preserves_four_existing_hosts()
    {
        var scenario = Scenario();
        var plan = Evaluate(scenario.Objective, scenario.Bindings, [scenario.Prior],
            scenario.Observed, Iis(scenario.Bindings));
        var scope = Require(DifferentialPreparationScope.Transform(new(plan)));
        Assert.Equal(new[] { Management.Resource }, scope.Selected.Select(a => a.Resource.Value).ToArray());
        Assert.Equal(4, scope.Conserved.Count());

        var builder = new RecordingDifferentialBuilder(scenario.Objective);
        var result = PrepareDifferentialComposition.Get(new(plan));
        Assert.Empty(builder.Effects); // All effects are deferred until Run.
        var accepted = Require(result.Run(builder)).Preparation;

        Assert.Equal(new[] { "acquire", Management.Resource + ":restore",
            Management.Resource + ":build", Management.Resource + ":publish" }, builder.Effects);
        Assert.Single(accepted.Applications);
        Assert.Equal(Management.Resource, accepted.Applications.Single().Application.Resource.Value);
        Assert.Equal(scenario.Objective, accepted.Workspace.Composition);
        Assert.Equal(scenario.Bindings.Environment, accepted.Environment);
        Assert.Equal(4, accepted.Scope.Conserved.Count());

        Assert.True(PreparedDifferentialComposition.Transform(new(scope, accepted.Workspace,
            ImmutableArray<PreparedApplication>.Empty)).IsFail);
        Assert.True(PreparedDifferentialComposition.Transform(new(scope, accepted.Workspace,
            ImmutableArray.Create(accepted.Applications.Single(), accepted.Applications.Single()))).IsFail);
        var artifacts = ObservePrepared(accepted);
        Assert.True(StagedDifferentialPreparation.Transform(new(accepted, plan,
            Iis(scenario.Bindings), artifacts)).IsSucc);
        var altered = artifacts.SetItem(0, artifacts[0] with
        {
            Files = artifacts[0].Files.SetItem(0,
                artifacts[0].Files[0] with { Sha256 = OtherDigest })
        });
        Assert.True(StagedDifferentialPreparation.Transform(new(accepted, plan,
            Iis(scenario.Bindings), altered)).IsFail);
    }

    [Fact]
    public void A_blocked_candidate_or_noop_prevents_source_acquisition_and_all_build_effects()
    {
        var scenario = Scenario();
        var unhealthy = scenario.Observed.Select(o => o.Resource == "accounts-hosting"
            ? o with { Healthy = false } : o).ToImmutableArray();
        var blocked = Evaluate(scenario.Objective, scenario.Bindings, [scenario.Prior],
            unhealthy, Iis(scenario.Bindings));
        Assert.True(blocked.HasBlocks);
        var builder = new RecordingDifferentialBuilder(scenario.Objective);
        Assert.True(PrepareDifferentialComposition.Get(new(blocked)).Run(builder).IsFail);
        Assert.Empty(builder.Effects);

        var landing = Versioned(false);
        var bindings = Bindings(landing, "existing");
        var prior = SuccessfulLanding(landing, bindings);
        var noChanges = Evaluate(landing, bindings, [prior], Observed(prior), Iis(bindings));
        Assert.False(noChanges.RequiresChanges);
        Assert.True(PrepareDifferentialComposition.Get(new(noChanges)).Run(builder).IsFail);
        Assert.Empty(builder.Effects);
    }

    [Fact]
    public void Source_drift_blocks_before_any_restore_build_or_publish()
    {
        var scenario = Scenario();
        var plan = Evaluate(scenario.Objective, scenario.Bindings, [scenario.Prior],
            scenario.Observed, Iis(scenario.Bindings));
        var changedCheckout = Versioned(true, RequestedAccountsPin);
        var builder = new RecordingDifferentialBuilder(changedCheckout);
        Assert.True(PrepareDifferentialComposition.Get(new(plan)).Run(builder).IsFail);
        Assert.Equal(new[] { "acquire" }, builder.Effects);
    }

    [Fact]
    public void A_selected_build_failure_stops_before_preparing_later_applications()
    {
        var objective = Versioned(true);
        var bindings = Bindings(objective, "fresh");
        var plan = Evaluate(objective, bindings, ImmutableArray<PublicationAttempt>.Empty,
            ImmutableArray<ObservedInstalledApplication>.Empty, Iis(bindings, allEmpty: true));
        Assert.Equal(5, Require(DifferentialPreparationScope.Transform(new(plan))).Selected.Count());
        var builder = new RecordingDifferentialBuilder(objective, failingBuild: "identities-hosting");
        Assert.True(PrepareDifferentialComposition.Get(new(plan)).Run(builder).IsFail);
        Assert.Contains("identities-hosting:build", builder.Effects);
        Assert.DoesNotContain("identities-hosting:publish", builder.Effects);
        Assert.DoesNotContain(builder.Effects, e => e.StartsWith("account-management-hosting:", StringComparison.Ordinal));
    }

    [Fact]
    public void Selective_stage_reobserves_after_preparation_and_rejects_drift_or_insufficient_capacity()
    {
        var scenario = Scenario();
        var name = scenario.Bindings.Profile;
        var profile = Require(Profile.Transform(new(name, scenario.Objective.Version.Repository,
            [DeploymentEnvironment.Staging])));

        var observation = new DifferentialReadOnlyFixture(profile, scenario.Objective,
            scenario.Bindings, [scenario.Prior], scenario.Observed);
        var builder = new RecordingDifferentialBuilder(scenario.Objective);
        var runtime = new DifferentialStagingAlgebra(observation, builder,
            prepared => IO.lift(() => ObservePrepared(prepared)));
        var request = new StageDifferentialPreparation.Request(name,
            scenario.Objective.Version.Tag, DeploymentEnvironment.Staging);
        var staged = Require(StageDifferentialPreparation.Get(request).Run(runtime)).Stage.Match(
            Some: x => x, None: () => throw new InvalidOperationException("Expected prepared artifacts."));
        Assert.Single(staged.Preparation.Applications);
        Assert.Equal(4, staged.Preparation.Scope.Conserved.Count());
        Assert.Equal(2, observation.Effects.Count(e => e == "installed"));
        Assert.Equal(2, observation.Effects.Count(e => e == "history"));
        Assert.Equal(new[] { "acquire", Management.Resource + ":restore",
            Management.Resource + ":build", Management.Resource + ":publish" }, builder.Effects);

        foreach (var mode in new[] { "tamper", "capacity" })
        {
            var basePlanning = new DifferentialReadOnlyFixture(profile, scenario.Objective,
                scenario.Bindings, [scenario.Prior], scenario.Observed);
            var changing = new ReobservingPlanning(basePlanning, mode);
            var selected = new RecordingDifferentialBuilder(scenario.Objective);
            var alternative = new DifferentialStagingAlgebra(changing, selected,
                p => IO.lift(() => ObservePrepared(p)));
            Assert.True(StageDifferentialPreparation.Get(request).Run(alternative).IsFail);
            Assert.Equal(2, changing.HealthReadCount);
            Assert.Contains(Management.Resource + ":publish", selected.Effects);
        }
    }

    [Fact]
    public void All_conserved_stage_succeeds_without_artifacts_and_rejects_later_drift()
    {
        var landing = Versioned(false);
        var bindings = Bindings(landing, "existing");
        var prior = SuccessfulLanding(landing, bindings);
        var profile = Require(Profile.Transform(new(bindings.Profile, landing.Version.Repository,
            [DeploymentEnvironment.Staging])));
        var observation = new DifferentialReadOnlyFixture(profile, landing, bindings, [prior], Observed(prior));
        var builder = new RecordingDifferentialBuilder(landing);
        var runtime = new DifferentialStagingAlgebra(observation, builder,
            _ => IO.lift<ImmutableArray<ArtifactObservation>>(() => throw new InvalidOperationException("No artifacts may be observed.")));
        var request = new StageDifferentialPreparation.Request(bindings.Profile, landing.Version.Tag, DeploymentEnvironment.Staging);
        var response = Require(StageDifferentialPreparation.Get(request).Run(runtime));
        Assert.True(response.NoChangesRequired);
        Assert.True(response.Stage.IsNone);
        Assert.False(response.Candidate.RequiresChanges);
        Assert.Empty(builder.Effects);
        Assert.Equal(2, observation.Effects.Count(e => e == "installed"));

        var changing = new ReobservingPlanning(new DifferentialReadOnlyFixture(profile, landing,
            bindings, [prior], Observed(prior)), "tamper");
        var alternative = new DifferentialStagingAlgebra(changing, builder,
            _ => IO.lift<ImmutableArray<ArtifactObservation>>(() => throw new InvalidOperationException("No artifacts.")));
        Assert.True(StageDifferentialPreparation.Get(request).Run(alternative).IsFail);
        Assert.Empty(builder.Effects);
    }

    private sealed class ReobservingPlanning(PlanDifferentialPublication.Algebra inner, string mode)
        : PlanDifferentialPublication.Algebra
    {
        private int iisReads;
        public int HealthReadCount { get; private set; }
        public IO<Option<Profile>> Find(ProfileName name) => inner.Find(name);
        public IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository) =>
            inner.ReadTags(repository);
        public IO<VerifiedCompositionObservation> InspectTagged(ResolvedPublicationTag version) =>
            inner.InspectTagged(version);
        public IO<ImmutableArray<DeploymentBinding>> List(ProfileName profile, DeploymentEnvironment environment) =>
            inner.List(profile, environment);
        public IO<ImmutableArray<PublicationAttempt>> List() => inner.List();
        public IO<IisEnvironmentObservation> ObserveIis(DeploymentBindingSet bindings) => IO.lift(() =>
        {
            var current = inner.ObserveIis(bindings).Run();
            iisReads++;
            if (mode == "capacity" && iisReads == 2)
                return current with { Targets = current.Targets.Select(t => t.Resource == Management.Resource
                    ? t with { FreeBytes = 1 } : t).ToImmutableArray() };
            return current;
        });
        public IO<ImmutableArray<ObservedInstalledApplication>> ObserveInstalled(VersionedComposition objective,
            DeploymentBindingSet bindings, ImmutableArray<PublicationAttempt> history) => IO.lift(() =>
        {
            var current = inner.ObserveInstalled(objective, bindings, history).Run();
            HealthReadCount++;
            if (mode == "tamper" && HealthReadCount == 2)
                return current.Select(o => o.Resource == "accounts-hosting"
                    ? o with { Healthy = false } : o).ToImmutableArray();
            return current;
        });
    }
}
