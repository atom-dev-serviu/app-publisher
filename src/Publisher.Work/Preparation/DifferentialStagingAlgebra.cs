using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Planning.Features;
using Publisher.Work.Preparation.Features;

namespace Publisher.Work.Preparation;

// Assemble existing read-only planning and owned-workspace build capabilities.
// There is deliberately no IIS write/copy/start/journal-advance capability here.
public sealed class DifferentialStagingAlgebra(PlanDifferentialPublication.Algebra planning,
    PrepareDifferentialComposition.Algebra preparation,
    Func<PreparedDifferentialComposition, IO<ImmutableArray<ArtifactObservation>>> observeArtifacts)
    : StageDifferentialPreparation.Algebra
{
    public IO<Option<Profile>> Find(ProfileName name) => planning.Find(name);
    public IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository) =>
        planning.ReadTags(repository);
    public IO<VerifiedCompositionObservation> InspectTagged(ResolvedPublicationTag version) =>
        planning.InspectTagged(version);
    public IO<ImmutableArray<DeploymentBinding>> List(ProfileName profile, DeploymentEnvironment environment) =>
        planning.List(profile, environment);
    public IO<ImmutableArray<PublicationAttempt>> List() => planning.List();
    public IO<IisEnvironmentObservation> ObserveIis(DeploymentBindingSet bindings) => planning.ObserveIis(bindings);
    public IO<ImmutableArray<ObservedInstalledApplication>> ObserveInstalled(VersionedComposition objective,
        DeploymentBindingSet bindings, ImmutableArray<PublicationAttempt> history) =>
        planning.ObserveInstalled(objective, bindings, history);
    public IO<SourceWorkspaceObservation> Acquire(ResolvedPublicationTag version) => preparation.Acquire(version);
    public IO<Unit> Restore(PreparationWorkspace workspace, CompositionApplication app, DeploymentEnvironment env) =>
        preparation.Restore(workspace, app, env);
    public IO<Unit> Build(PreparationWorkspace workspace, CompositionApplication app, DeploymentEnvironment env) =>
        preparation.Build(workspace, app, env);
    public IO<ArtifactObservation> Publish(PreparationWorkspace workspace, CompositionApplication app, DeploymentEnvironment env) =>
        preparation.Publish(workspace, app, env);
    public IO<ImmutableArray<ArtifactObservation>> ObserveArtifacts(PreparedDifferentialComposition prepared) =>
        observeArtifacts(prepared);
}
