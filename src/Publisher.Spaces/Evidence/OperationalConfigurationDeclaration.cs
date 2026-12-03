using System.Collections.Immutable;

namespace Publisher.Spaces.Evidence;

// Source-owner declaration. Contains names and public requirements, never credentials.
// A missing list is invalid; an explicit empty list means no requirements of that kind.
public sealed record OperationalConfigurationDeclaration(int Format,
    ImmutableArray<ApplicationConfigurationDeclaration> Applications,
    ImmutableArray<SharedConfigurationDeclaration> SharedValues);
public sealed record ApplicationConfigurationDeclaration(string Resource, ImmutableArray<string> Required,
    ImmutableArray<PublicSettingDeclaration> PublicValues, ImmutableArray<EndpointSettingDeclaration> Endpoints,
    ImmutableArray<string> SqlConnections);
public sealed record PublicSettingDeclaration(string Variable, string Value);
public sealed record EndpointSettingDeclaration(string Variable, string Target);
public sealed record ConfigurationMemberDeclaration(string Resource, string Variable);
public sealed record SharedConfigurationDeclaration(ImmutableArray<ConfigurationMemberDeclaration> Members);

public sealed record ApplicationConfigurationObservation(string Resource, bool RequiredValuesPresent,
    bool PublicValuesMatch, bool EndpointsMatch, bool NoArtifactOverrides);
public sealed record OperationalConfigurationObservation(Guid WorkspaceId, string RootCommit,
    ImmutableArray<ApplicationConfigurationObservation> Applications, bool SharedValuesMatch,
    int SqlConnectionsChecked, bool InitialSharedDatabaseVerified);
