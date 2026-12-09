using System.Diagnostics;

namespace Publisher.Grounding;

// One private physical workspace, exposed through a short DOS drive for the
// entire lifetime of source acquisition and artifact preparation on Windows.
internal sealed class SourceWorkspaceDrive
{
    private static readonly object Gate = new();
    private readonly DirectoryInfo physical;
    private readonly string? drive;
    private bool released;
    public DirectoryInfo Directory { get; }
    internal string PhysicalPath => physical.FullName;

    private SourceWorkspaceDrive(DirectoryInfo physical, string? drive)
    {
        this.physical = physical;
        this.drive = drive;
        Directory = drive is null ? physical : new DirectoryInfo(drive + @"\");
        if (drive is not null) AppDomain.CurrentDomain.ProcessExit += OnExit;
    }

    internal static SourceWorkspaceDrive Create()
    {
        var physical = OwnedWorkspace.Create("app-publisher-source-");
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
                    if (Run(drive, physical.FullName).ExitCode != 0) continue;
                    var lease = new SourceWorkspaceDrive(physical, drive);
                    try { lease.RequireMapping(); return lease; }
                    catch { lease.Release(); throw; }
                }
                throw new PublisherOperatorException("No free virtual drive is available for source preparation. Check occupied drive letters and SUBST availability.", "WKS03", OperatorFailureDisposition.FailedWithoutProvisioning);
            }
        }
        catch { OwnedWorkspace.Delete(physical); throw; }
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
            released = true;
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
