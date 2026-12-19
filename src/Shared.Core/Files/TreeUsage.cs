using System.Runtime.InteropServices;

namespace Shared.Core;

/// <summary>What an entry is, read without following a link. <see cref="Unreadable"/> is an entry whose stat failed for a reason other than its absence.</summary>
public enum TreeKind
{
    Missing,
    Unreadable,
    Link,
    Folder,
    File,

    /// <summary>A FIFO, socket or device.</summary>
    Special,
}

/// <summary>
/// What a walk of one entry found: the space that deleting it would give back, how many entries it has, its newest times and its identity.
/// </summary>
/// <param name="Kind">The kind of the entry at the root of the walk.</param>
/// <param name="AllocatedBytes">
/// The allocated bytes of every entry that deleting the root gives back. A file with more hard links than the tree holds gives back nothing,
/// since the rest of its links keep the data.
/// </param>
/// <param name="EntryCount">The entries that were counted, the root included.</param>
/// <param name="NewestWriteUtc">The newest modification time over all counted entries, or null when there is none.</param>
/// <param name="NewestFileWriteUtc">The newest modification time over the files only, or null when there is none.</param>
/// <param name="NewestChangeUtc">The newest change time over all counted entries, or null when there is none. A copy keeps the modification time, not this.</param>
/// <param name="Identity">
/// A string that is the same for the same entry and differs for another one, in the form of <see cref="FileIdentity"/>: the device, the
/// inode and, when the file system reports it, the birth time. Null when the root is missing or unreadable.
/// </param>
/// <param name="Device">The device of the root, or null when the root is missing or unreadable.</param>
/// <param name="Unreadable">True when a part of the tree could not be read, or the root could not be read.</param>
/// <param name="OtherDeviceInside">True when an entry lies on another device, which the walk does not enter and does not count.</param>
/// <param name="Stopped">True when the callback asked the walk to stop, so the numbers are partial.</param>
public sealed record TreeUsageReport(
    TreeKind Kind,
    long AllocatedBytes,
    long EntryCount,
    DateTime? NewestWriteUtc,
    DateTime? NewestFileWriteUtc,
    DateTime? NewestChangeUtc,
    string? Identity,
    string? Device,
    bool Unreadable,
    bool OtherDeviceInside,
    bool Stopped);

/// <summary>
/// Walks an entry without following links and without leaving its device, and reports what deleting it would give back. Linux only for now:
/// the other systems throw <see cref="PlatformNotSupportedException"/>.
/// </summary>
/// <remarks>
/// A walk is a snapshot: an entry that vanishes while the walk runs is not an error, and is simply not counted. A part that cannot be read
/// is skipped and makes <see cref="TreeUsageReport.Unreadable"/> true, so that a caller can refuse the whole tree.
/// </remarks>
public static class TreeUsage
{
    private const int AtFdcwd = -100;
    private const int AtSymlinkNofollow = 0x100;
    private const uint StatxAll = 0xFFF; // every basic field, and the birth time
    private const uint StatxBtime = 0x800;
    private const uint SIfmt = 0xF000;
    private const uint SIflnk = 0xA000;
    private const uint SIfdir = 0x4000;
    private const uint SIfreg = 0x8000;
    private const int Enoent = 2;
    private const int Enotdir = 20;
    private const long NoTime = long.MinValue;

