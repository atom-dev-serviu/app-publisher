namespace Publisher.Grounding;

// Only used on directories created exclusively by this process. Do not follow
// symlinks or junctions, and clear Git's read-only objects on Windows.
internal static class OwnedWorkspace
{
    public static void Delete(DirectoryInfo root)
    {
        if ((root.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Owned workspace became a link; refusing recursive cleanup.");
        DeleteDirectory(root);
    }

    private static void DeleteDirectory(DirectoryInfo directory)
    {
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                entry.Delete();
                continue;
            }
            if (entry is DirectoryInfo child) DeleteDirectory(child);
            else
            {
                entry.Attributes &= ~FileAttributes.ReadOnly;
                entry.Delete();
            }
        }
        directory.Attributes &= ~FileAttributes.ReadOnly;
        directory.Delete();
    }
}
