using System.Collections.Immutable;

namespace Publisher.Spaces.Evidence;

// External observations from a confined, isolated Git checkout.
public sealed record GitlinkObservation(string Path, string Repository, string ExpectedCommit, string CheckedOutCommit, bool Direct);
public sealed record ParticipantTagObservation(string Path, string Tag, string TagObject, string TagTarget);
public sealed record VerifiedCompositionObservation(string RootTagObject, string RootCommit, AppHostObservation Topology,
    ImmutableArray<GitlinkObservation> Gitlinks, ImmutableArray<ParticipantTagObservation> ParticipantTags);
