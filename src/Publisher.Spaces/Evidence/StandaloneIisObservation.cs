using System.Collections.Immutable;

namespace Publisher.Spaces.Evidence;

// Read-only observations. A site name is not sufficient ownership evidence.
public sealed record InstalledVersionObservation(int SchemaVersion, string Repository,
    string Version, string Commit, string Composition, string CompositionTag, bool InstallationVerified,
    string? AttemptId = null);

public sealed record StandaloneTargetObservation(string SiteName, bool SiteExists,
    bool DirectoryExists, string? IisPhysicalPath, string? IisPool, bool DedicatedPool,
    bool BindingMatches, bool NoForeignApplications, bool Linked, bool PoolNameConflict,
    bool PortAvailable, InstalledVersionObservation? InstalledVersion, string? ManifestError,
    bool SiteAutoStart = false, bool PoolAutoStart = false, bool SiteStarted = false,
    bool PoolStarted = false, bool PoolConfigurationMatches = false,
    int? ObservedPort = null, string? ObservedScheme = null);

public sealed record StandaloneIisObservation(ImmutableArray<StandaloneTargetObservation> Targets,
    bool IisAvailable, bool DotnetSdkAvailable, bool HostingRuntimeAvailable,
    bool IsElevated = false, bool AspNetCoreModuleAvailable = false);
