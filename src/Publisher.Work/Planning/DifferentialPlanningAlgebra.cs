using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Planning.Features;
using Publisher.Work.Profiles.Features;
using Publisher.Work.Publications.Features;
using Publisher.Work.Sources.Features;

namespace Publisher.Work.Planning;

// Composition-root adapter. Each read is a capability, not implied adoption
// of an unrecognized installation or authority to change the environment.
public sealed class DifferentialPlanningAlgebra(InspectTaggedComposition.Algebra source,
    ListBindings.Algebra bindings, ListPublicationAttempts.Algebra journal,
    Func<DeploymentBindingSet, IO<IisEnvironmentObservation>> observeIis,
    Func<VersionedComposition, DeploymentBindingSet, ImmutableArray<PublicationAttempt>,
        IO<ImmutableArray<ObservedInstalledApplication>>> observeInstalled)
    : PlanDifferentialPublication.Algebra
{
    public IO<Option<Profile>> Find(ProfileName name) => source.Find(name);
    public IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository) =>
        source.ReadTags(repository);
    public IO<VerifiedCompositionObservation> InspectTagged(ResolvedPublicationTag version) =>
        source.InspectTagged(version);
    public IO<ImmutableArray<DeploymentBinding>> List(ProfileName profile, DeploymentEnvironment environment) =>
        bindings.List(profile, environment);
    public IO<ImmutableArray<PublicationAttempt>> List() => journal.List();
    public IO<IisEnvironmentObservation> ObserveIis(DeploymentBindingSet set) => observeIis(set);
    public IO<ImmutableArray<ObservedInstalledApplication>> ObserveInstalled(VersionedComposition objective,
        DeploymentBindingSet set, ImmutableArray<PublicationAttempt> history) =>
        observeInstalled(objective, set, history);
}
