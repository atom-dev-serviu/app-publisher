using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Publisher.Grounding;

// A journal is private to the local execution identity. Do not change ACLs of
// pre-existing directories or follow reparse points to create it.
internal static class PrivateJournalDirectory
{
    public static void Ensure(string path, bool create)
    {
        var root = new DirectoryInfo(path);
        var parent = root.Parent ?? throw new IOException("Journal directory cannot be a volume root.");
        for (DirectoryInfo? dir = root; dir is not null; dir = dir.Parent)
            if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked publication journal paths are unsupported.");
        if (!root.Exists)
        {
            if (!create) return;
            if (!parent.Exists) throw new IOException("The journal parent directory must already exist.");
            if (OperatingSystem.IsWindows()) CreateWindows(root.FullName);
            else Directory.CreateDirectory(root.FullName, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            root.Refresh();
        }
        if ((root.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked journal root is unsupported.");
        if (OperatingSystem.IsWindows()) VerifyWindows(root);
        else
        {
            const UnixFileMode outside = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            if ((File.GetUnixFileMode(root.FullName) & outside) != 0)
                throw new IOException("Publication journal directory must not grant access to other users.");
        }
    }

    [SupportedOSPlatform("windows")]
    private static void CreateWindows(string path)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("Cannot identify the journal owner.");
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var sid in new[] { user, system }.Distinct())
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        security.CreateDirectory(path);
    }

    [SupportedOSPlatform("windows")]
    private static void VerifyWindows(DirectoryInfo root)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("Cannot identify the journal owner.");
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var security = root.GetAccessControl(AccessControlSections.Access);
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToArray();
        if (!security.AreAccessRulesProtected || rules.Any(r => r.IsInherited || r.AccessControlType != AccessControlType.Allow ||
                (!r.IdentityReference.Equals(user) && !r.IdentityReference.Equals(system))) ||
            !rules.Any(r => r.IdentityReference.Equals(user) && (r.FileSystemRights & FileSystemRights.FullControl) == FileSystemRights.FullControl &&
                (r.InheritanceFlags & (InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit)) ==
                    (InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit)))
            throw new IOException("Publication journal ACL is not restricted to the execution identity and SYSTEM.");
    }
}
