using System.Security.AccessControl;
using System.Security.Principal;

namespace Publisher.Grounding;

// Only used on directories created exclusively by this process. Do not follow
// symlinks or junctions, and clear Git's read-only objects on Windows.
internal static class OwnedWorkspace
{
    public static DirectoryInfo Create(string prefix)
    {
        if (!OperatingSystem.IsWindows()) return Directory.CreateTempSubdirectory(prefix);

        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new InvalidOperationException("Cannot identify the workspace owner.");
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        var inheritance = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        foreach (var sid in new[] { user, system }.Distinct())
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                inheritance, PropagationFlags.None, AccessControlType.Allow));
        var path = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        if (Directory.Exists(path) || File.Exists(path)) throw new IOException("Temporary workspace collision.");
        var directory = security.CreateDirectory(path);
        var observed = directory.GetAccessControl(AccessControlSections.Access);
        var rules = observed.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier));
        if ((directory.Attributes & FileAttributes.ReparsePoint) != 0 || !observed.AreAccessRulesProtected ||
            rules.Cast<FileSystemAccessRule>().Any(rule => rule.IsInherited ||
                rule.AccessControlType != AccessControlType.Allow ||
                (!rule.IdentityReference.Equals(user) && !rule.IdentityReference.Equals(system))))
            throw new IOException("Temporary workspace ACL is not restricted to its execution identity and SYSTEM.");
        return directory;
    }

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
