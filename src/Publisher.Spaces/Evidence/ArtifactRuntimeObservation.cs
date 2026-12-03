using System.Collections.Immutable;

namespace Publisher.Spaces.Evidence;

public sealed record SharedFrameworkObservation(string Name, string Version);
public sealed record ApplicationRuntimeObservation(string Resource, string EntryAssembly, string TargetFramework,
    bool ExactVersionOnly, ImmutableArray<SharedFrameworkObservation> Frameworks);
public sealed record ArtifactRuntimeObservation(Guid WorkspaceId, bool X64Host,
    ImmutableArray<ApplicationRuntimeObservation> Applications, ImmutableArray<SharedFrameworkObservation> Installed);
