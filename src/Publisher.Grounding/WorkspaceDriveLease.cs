using System.Text;

namespace Publisher.Grounding;

// The private workspace owns this record; the open writer is the live
// Publisher lease. A released handle does NOT establish that child processes
// have stopped. No credentials or application configuration are recorded.
internal static class WorkspaceDriveLease
{
    internal const string Name = ".publisher-drive-lease";
    internal const string Prefix = "app-publisher-source-";

    internal static bool TryIdentify(string path, out Guid id)
    {
        id = Guid.Empty;
        try
        {
            var full = Path.GetFullPath(path);
            var parent = Path.GetDirectoryName(full);
            var name = Path.GetFileName(full);
            return string.Equals(full, path, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(parent, Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase) &&
                name.StartsWith(Prefix, StringComparison.Ordinal) &&
                Guid.TryParseExact(name[Prefix.Length..], "N", out id) && id != Guid.Empty;
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException) { return false; }
    }

    internal static FileStream Create(string path, string drive)
    {
        if (!TryIdentify(path, out var id) || !ValidDrive(drive))
            throw new IOException("Invalid owned source workspace identity.");
        PrivateJournalDirectory.Ensure(path, create: false);
        var file = new FileStream(Path.Combine(path, Name), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
        try
        {
            file.Write(Encoding.UTF8.GetBytes("1\n" + id.ToString("N") + "\n" + drive + "\n"));
            file.Flush(flushToDisk: true);
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    internal static bool ValidDrive(string drive) => drive.Length == 2 &&
        drive[0] is >= 'D' and <= 'Z' && drive[1] == ':';

    private static string VerifyPath(string path, Guid id)
    {
        if (!TryIdentify(path, out var actual) || actual != id || !Directory.Exists(path))
            throw new PublisherOperatorException("Mapping is not an identifiable current-user temporary workspace.", "WKS10");
        PrivateJournalDirectory.Ensure(path, create: false);
        var marker = Path.Combine(path, Name);
        var info = new FileInfo(marker);
        if (!info.Exists || info.Length is <= 0 or > 128 ||
            (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Device | FileAttributes.Directory)) != 0)
            throw new PublisherOperatorException("Workspace has no safe recorded lease identity. Do not release it automatically.", "WKS10");
        return marker;
    }

    internal static void Verify(FileStream file, Guid id, string drive)
    {
        var bytes = new byte[129];
        int count = file.ReadAtLeast(bytes, bytes.Length, false);
        var expected = "1\n" + id.ToString("N") + "\n" + drive + "\n";
        if (count != expected.Length || !bytes.AsSpan(0, count).SequenceEqual(Encoding.UTF8.GetBytes(expected)))
            throw new PublisherOperatorException("Workspace lease record does not match the requested identity and mapping.", "WKS06");
    }

    internal static FileStream AcquireInactive(string path, Guid id, string drive)
    {
        var marker = VerifyPath(path, id);
        FileStream file;
        try { file = new FileStream(marker, FileMode.Open, FileAccess.Read, FileShare.None); }
        catch (IOException e) when (OperatingSystem.IsWindows() && (e.HResult & 0xffff) is 32 or 33)
        {
            throw new PublisherOperatorException("Workspace lease is held by a live or otherwise active process. It cannot be released.", "WKS10");
        }
        try { Verify(file, id, drive); return file; }
        catch { file.Dispose(); throw; }
    }

    internal static string Observe(string path, Guid id, string drive)
    {
        try
        {
            var marker = VerifyPath(path, id);
            using (var shared = new FileStream(marker, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                Verify(shared, id, drive);
            try
            {
                using var inactive = AcquireInactive(path, id, drive);
                return "InactivePublisherLease";
            }
            catch (PublisherOperatorException e) when (e.Code == "WKS10")
            { return "ActiveOrUnavailableLease"; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return "UnverifiedLease"; }
    }
}
