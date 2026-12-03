using System.Collections.Immutable;

namespace Publisher.Spaces.Evidence;

// Untrusted syntax/metadata observations. Pure semantic acceptance follows in Spaces.
public sealed record AppHostObservation(ImmutableArray<ApplicationDeclaration> Applications);
public sealed record ApplicationDeclaration(string Resource, string Project, string Health,
    ImmutableArray<string> ApplicationWaits, ImmutableArray<string> InfrastructureWaits);
