using System.Collections.Immutable;

namespace Publisher.Spaces.Evidence;

public sealed record SourceWorkspaceObservation(Guid Id, string Directory, VerifiedCompositionObservation Source);
public sealed record ArtifactFileObservation(string RelativePath, string Sha256, long Length);
public sealed record ArtifactObservation(string Resource, string Directory, string Environment,
    ImmutableArray<ArtifactFileObservation> Files);
