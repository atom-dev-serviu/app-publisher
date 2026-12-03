using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Publisher.Grounding;

// Observe the execution token's effective DACL access without writing a probe
// into a destination. This is a snapshot, not a guarantee against later changes.
[SupportedOSPlatform("windows")]
public static class WindowsDirectoryAccess
{
    public static bool CanMaterialize(string directory)
    {
        var descriptor = new DirectoryInfo(directory).GetAccessControl(
            AccessControlSections.Access | AccessControlSections.Owner | AccessControlSections.Group)
            .GetSecurityDescriptorBinaryForm();
        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query | TokenAccessLevels.Duplicate);
        if (!DuplicateToken(identity.AccessToken, 2, out var impersonation))
            throw new InvalidOperationException("Cannot obtain an impersonation token for directory access observation.");
        using (impersonation)
        {
            // List, add file, add subdirectory, traverse, delete child and read attributes.
            // The child deletion right is required for bounded first-installation recovery.
            const uint required = 0x01 | 0x02 | 0x04 | 0x20 | 0x40 | 0x80;
            var mapping = new GenericMapping { Read = 0x120089, Write = 0x120116, Execute = 0x1200A0, All = 0x1F01FF };
            var privileges = new byte[1024];
            uint length = (uint)privileges.Length;
            if (!AccessCheck(descriptor, impersonation, required, ref mapping, privileges, ref length, out uint granted, out bool allowed))
                throw new InvalidOperationException("Windows directory access observation failed.");
            return allowed && (granted & required) == required;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GenericMapping { public uint Read, Write, Execute, All; }

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateToken(SafeAccessTokenHandle existing, int level, out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AccessCheck(byte[] securityDescriptor, SafeAccessTokenHandle clientToken, uint desiredAccess,
        ref GenericMapping genericMapping, [Out] byte[] privilegeSet, ref uint privilegeSetLength, out uint grantedAccess,
        [MarshalAs(UnmanagedType.Bool)] out bool accessStatus);
}
