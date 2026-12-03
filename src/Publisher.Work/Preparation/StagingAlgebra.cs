using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Planning.Features;
using Publisher.Work.Preparation.Features;

namespace Publisher.Work.Preparation;

public sealed class StagingAlgebra(PlanInitialInstallation.Algebra planning, PrepareComposition.Algebra preparation,
    Func<PreparedComposition, IO<ImmutableArray<ArtifactObservation>>> observeArtifacts) : StageInitialInstallation.Algebra
{
    public IO<Option<Profile>> Find(ProfileName name) => planning.Find(name);
    public IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository) => planning.ReadTags(repository);
    public IO<VerifiedCompositionObservation> InspectTagged(ResolvedPublicationTag version) => planning.InspectTagged(version);
    public IO<ImmutableArray<DeploymentBinding>> List(ProfileName profile, DeploymentEnvironment environment) => planning.List(profile, environment);
    public IO<IisEnvironmentObservation> Observe(DeploymentBindingSet set) => planning.Observe(set);
    public IO<SourceWorkspaceObservation> Acquire(ResolvedPublicationTag version) => preparation.Acquire(version);
    public IO<Unit> Restore(PreparationWorkspace w, CompositionApplication a, DeploymentEnvironment e) => preparation.Restore(w, a, e);
    public IO<Unit> Build(PreparationWorkspace w, CompositionApplication a, DeploymentEnvironment e) => preparation.Build(w, a, e);
    public IO<ArtifactObservation> Publish(PreparationWorkspace w, CompositionApplication a, DeploymentEnvironment e) => preparation.Publish(w, a, e);
    public IO<ImmutableArray<ArtifactObservation>> ObserveArtifacts(PreparedComposition p) => observeArtifacts(p);
}
