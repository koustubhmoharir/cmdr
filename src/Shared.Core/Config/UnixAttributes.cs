using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Shared.Core;

/// <summary>
/// The extended attributes, POSIX ACLs and permission bits of a file or folder on Linux, for the code that replaces or moves it. A
/// path is never followed when it is a link, except by <see cref="SetMode"/>, which is not called for links.
/// </summary>
internal static class UnixAttributes
{
    internal const string AccessAcl = "system.posix_acl_access";

    /// <summary>The ACL that a folder gives to what is created in it.</summary>
    internal const string DefaultAcl = "system.posix_acl_default";

    // A write drops capabilities. The other two are the kernel's signatures over the content and the inode, so a copy would be wrong, and a
    // system that checks them would refuse to open the file.
    private static readonly string[] NotCopied = ["security.capability", "security.ima", "security.evm"];

    private const int Eperm = 1;
    private const int Enosys = 38;
    private const int Erange = 34;
    private const int Enodata = 61;
    private const int Enotsup = 95;

    // The entries of an ACL in its attribute: a 4 byte version, then 8 bytes each of tag, permissions and id.
    private const int AclHeaderLength = 4;
    private const int AclEntryLength = 8;
    private const ushort AclGroupObject = 0x04;
    private const ushort AclMask = 0x10;

    /// <summary>A test hook: the errno with which setting the named attribute fails, or 0 to set it.</summary>
    internal static readonly AsyncLocal<Func<string, int>?> SetFailure = new();

    /// <summary>A test hook: the errno with which a chmod is refused, or 0 to let it run. It is asked only when a chmod is needed.</summary>
    internal static readonly AsyncLocal<Func<int>?> ChmodFailure = new();

    /// <summary>A file named by its path, or by an open handle.</summary>
    internal readonly record struct Node(string? Path, SafeFileHandle? Handle)
    {
        public static implicit operator Node(string path) => new(path, null);

        public static implicit operator Node(SafeFileHandle handle) => new(null, handle);
    }

    /// <summary>True when the error only says that the file system has no such attribute or no ACLs.</summary>
    private static bool IsAbsent(int errno) => errno is Enotsup or Enodata or Enosys;

    /// <summary>
    /// Makes the ACL named <paramref name="name"/> of <paramref name="to"/> the one of <paramref name="from"/>. When the source has none,
    /// one that the target inherited from its folder is removed.
    /// </summary>
    /// <returns>False when the ACL could not be read, set or removed, for a reason other than the file system having no ACLs.</returns>
    [SupportedOSPlatform("linux")]
    internal static bool TryCopyAcl(Node from, Node to, string name = AccessAcl)
    {
        byte[]? acl = Read(from, name, out int errno);
        if (acl is null)
        {
            if (!IsAbsent(errno))
            {
                return false;
            }

            errno = Remove(to, name);
        }
        else
        {
            errno = Set(to, name, acl);
        }

        return errno == 0 || IsAbsent(errno);
    }

    /// <summary>
    /// Copies the <c>user.</c>, <c>security.</c> and <c>trusted.</c> attributes, as far as the system allows. A failure is ignored.
    /// </summary>
    [SupportedOSPlatform("linux")]
    internal static void CopyOthers(Node from, Node to)
    {
        foreach (string name in Names(from))
        {
            if (IsCopied(name) && Read(from, name, out _) is { } value)
            {
                Set(to, name, value);
            }
        }
    }

    /// <summary>
    /// Whether <see cref="CopyOthers"/> copies the attribute. ACLs are copied on their own, and what belongs to one file's exact
    /// content (capabilities and the kernel's signatures) is not copied.
    /// </summary>
    internal static bool IsCopied(string name) =>
        !NotCopied.Contains(name) &&
        (name.StartsWith("user.", StringComparison.Ordinal) || name.StartsWith("security.", StringComparison.Ordinal) ||
         name.StartsWith("trusted.", StringComparison.Ordinal));

    /// <summary>
    /// <paramref name="mode"/> with the group bits that hold without the ACL of <paramref name="from"/>. The group bits of a file with an
    /// ACL are the ACL's mask, so they become the group's own entry limited by the mask. Without an ACL the mode is unchanged.
    /// </summary>
    [SupportedOSPlatform("linux")]
    internal static UnixFileMode GroupBitsWithoutAcl(Node from, UnixFileMode mode)
    {
        if (Read(from, AccessAcl, out _) is not { } acl)
        {
            return mode;
        }

        int group = 7;
        int mask = 7;
        for (int at = AclHeaderLength; at + AclEntryLength <= acl.Length; at += AclEntryLength)
        {
            ushort tag = BinaryPrimitives.ReadUInt16LittleEndian(acl.AsSpan(at));
            ushort permissions = BinaryPrimitives.ReadUInt16LittleEndian(acl.AsSpan(at + 2));
            if (tag == AclGroupObject)
            {
                group = permissions;
            }
            else if (tag == AclMask)
            {
                mask = permissions;
            }
        }

        const UnixFileMode groupBits = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute;
        return (mode & ~groupBits) | ((UnixFileMode)((group & mask & 7) << 3));
    }

