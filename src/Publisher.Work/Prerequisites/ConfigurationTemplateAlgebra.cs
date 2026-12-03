using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Prerequisites.Features;
using Publisher.Work.Sources.Features;

namespace Publisher.Work.Prerequisites;

public sealed class ConfigurationTemplateAlgebra(ResolvePublicationTag.Algebra source,
    Func<ResolvedPublicationTag, IO<VerifiedConfigurationDeclaration>> read,
    Func<Profile, DeploymentEnvironment, OperationalConfigurationContract, IO<string>> create) : GenerateConfigurationTemplates.Algebra
{
    public IO<Option<Profile>> Find(ProfileName name) => source.Find(name);
    public IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository) => source.ReadTags(repository);
    public IO<VerifiedConfigurationDeclaration> ReadDeclaration(ResolvedPublicationTag version) => read(version);
    public IO<string> CreateTemplates(Profile profile, DeploymentEnvironment environment, OperationalConfigurationContract contract) =>
        create(profile, environment, contract);
}
