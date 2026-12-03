using System.Collections.Immutable;

namespace Publisher.Spaces.Evidence;

// Read-only observations. An empty directory does not establish an empty SQL database.
public sealed record IisVirtualDirectoryObservation(string Name, string PhysicalPath);
public sealed record IisTargetObservation(string Resource, string AppName, string RootVdirName, string PhysicalPath,
    string ApplicationPool, bool DirectoryExists, bool DirectoryEmpty, bool Linked, long FreeBytes,
    ImmutableArray<string> PoolMembers);
// Physical evidence from the authorized profile, without invented IIS facts.
public sealed record PhysicalDestinationObservation(string Resource, string PhysicalPath,
    bool DirectoryExists, bool DirectoryEmpty, bool Linked, long FreeBytes);
public sealed record IisEnvironmentObservation(bool DotnetSdkAvailable, ImmutableArray<IisTargetObservation> Targets,
    ImmutableArray<IisVirtualDirectoryObservation> VirtualDirectories,
    ImmutableArray<PhysicalDestinationObservation> ManualDestinations = default);