    /// <summary>
    /// Sets the permission bits, only when they differ. So a file system that refuses chmod is not asked without need, and the kernel
    /// does not drop a setgid bit needlessly.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    internal static void SetMode(Node node, UnixFileMode mode)
    {
        UnixFileMode current = node.Handle is { } open ? File.GetUnixFileMode(open) : File.GetUnixFileMode(node.Path!);
        if (current == mode)
        {
            return;
        }

        if (ChmodFailure.Value?.Invoke() is int errno && errno != 0)
        {
            throw errno == Eperm ? new UnauthorizedAccessException("chmod is refused.") : new IOException("chmod is refused.", errno);
        }

        if (node.Handle is { } handle)
        {
            File.SetUnixFileMode(handle, mode);
        }
        else
        {
            File.SetUnixFileMode(node.Path!, mode);
        }
    }

    /// <summary>
    /// <see cref="SetMode"/> on an item that this process has just made: a file system that refuses chmod leaves the item as it was made.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    internal static void TrySetMode(Node node, UnixFileMode mode)
    {
        try
        {
            SetMode(node, mode);
        }
        catch (Exception ex) when (IsRefusedChmod(ex))
        {
            // Left as it was made.
        }
    }

    /// <summary>EPERM or ENOTSUP from a chmod.</summary>
    internal static bool IsRefusedChmod(Exception ex) => ex is UnauthorizedAccessException || ex is IOException { HResult: Enotsup };

    /// <summary>The attribute's value, or null with the errno.</summary>
    [SupportedOSPlatform("linux")]
    internal static byte[]? Read(Node node, string name, out int errno)
    {
        while (true)
        {
            nint size = WithNode(node, fd => LinuxNative.FGetXattr(fd, name, null, 0), path => LinuxNative.LGetXattr(path, name, null, 0), out errno);
            if (size < 0)
            {
                return null;
            }

            byte[] value = new byte[size];
            nint read = WithNode(node, fd => LinuxNative.FGetXattr(fd, name, value, size), path => LinuxNative.LGetXattr(path, name, value, size), out errno);
            if (read >= 0)
            {
                return value.AsSpan(0, (int)read).ToArray();
            }

            if (errno != Erange)
            {
                return null;
            }
        }
    }

    /// <summary>Sets the attribute. Returns 0, or the errno.</summary>
    [SupportedOSPlatform("linux")]
    internal static int Set(Node node, string name, byte[] value)
    {
        if (SetFailure.Value?.Invoke(name) is int failure && failure != 0)
        {
            return failure;
        }

        WithNode(node, fd => LinuxNative.FSetXattr(fd, name, value, value.Length, 0), path => LinuxNative.LSetXattr(path, name, value, value.Length, 0), out int errno);
        return errno;
    }

    [SupportedOSPlatform("linux")]
    private static int Remove(Node node, string name)
    {
        WithNode(node, fd => LinuxNative.FRemoveXattr(fd, name), path => LinuxNative.LRemoveXattr(path, name), out int errno);
        return errno;
    }

    /// <summary>The names of the attributes. None when they cannot be listed.</summary>
    [SupportedOSPlatform("linux")]
    private static string[] Names(Node node)
    {
        while (true)
        {
            nint size = WithNode(node, fd => LinuxNative.FListXattr(fd, null, 0), path => LinuxNative.LListXattr(path, null, 0), out int errno);
            if (size <= 0)
            {
                return [];
            }

            byte[] list = new byte[size];
            nint read = WithNode(node, fd => LinuxNative.FListXattr(fd, list, size), path => LinuxNative.LListXattr(path, list, size), out errno);
            if (read >= 0)
            {
                return System.Text.Encoding.UTF8.GetString(list, 0, (int)read).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            }

            if (errno != Erange)
            {
                return [];
            }
        }
    }

    // Calls the descriptor form for a handle and the path form otherwise, and gives the errno of a failure, else 0.
    private static nint WithNode(Node node, Func<int, nint> byDescriptor, Func<string, nint> byPath, out int errno)
    {
        nint result;
        if (node.Handle is { } handle)
        {
            bool added = false;
            try
            {
                handle.DangerousAddRef(ref added);
                result = byDescriptor(handle.DangerousGetHandle().ToInt32());
                errno = result < 0 ? Marshal.GetLastPInvokeError() : 0;
            }
            finally
            {
                if (added)
                {
                    handle.DangerousRelease();
                }
            }
        }
        else
        {
            result = byPath(node.Path!);
            errno = result < 0 ? Marshal.GetLastPInvokeError() : 0;
        }

        return result;
    }
}
