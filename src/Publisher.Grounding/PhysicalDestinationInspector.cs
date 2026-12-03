using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

// Explicit manual mode never queries IIS or derives authorization from it.
public sealed class PhysicalDestinationInspector
{
    public IO<IisEnvironmentObservation> Observe(DeploymentBindingSet bindings) => IO.lift(() =>
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new PlatformNotSupportedException("File publication requires 64-bit Windows.");
        var sdk = IisEnvironmentInspector.Lines(IisEnvironmentInspector.Run("dotnet", ["--list-sdks"])).Length != 0;
        var targets = ImmutableArray.CreateBuilder<PhysicalDestinationObservation>();
        foreach (var binding in bindings.Bindings)
        {
            var directory = new DirectoryInfo(binding.Destination.Value);
            bool exists = directory.Exists, linked = false;
            if (exists)
                for (DirectoryInfo? parent = directory; parent is not null; parent = parent.Parent)
                    if ((parent.Attributes & FileAttributes.ReparsePoint) != 0) { linked = true; break; }
            bool empty = exists && !linked && !directory.EnumerateFileSystemInfos().Any();
            long free = exists && !linked ? new DriveInfo(directory.Root.FullName).AvailableFreeSpace : 0;
            targets.Add(new(binding.Resource.Value, binding.Destination.Value, exists, empty, linked, free));
        }
        return new IisEnvironmentObservation(sdk, [], [], targets.ToImmutable());
    });
}
