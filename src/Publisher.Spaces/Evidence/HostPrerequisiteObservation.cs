using System.Collections.Immutable;

namespace Publisher.Spaces.Evidence;

// Snapshot of the supported x64 .NET 10 / IIS host, not proof of future startup.
public sealed record HostTargetPrerequisiteObservation(string Resource, bool Is64BitPool,
    bool IntegratedPipeline, bool NoManagedClr, bool PublisherDirectoryAccess);
public sealed record HostPrerequisiteObservation(bool IsElevated, bool NetCoreRuntime10, bool AspNetCoreRuntime10,
    bool AspNetCoreModuleRegistered, ImmutableArray<HostTargetPrerequisiteObservation> Targets, bool IisStatusAbsolved = false);
