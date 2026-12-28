using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.Versioning;

namespace Shared.Core.Tests;

/// <summary>ACLs, attributes, groups and modes as the Linux tests set them up and read them back.</summary>
[SupportedOSPlatform("linux")]
internal static class LinuxMetadata
{
    private const uint NoId = uint.MaxValue;

    internal const UnixFileMode Rw = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    internal const UnixFileMode Rwx = Rw | UnixFileMode.UserExecute;

    /// <summary>
    /// An ACL: the owner, a named user 1234 with read and write, the owning group, the mask and others, each as rwx bits.
    /// </summary>
    internal static byte[] Acl(int owner, int group, int mask, int other)
    {
        (ushort Tag, int Bits, uint Id)[] entries =
            [(0x01, owner, NoId), (0x02, 6, 1234), (0x04, group, NoId), (0x10, mask, NoId), (0x20, other, NoId)];
        byte[] acl = new byte[4 + (8 * entries.Length)];
        BinaryPrimitives.WriteUInt32LittleEndian(acl, 2);
        for (int i = 0; i < entries.Length; i++)
        {
            Span<byte> entry = acl.AsSpan(4 + (8 * i));
            BinaryPrimitives.WriteUInt16LittleEndian(entry, entries[i].Tag);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], (ushort)entries[i].Bits);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[4..], entries[i].Id);
        }

        return acl;
    }

    internal static void Set(string path, string name, byte[] value) => Assert.Equal(0, UnixAttributes.Set(path, name, value));

    internal static byte[]? Get(string path, string name) => UnixAttributes.Read(path, name, out _);

    internal static int Mode(string path) => (int)File.GetUnixFileMode(path);

    internal static int Octal(string digits) => Convert.ToInt32(digits, 8);

    internal static uint Gid(string path) => UnixOwnership.TryReadOwnership(path, followLink: false)!.Value.Gid;

    /// <summary>A group of the user other than the primary one, or null when there is none.</summary>
    internal static uint? OtherGroup()
    {
        uint[] groups = new uint[256];
        int count = LinuxNative.GetGroups(groups.Length, groups);
        uint primary = LinuxNative.GetEffectiveGroupId();
        return groups.Take(Math.Max(count, 0)).Where(g => g != primary).Cast<uint?>().FirstOrDefault();
    }

    /// <summary>Gives a file, folder or link to a group of the user. A link is changed itself.</summary>
    internal static void SetGroup(string path, uint gid) => Assert.Equal(0, LinuxNative.LChown(path, uint.MaxValue, gid));

    /// <summary>The blocks that the file takes on the disk, in bytes, as du reports them.</summary>
    internal static long AllocatedBytes(string path)
    {
        var info = new ProcessStartInfo("stat") { RedirectStandardOutput = true };
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add("%b");
        info.ArgumentList.Add(path);
        using Process process = Process.Start(info)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return long.Parse(output.Trim()) * 512;
    }
}
