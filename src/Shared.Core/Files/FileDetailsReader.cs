using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Shared.Core;

/// <summary>
/// Reads the <see cref="FileDetails"/> of an entry: the permissions and the owner on Linux, and whether a file is blocked on Windows. An
/// expected failure gives nulls rather than an exception, so one unreadable entry does not stop a listing. Safe to call from any thread.
/// </summary>
/// <remarks>
/// On Linux one statx call gives the mode and the ids. A link is read through to its target, because its size and time are the target's
/// too; a broken link has no target, so its own bits are read. The names of users and groups are looked up once per id and kept for the life
/// of the process, and an id with no name, or whose lookup failed, is shown as its number. The standing of the owner and the group is decided by
/// their ids against the ids of the process, which are read once.
/// </remarks>
public static class FileDetailsReader
{
    private const int AtFdcwd = -100;
    private const int AtSymlinkNofollow = 0x100;
    private const uint StatxTypeModeUidGid = 0x1 | 0x2 | 0x8 | 0x10; // STATX_TYPE | STATX_MODE | STATX_UID | STATX_GID
    private const int ErrorRange = 34; // ERANGE: the buffer given to the lookup is too small
    private const int InitialNameBuffer = 1024;
    private const int MaxNameBuffer = 1 << 20;
    private const int MaxZoneIdentifierChars = 4096; // the zone is on the first lines; a longer stream is read to here only
    private const int EInval = 22; // the list given to getgroups is too small
    private const int InitialGroupBuffer = 16;
    private const int MaxGroupBuffer = 1 << 16;
    private const uint RootId = 0;

    // The name of each id, or null when the id has no name. Filled on the threads that read details.
    private static readonly ConcurrentDictionary<uint, string?> UserNames = new();
    private static readonly ConcurrentDictionary<uint, string?> GroupNames = new();

    // The ids of the process, read on first use so that other platforms never call the C library for them.
    [UnsupportedOSPlatform("windows")]
    private static readonly Lazy<CurrentIds> Current = new(ReadCurrentIds);

    /// <summary>Reads the details of an entry. Each field is null where the platform does not give it or it cannot be read.</summary>
    /// <param name="entry">The entry, as a listing gave it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is null.</exception>
    public static FileDetails Read(FolderEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (OperatingSystem.IsLinux())
        {
            return ReadLinux(entry.FullPath, entry.IsReparsePoint);
        }

        if (OperatingSystem.IsWindows())
        {
            return new FileDetails(null, null, entry.IsFolder ? null : ReadBlocked(entry.FullPath));
        }

        return new FileDetails(null, null, null);
    }

    /// <summary>
    /// The permissions as ls -l shows them: the type, then the read, write and execute bits of the owner, the group and the others, with s
    /// or S for the set-user and set-group bits and t or T for the sticky bit. A link is shown as a link whatever its mode is. Pure.
    /// </summary>
    /// <param name="mode">The mode of the file, with its type bits.</param>
    /// <param name="isLink">Whether the entry is a link, whose mode is then the target's.</param>
    public static string PermissionText(uint mode, bool isLink)
    {
        var text = new char[10];
        text[0] = isLink ? 'l' : TypeLetter(mode & 0xF000);
        WriteTriplet(text, 1, mode, read: 0x100, write: 0x80, execute: 0x40, special: 0x800, 's', 'S');
        WriteTriplet(text, 4, mode, read: 0x20, write: 0x10, execute: 0x8, special: 0x400, 's', 'S');
        WriteTriplet(text, 7, mode, read: 0x4, write: 0x2, execute: 0x1, special: 0x200, 't', 'T');
        return new string(text);
    }

