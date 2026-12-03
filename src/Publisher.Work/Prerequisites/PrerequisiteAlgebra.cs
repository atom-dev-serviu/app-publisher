using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Planning.Features;
using Publisher.Work.Prerequisites.Features;

namespace Publisher.Work.Prerequisites;

public sealed class HostPrerequisiteAlgebra(PlanInitialInstallation.Algebra planning,
    Func<InitialInstallationCandidate, IO<HostPrerequisiteObservation>> observeHost) : CheckHostPrerequisites.Algebra
{
    public IO<Option<Profile>> Find(ProfileName name) => planning.Find(name);
    public IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository) => planning.ReadTags(repository);
    public IO<VerifiedCompositionObservation> InspectTagged(ResolvedPublicationTag version) => planning.InspectTagged(version);
    public IO<ImmutableArray<DeploymentBinding>> List(ProfileName profile, DeploymentEnvironment environment) => planning.List(profile, environment);
    public IO<IisEnvironmentObservation> Observe(DeploymentBindingSet bindings) => planning.Observe(bindings);
    public IO<HostPrerequisiteObservation> ObserveHost(InitialInstallationCandidate plan) => observeHost(plan);
}

public sealed class StagedPrerequisiteAlgebra(Func<InitialInstallationCandidate, IO<HostPrerequisiteObservation>> host,
    Func<PreparedComposition, IO<ArtifactRuntimeObservation>> runtimeObservation) : CheckStagedPrerequisites.Algebra
{
    public IO<HostPrerequisiteObservation> ObserveHost(InitialInstallationCandidate plan) => host(plan);
    public IO<ArtifactRuntimeObservation> ObserveRuntime(PreparedComposition preparation) => runtimeObservation(preparation);
}
