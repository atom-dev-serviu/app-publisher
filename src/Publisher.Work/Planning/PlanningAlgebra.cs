using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Planning.Features;
using Publisher.Work.Profiles.Features;
using Publisher.Work.Sources.Features;

namespace Publisher.Work.Planning;

public sealed class PlanningAlgebra(InspectTaggedComposition.Algebra sources, ListBindings.Algebra bindings,
    Func<DeploymentBindingSet, IO<IisEnvironmentObservation>> observe) : PlanInitialInstallation.Algebra
{
    public IO<Option<Profile>> Find(ProfileName name) => sources.Find(name);
    public IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository) => sources.ReadTags(repository);
    public IO<VerifiedCompositionObservation> InspectTagged(ResolvedPublicationTag version) => sources.InspectTagged(version);
    public IO<ImmutableArray<DeploymentBinding>> List(ProfileName profile, DeploymentEnvironment environment) => bindings.List(profile, environment);
    public IO<IisEnvironmentObservation> Observe(DeploymentBindingSet set) => observe(set);
}
