using System.Collections.Immutable;
using System.Text.Json;

namespace Publisher.Spaces.Evidence;

// Only a null-valued JSON structure, never effective environment settings.
public sealed record OperationalConfigurationDeclaration(int Format,
    ImmutableArray<ApplicationConfigurationDeclaration> Applications);
public sealed record ApplicationConfigurationDeclaration(string Resource, JsonElement Settings);
public sealed record VerifiedConfigurationDeclaration(VerifiedCompositionObservation Source,
    OperationalConfigurationDeclaration Declaration);