    /// <summary>
    /// Walks the entry at <paramref name="path"/> (a full path) and reports it. <paramref name="onEntry"/> is called for every counted entry,
    /// the root first, with its full path; it returns false to stop the walk, which is then reported as <see cref="TreeUsageReport.Stopped"/>.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellation"/> was cancelled.</exception>
    /// <exception cref="PlatformNotSupportedException">The walk is not available on this system yet.</exception>
    public static TreeUsageReport Measure(string path, Func<string, bool>? onEntry, CancellationToken cancellation)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("A tree can be measured on Linux only, for now.");
        }

        var walk = new Walk(onEntry, cancellation);
        return walk.Run(path);
    }

    /// <summary>
    /// The device of the entry at <paramref name="path"/>, read without following a link, or null when nothing is there.
    /// </summary>
    /// <exception cref="IOException">The entry cannot be read.</exception>
    /// <exception cref="PlatformNotSupportedException">Not on Linux yet.</exception>
    public static string? DeviceOf(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("A device can be read on Linux only, for now.");
        }

        Lookup found = Lookup.Of(path);
        return found.Kind switch
        {
            TreeKind.Missing => null,
            TreeKind.Unreadable => throw new IOException($"Cannot read '{path}'."),
            _ => found.Device,
        };
    }

    /// <summary>
    /// The owner of the entry at <paramref name="path"/>, as the user id in decimal, read without following a link. Null when nothing is there.
    /// </summary>
    /// <exception cref="IOException">The entry cannot be read.</exception>
    /// <exception cref="PlatformNotSupportedException">Not on Linux yet.</exception>
    public static string? OwnerOf(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("An owner can be read on Linux only, for now.");
        }

        Lookup found = Lookup.Of(path);
        return found.Kind switch
        {
            TreeKind.Missing => null,
            TreeKind.Unreadable => throw new IOException($"Cannot read '{path}'."),
            _ => found.Owner,
        };
    }

    /// <summary>The effective user id of this process, in decimal, as <see cref="OwnerOf"/> gives it.</summary>
    /// <exception cref="PlatformNotSupportedException">Not on Linux yet.</exception>
    public static string CurrentOwner
    {
        get
        {
            if (!OperatingSystem.IsLinux())
            {
                throw new PlatformNotSupportedException("The current user can be read on Linux only, for now.");
            }

            return LinuxNative.GetEffectiveUserId().ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>One <c>statx</c> of an entry, without following a link.</summary>
    private readonly record struct Lookup(
        TreeKind Kind, string Device, string? Identity, ulong Nlink, ulong Inode, ulong Blocks, long MtimeSec, long CtimeSec, string Owner)
    {
        /// <summary>The stat of the entry at <paramref name="path"/>. A missing entry has <see cref="TreeKind.Missing"/>; any other failure has <see cref="TreeKind.Unreadable"/>.</summary>
        public static Lookup Of(string path)
        {
            LinuxNative.StatxBuffer buffer;
            int result;
            try
            {
                result = LinuxNative.Statx(AtFdcwd, path, AtSymlinkNofollow, StatxAll, out buffer);
            }
            catch (EntryPointNotFoundException)
            {
                return Unreadable;
            }

            if (result != 0)
            {
                int errno = Marshal.GetLastPInvokeError();
                return errno is Enoent or Enotdir ? Missing : Unreadable;
            }

            TreeKind kind = (buffer.Mode & SIfmt) switch
            {
                SIflnk => TreeKind.Link,
                SIfdir => TreeKind.Folder,
                SIfreg => TreeKind.File,
                _ => TreeKind.Special,
            };

            string device = $"{buffer.DevMajor}:{buffer.DevMinor}";
            string identity = $"{device}:{buffer.Ino}";
            if ((buffer.Mask & StatxBtime) == StatxBtime)
            {
                identity += $":{buffer.BtimeSec}.{buffer.BtimeNsec}";
            }

            return new Lookup(kind, device, identity, buffer.Nlink, buffer.Ino, buffer.Blocks, buffer.MtimeSec, buffer.CtimeSec, buffer.Uid.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        private static Lookup Missing => new(TreeKind.Missing, string.Empty, null, 0, 0, 0, NoTime, NoTime, string.Empty);

        private static Lookup Unreadable => new(TreeKind.Unreadable, string.Empty, null, 0, 0, 0, NoTime, NoTime, string.Empty);
    }

    /// <summary>The state of one walk: the counts, the times, the links seen and the folders still to read.</summary>
    private sealed class Walk(Func<string, bool>? onEntry, CancellationToken cancellation)
    {
        private readonly Dictionary<(string Device, ulong Inode), LinkCount> _links = [];
        private readonly Stack<string> _folders = new();
        private long _allocated;
        private long _entries;
        private long _newestWrite = NoTime;
        private long _newestFileWrite = NoTime;
        private long _newestChange = NoTime;
        private string _rootDevice = string.Empty;
        private bool _unreadable;
        private bool _otherDevice;

        public TreeUsageReport Run(string path)
        {
            Lookup root = Lookup.Of(path);
            if (root.Kind is TreeKind.Missing)
            {
                return Report(TreeKind.Missing, null, null, stopped: false);
            }

            if (root.Kind is TreeKind.Unreadable)
            {
                return Report(TreeKind.Unreadable, null, null, stopped: false);
            }

            _rootDevice = root.Device;
            if (!Count(path, root))
            {
                return Report(root.Kind, root.Identity, root.Device, stopped: true);
            }

            if (root.Kind == TreeKind.Folder)
            {
                _folders.Push(path);
            }

            bool stopped = false;
            while (!stopped && _folders.Count > 0)
            {
                cancellation.ThrowIfCancellationRequested();
                stopped = !ReadFolder(_folders.Pop());
            }

            AddHardLinks();
            return Report(root.Kind, root.Identity, root.Device, stopped);
        }

        /// <summary>Lists one folder and counts its children. Returns false when the callback stopped the walk.</summary>
        private bool ReadFolder(string folder)
        {
            var children = new List<string>();
            try
            {
                foreach (string child in Directory.EnumerateFileSystemEntries(folder))
                {
                    children.Add(child);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A folder that vanished is not an error; one that cannot be listed is unreadable, and what was listed still counts.
                if (Directory.Exists(folder))
                {
                    _unreadable = true;
                }
            }

            foreach (string child in children)
            {
                cancellation.ThrowIfCancellationRequested();
                Lookup entry = Lookup.Of(child);
                switch (entry.Kind)
                {
                    case TreeKind.Missing:
                        // A name that is not valid UTF-8 cannot be given back to the system, so its entry looks missing.
                        _unreadable |= child.Contains('\uFFFD');
                        continue; // otherwise it vanished during the walk
                    case TreeKind.Unreadable:
                        _unreadable = true;
                        continue;
                }

                if (entry.Device != _rootDevice)
                {
                    _otherDevice = true;
                    continue;
                }

                if (!Count(child, entry))
                {
                    return false;
                }

                if (entry.Kind == TreeKind.Folder)
                {
                    _folders.Push(child);
                }
            }

            return true;
        }

        /// <summary>Adds one entry to the counts. Returns false when the callback asked to stop.</summary>
        private bool Count(string path, Lookup entry)
        {
            _entries++;
            if (entry.Kind != TreeKind.Folder && entry.Nlink > 1)
            {
                // Counted once the walk knows whether every link is in the tree (see AddHardLinks).
                (string, ulong) key = (entry.Device, entry.Inode);
                _links.TryGetValue(key, out LinkCount seen);
                _links[key] = seen with { Links = entry.Nlink, Seen = seen.Seen + 1, Blocks = entry.Blocks };
            }
            else
            {
                _allocated += (long)entry.Blocks * 512;
            }

            _newestWrite = Newest(_newestWrite, entry.MtimeSec);
            _newestChange = Newest(_newestChange, entry.CtimeSec);
            if (entry.Kind == TreeKind.File)
            {
                _newestFileWrite = Newest(_newestFileWrite, entry.MtimeSec);
            }

            return onEntry is null || onEntry(path);
        }

        /// <summary>A file whose every link is in the tree gives back its blocks once; one with a link outside gives back nothing.</summary>
        private void AddHardLinks()
        {
            foreach (LinkCount links in _links.Values)
            {
                if (links.Seen == (long)links.Links)
                {
                    _allocated += (long)links.Blocks * 512;
                }
            }
        }

        private TreeUsageReport Report(TreeKind kind, string? identity, string? device, bool stopped) =>
            new(
                kind,
                _allocated,
                _entries,
                Time(_newestWrite),
                Time(_newestFileWrite),
                Time(_newestChange),
                identity,
                device,
                _unreadable || kind == TreeKind.Unreadable,
                _otherDevice,
                stopped);

        private static long Newest(long current, long seconds) => current == NoTime || seconds > current ? seconds : current;

        private static DateTime? Time(long seconds) =>
            seconds == NoTime ? null : DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
    }

    /// <summary>The hard links of one file seen in the walk: how many it has, how many are in the tree, and its blocks.</summary>
    private readonly record struct LinkCount(ulong Links, long Seen, ulong Blocks);
}
