using System.Collections.Immutable;

namespace Publisher.Spaces.Evidence;

// Raw installed-file observation comes from a separate read-only mechanism,
// never from historical journal files alone. The owner configuration's
// effective values must not be copied into Publisher's journal.
public sealed record ObservedInstalledApplication(string Resource,
    ImmutableArray<ArtifactFileObservation> ManagedFiles,
    bool OperationalConfigurationPresent, bool Healthy, bool UnexpectedEntriesPresent = false);

// Upgrade permission cannot be inferred from a higher tag or newer SHA.
// A separate compatibility authority must explicitly supply these facts.
public sealed record ReviewedUpgradeEvidence(string Resource, string FromCommit,
    string ToCommit, bool MigrationAdmissible, bool PriorCompositionRequirementsPreserved);
