using System.Diagnostics;

namespace Publisher.Grounding;

// One private physical workspace, exposed through a short DOS drive for the
// entire lifetime of source acquisition and artifact preparation on Windows.
internal sealed class SourceWorkspaceDrive
{
    private static readonly object Gate = new();
    private readonly DirectoryInfo physical;
    private readonly string? drive;
    private readonly FileStream? marker;
    private bool released;
    public DirectoryInfo Directory { get; }
    internal string PhysicalPath => physical.FullName;

    private SourceWorkspaceDrive(DirectoryInfo physical, string? drive, FileStream? marker = null)
    {
        this.physical = physical;
        this.drive = drive;
        this.marker = marker;
        Directory = drive is null ? physical : new DirectoryInfo(drive + @"\");
        if (drive is not null) AppDomain.CurrentDomain.ProcessExit += OnExit;
    }

    internal static SourceWorkspaceDrive Create()
    {
        var physical = OwnedWorkspace.Create(WorkspaceDriveLease.Prefix);
        if (!OperatingSystem.IsWindows()) return new(physical, null);
        try
        {
            lock (Gate)
            {
                var occupied = DriveInfo.GetDrives().Select(d => d.Name[..2])
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                for (char letter = 'Z'; letter >= 'D'; letter--)
                {
                    var drive = letter + ":";
                    if (occupied.Contains(drive) || Mapping(drive) is not null) continue;
                    var marker = WorkspaceDriveLease.Create(physical.FullName, drive);
                    try
                    {
                        if (Run(drive, physical.FullName).ExitCode != 0)
                        {
                            if (string.Equals(Mapping(drive), physical.FullName, StringComparison.OrdinalIgnoreCase))
                                throw new IOException("SUBST reported failure but a matching mapping exists.");
                            marker.Dispose();
                            File.Delete(Path.Combine(physical.FullName, WorkspaceDriveLease.Name));
                            continue;
                        }
                        var lease = new SourceWorkspaceDrive(physical, drive, marker);
                        try { lease.RequireMapping(); return lease; }
                        catch
                        {
                            try { lease.Release(); } catch { /* preserve uncertain mapping and marker */ }
                            throw;
                        }
                    }
                    catch
                    {
                        marker.Dispose();
                        // Preserve even incomplete evidence when a SUBST effect
                        // may have occurred. Never delete the mapping target here.
                        throw new PublisherOperatorException("Virtual drive acquisition could not be verified. Retained physical workspace: " +
                            physical.FullName + ". Inspect workspace list before intervention.", "WKS04",
                            OperatorFailureDisposition.FailedWithoutProvisioning);
                    }
                }
                throw new PublisherOperatorException("No free virtual drive is available for source preparation. Check occupied drive letters and SUBST availability.", "WKS03", OperatorFailureDisposition.FailedWithoutProvisioning);
            }
        }
        catch
        {
            if (!File.Exists(Path.Combine(physical.FullName, WorkspaceDriveLease.Name)))
                try { OwnedWorkspace.Delete(physical); } catch { /* original acquisition failure remains authoritative */ }
            throw;
        }
    }

    internal void RequireMapping()
    {
        if (released || (drive is not null &&
            !string.Equals(Mapping(drive), physical.FullName, StringComparison.OrdinalIgnoreCase)))
            throw new PublisherOperatorException("Owned source workspace virtual drive is no longer mapped to its original directory; no operation on that mapping is authorized.", "WKS05", OperatorFailureDisposition.FailedWithoutProvisioning);
    }

    internal void Delete()
    {
        RequireMapping();
        // Delete contents through the short path; never delete a drive root.
        if (drive is null) { OwnedWorkspace.Delete(physical); released = true; return; }
        foreach (var entry in Directory.EnumerateFileSystemInfos())
        {
            if (entry.Name.Equals(WorkspaceDriveLease.Name, StringComparison.OrdinalIgnoreCase)) continue;
            if (entry is DirectoryInfo child && (entry.Attributes & FileAttributes.ReparsePoint) == 0)
                OwnedWorkspace.Delete(child);
            else
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) == 0)
                    entry.Attributes &= ~FileAttributes.ReadOnly;
                entry.Delete();
            }
        }
        Release();
        OwnedWorkspace.Delete(physical);
    }

    // Failed builds retain physical source for diagnostics, but not drive letters.
    private void OnExit(object? sender, EventArgs args)
    {
        try { Release(); } catch { /* never remove an unverified mapping */ }
    }

    internal void ReleaseMapping() => Release();

    private void Release()
    {
        lock (Gate)
        {
            if (released) return;
            if (drive is not null)
            {
                if (!string.Equals(Mapping(drive), physical.FullName, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Refusing to release an unrecognized virtual drive mapping.");
                if (Run(drive, "/d").ExitCode != 0 || Mapping(drive) is not null)
                    throw new IOException("Unable to release the owned virtual drive.");
                AppDomain.CurrentDomain.ProcessExit -= OnExit;
            }
            marker?.Dispose();
            released = true;
        }
    }

    internal static IReadOnlyList<WorkspaceMappingObservation> ObserveMappings()
    {
        if (!OperatingSystem.IsWindows())
            throw new PublisherOperatorException("SUBST workspace inspection requires Windows.", "WKS10");
        lock (Gate)
        {
            var result = Run();
            if (result.ExitCode != 0)
                throw new PublisherOperatorException("Unable to inspect current-session SUBST mappings.", "WKS04");
            var observations = new List<WorkspaceMappingObservation>();
            foreach (var line in result.Output.Split('\n').Select(x => x.TrimEnd('\r')))
            {
                if (line.Length < 9 || line[2..7] != @"\: =>" || line[7] != ' ') continue;
                var drive = line[..2].ToUpperInvariant();
                if (!WorkspaceDriveLease.ValidDrive(drive)) continue;
                var path = line[8..];
                if (!WorkspaceDriveLease.TryIdentify(path, out var id))
                    observations.Add(new(drive, null, null, "UnattributedMapping"));
                else
                    observations.Add(new(drive, id, path, WorkspaceDriveLease.Observe(path, id, drive)));
            }
            return observations;
        }
    }

    internal static string ReleaseInactiveMapping(string drive, Guid id)
    {
        if (!OperatingSystem.IsWindows() || !WorkspaceDriveLease.ValidDrive(drive) || id == Guid.Empty)
            throw new PublisherOperatorException("Release requires an exact Windows SUBST drive and nonempty lease identity.", "WKS10");
        lock (Gate)
        {
            var path = Mapping(drive);
            if (path is null || !WorkspaceDriveLease.TryIdentify(path, out var observed) || observed != id)
                throw new PublisherOperatorException("Current mapping does not match the requested Publisher workspace; no release requested.", "WKS06");
            using var ownership = WorkspaceDriveLease.AcquireInactive(path, id, drive);
            if (!string.Equals(Mapping(drive), path, StringComparison.OrdinalIgnoreCase))
                throw new PublisherOperatorException("Mapping changed during verification; no release requested.", "WKS06");
            // Caller has explicitly confirmed no child or external process is
            // using this drive. SUBST offers no atomic compare-and-delete.
            if (Run(drive, "/d").ExitCode != 0 || Mapping(drive) is not null)
                throw new PublisherOperatorException("Virtual mapping release could not be verified. Physical workspace was not deleted.",
                    "WKS08", OperatorFailureDisposition.EffectsUncertain);
            return path;
        }
    }

    private static string? Mapping(string drive)
    {
        var result = Run();
        if (result.ExitCode != 0) throw new IOException("Unable to inspect virtual drive mappings.");
        var prefix = drive + @"\: => ";
        return result.Output.Split('\n').Select(x => x.TrimEnd('\r'))
            .FirstOrDefault(x => x.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))?[prefix.Length..];
    }

    private static (int ExitCode, string Output) Run(params string[] args)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "subst.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("Unable to start virtual drive utility.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(15_000))
        {
            process.Kill(entireProcessTree: true);
            throw new IOException("Virtual drive utility timed out.");
        }
        _ = stderr.GetAwaiter().GetResult();
        return (process.ExitCode, stdout.GetAwaiter().GetResult());
    }
}