    /// <summary>The name of an id, or its number when there is no name. Pure.</summary>
    internal static string NameOrNumber(uint id, string? name) => name ?? id.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Whether a Zone.Identifier stream marks its file as blocked: the ZoneId in its [ZoneTransfer] section is 3 (the internet) or 4
    /// (restricted). The text is read as an INI file: sections in brackets, and key=value lines with spaces around the = ignored. Pure.
    /// </summary>
    /// <param name="text">The text of the stream.</param>
    internal static bool ParseIsBlocked(string text)
    {
        bool inZoneTransfer = false;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith('['))
            {
                inZoneTransfer = line.Equals("[ZoneTransfer]", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            int equals = line.IndexOf('=');
            if (!inZoneTransfer || equals < 0 || !line[..equals].Trim().Equals("ZoneId", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (int.TryParse(line[(equals + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int zone))
            {
                return zone is 3 or 4;
            }
        }

        return false;
    }

    [UnsupportedOSPlatform("windows")]
    private static FileDetails ReadLinux(string path, bool isLink)
    {
        if (!TryReadStat(path, isLink, out uint mode, out uint uid, out uint gid))
        {
            return new FileDetails(null, null, null);
        }

        CurrentIds me = Current.Value;
        return new FileDetails(
            PermissionText(mode, isLink),
            $"{UserText(uid)}:{GroupText(gid)}",
            null,
            UserStandingOf(uid, me.EffectiveUser),
            GroupStandingOf(gid, me.EffectiveGroup, me.Groups));
    }

    /// <summary>The standing of an owner by its uid: root first, then the current user, then another user. Pure.</summary>
    /// <param name="uid">The uid of the owner.</param>
    /// <param name="effectiveUid">The effective uid of the process.</param>
    internal static OwnerStanding UserStandingOf(uint uid, uint effectiveUid) =>
        uid == RootId ? OwnerStanding.Root : uid == effectiveUid ? OwnerStanding.Own : OwnerStanding.Other;

    /// <summary>
    /// The standing of a group by its gid: root first, then a group the process is in (its effective group or one of its supplementary groups),
    /// then another group. With no supplementary groups, only the effective group counts. Pure.
    /// </summary>
    /// <param name="gid">The gid of the group.</param>
    /// <param name="effectiveGid">The effective gid of the process.</param>
    /// <param name="groups">The supplementary groups of the process.</param>
    internal static OwnerStanding GroupStandingOf(uint gid, uint effectiveGid, IReadOnlyCollection<uint> groups) =>
        gid == RootId ? OwnerStanding.Root : gid == effectiveGid || groups.Contains(gid) ? OwnerStanding.Own : OwnerStanding.Other;

    // The ids of the process. Read by ReadCurrentIds once per process.
    private sealed record CurrentIds(uint EffectiveUser, uint EffectiveGroup, uint[] Groups);

    [UnsupportedOSPlatform("windows")]
    private static CurrentIds ReadCurrentIds() =>
        new(LinuxNative.GetEffectiveUserId(), LinuxNative.GetEffectiveGroupId(), SupplementaryGroups());

    // The supplementary groups, in a list grown until the system's list fits. A failure gives none, so only the effective group counts.
    [UnsupportedOSPlatform("windows")]
    private static uint[] SupplementaryGroups()
    {
        int size = InitialGroupBuffer;
        while (true)
        {
            var groups = new uint[size];
            int count = LinuxNative.GetGroups(size, groups);
            if (count >= 0)
            {
                return groups[..count];
            }

            if (Marshal.GetLastPInvokeError() != EInval || size >= MaxGroupBuffer)
            {
                return [];
            }

            size *= 2;
        }
    }

    // The mode and the ids of the entry. A link is read through to its target; a link whose target cannot be read is read as a link.
    [UnsupportedOSPlatform("windows")]
    private static bool TryReadStat(string path, bool isLink, out uint mode, out uint uid, out uint gid)
    {
        mode = 0;
        uid = 0;
        gid = 0;
        try
        {
            int result = LinuxNative.Statx(AtFdcwd, path, 0, StatxTypeModeUidGid, out LinuxNative.StatxBuffer buffer);
            if (result != 0 && isLink)
            {
                result = LinuxNative.Statx(AtFdcwd, path, AtSymlinkNofollow, StatxTypeModeUidGid, out buffer);
            }

            if (result != 0 || (buffer.Mask & StatxTypeModeUidGid) != StatxTypeModeUidGid)
            {
                return false;
            }

            mode = buffer.Mode;
            uid = buffer.Uid;
            gid = buffer.Gid;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return false; // the C library has no statx
        }
    }

    private static char TypeLetter(uint type) => type switch
    {
        0x8000u => '-', // S_IFREG
        0x4000u => 'd', // S_IFDIR
        0xA000u => 'l', // S_IFLNK
        0x1000u => 'p', // S_IFIFO
        0xC000u => 's', // S_IFSOCK
        0x6000u => 'b', // S_IFBLK
        0x2000u => 'c', // S_IFCHR
        _ => '?',
    };

    // Three characters: read, write, then execute, where the special bit shows as one of two letters (the execute bit is set or not).
    private static void WriteTriplet(char[] text, int start, uint mode, uint read, uint write, uint execute, uint special, char specialExecutable, char specialNotExecutable)
    {
        text[start] = (mode & read) != 0 ? 'r' : '-';
        text[start + 1] = (mode & write) != 0 ? 'w' : '-';
        bool executable = (mode & execute) != 0;
        text[start + 2] = (mode & special) != 0
            ? (executable ? specialExecutable : specialNotExecutable)
            : (executable ? 'x' : '-');
    }

    [UnsupportedOSPlatform("windows")]
    private static string UserText(uint uid) => NameOrNumber(uid, UserNames.GetOrAdd(uid, LookupUser));

    [UnsupportedOSPlatform("windows")]
    private static string GroupText(uint gid) => NameOrNumber(gid, GroupNames.GetOrAdd(gid, LookupGroup));

    [UnsupportedOSPlatform("windows")]
    private static string? LookupUser(uint uid) => LookupName((buffer, size) =>
    {
        int status = LinuxNative.GetPasswordEntryById(uid, out LinuxNative.PasswordEntry entry, buffer, size, out nint found);
        return new LookupResult(status, found == 0 ? 0 : entry.Name);
    });

    [UnsupportedOSPlatform("windows")]
    private static string? LookupGroup(uint gid) => LookupName((buffer, size) =>
    {
        int status = LinuxNative.GetGroupEntryById(gid, out LinuxNative.GroupEntry entry, buffer, size, out nint found);
        return new LookupResult(status, found == 0 ? 0 : entry.Name);
    });

    // The lookups write their strings into a buffer that is given to them, so the buffer is grown when the system says it is too small. The
    // name is copied before the buffer is freed.
    [UnsupportedOSPlatform("windows")]
    private static string? LookupName(Func<nint, nuint, LookupResult> lookup)
    {
        nuint size = InitialNameBuffer;
        while (true)
        {
            nint buffer = Marshal.AllocHGlobal((nint)size);
            try
            {
                LookupResult result = lookup(buffer, size);
                if (result.Status == ErrorRange)
                {
                    if (size >= MaxNameBuffer)
                    {
                        return null;
                    }

                    size *= 2;
                    continue;
                }

                return result.Status == 0 && result.Name != 0 ? Marshal.PtrToStringUTF8(result.Name) : null;
            }
            catch (EntryPointNotFoundException)
            {
                return null;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    // The status is the error number of the lookup (0 when it succeeded), and the name is the C string it found, or 0 when it found none.
    private readonly record struct LookupResult(int Status, nint Name);

    // NOT VERIFIED ON WINDOWS: written without a Windows machine to run it on. The stream is opened by the file's path with ":Zone.Identifier".
    // Also used by FileUnblocker to check its work. It is not limited to Windows, so that both can be tested elsewhere, where the stream's path
    // names an ordinary file; Read calls it on Windows only.
    internal static bool? ReadBlocked(string path)
    {
        try
        {
            using var stream = new FileStream(path + ":Zone.Identifier", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var chars = new char[MaxZoneIdentifierChars];
            int read = reader.ReadBlock(chars, 0, chars.Length);
            return ParseIsBlocked(new string(chars, 0, read));
        }
        catch (FileNotFoundException)
        {
            // No stream means the file was not downloaded. A file that is gone has no details.
            return File.Exists(path) ? false : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
