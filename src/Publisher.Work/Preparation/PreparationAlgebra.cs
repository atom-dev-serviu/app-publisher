using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Preparation.Features;
using Publisher.Work.Sources.Features;

namespace Publisher.Work.Preparation;

public sealed class PreparationAlgebra(ResolvePublicationTag.Algebra sources,
    Func<ResolvedPublicationTag, IO<SourceWorkspaceObservation>> acquire,
    Func<PreparationWorkspace, CompositionApplication, DeploymentEnvironment, IO<Unit>> restore,
    Func<PreparationWorkspace, CompositionApplication, DeploymentEnvironment, IO<Unit>> build,
    Func<PreparationWorkspace, CompositionApplication, DeploymentEnvironment, IO<ArtifactObservation>> publish)
    : PrepareComposition.Algebra, PrepareDifferentialComposition.Algebra
{
    public IO<Option<Profile>> Find(ProfileName name) => sources.Find(name);
    public IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository) => sources.ReadTags(repository);
    public IO<SourceWorkspaceObservation> Acquire(ResolvedPublicationTag version) => acquire(version);
    public IO<Unit> Restore(PreparationWorkspace w, CompositionApplication a, DeploymentEnvironment e) => restore(w, a, e);
    public IO<Unit> Build(PreparationWorkspace w, CompositionApplication a, DeploymentEnvironment e) => build(w, a, e);
    public IO<ArtifactObservation> Publish(PreparationWorkspace w, CompositionApplication a, DeploymentEnvironment e) => publish(w, a, e);
}
