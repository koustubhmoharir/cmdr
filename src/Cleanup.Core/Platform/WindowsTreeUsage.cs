using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Shared.Core;

namespace Cleanup.Core;

/// <summary>Windows metadata walk. Reparse points and offline entries are refused rather than traversed.</summary>
internal static class WindowsTreeUsage
{
    private const uint BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000;
    private const uint Reparse = 0x400, Offline = 0x1000, RecallOnOpen = 0x40000, RecallOnDataAccess = 0x400000;
    private const uint DirectoryAttribute = 0x10;
    private const uint DeleteAccess = 0x10000, ShareAll = 7, OpenExisting = 3;
    private const int SharingViolation = 32, FileNotFound = 2, PathNotFound = 3;
    private const int FileBasicInfo = 0, FileStandardInfo = 1;

    internal static TreeUsageReport Measure(string path, Func<string, bool>? onEntry, CancellationToken cancellation)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException();
        }
        return new Walk(onEntry, cancellation).Run(path);
    }

    internal static string? DeviceOf(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException();
        }
        Entry entry = Read(path);
        return entry.Kind switch
        {
            TreeKind.Missing => null,
            TreeKind.Unreadable => throw new IOException($"Cannot read '{path}'."),
            _ => entry.Device,
        };
    }

    // Request access only. OPEN_EXISTING without DELETE_ON_CLOSE never removes or creates an entry.
    internal static InUseAnswer CheckUse(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException();
        }
        using SafeFileHandle handle = CreateFile(path, DeleteAccess, 0, IntPtr.Zero, OpenExisting, BackupSemantics | OpenReparsePoint, IntPtr.Zero);
        return !handle.IsInvalid ? InUseAnswer.No : Marshal.GetLastPInvokeError() == SharingViolation ? InUseAnswer.Yes : InUseAnswer.Unknown;
    }

    private readonly record struct Entry(TreeKind Kind, string? Device, string? Identity, uint Links, long Allocation, long Write, long Change, bool Unsafe);

    private static Entry Read(string path)
    {
        // Win32 may silently trim these characters and inspect a different sibling.
        if (path.EndsWith('.') || path.EndsWith(' '))
        {
            return new(TreeKind.Unreadable, null, null, 0, 0, 0, 0, false);
        }

        using SafeFileHandle handle = CreateFile(path, 0, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics | OpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastPInvokeError();
            return new(error is FileNotFound or PathNotFound ? TreeKind.Missing : TreeKind.Unreadable, null, null, 0, 0, 0, 0, false);
        }
        if (!GetFileInformationByHandle(handle, out HandleInfo info) ||
            !GetFileInformationByHandleEx(handle, FileBasicInfo, out BasicInfo basic, (uint)Marshal.SizeOf<BasicInfo>()) ||
            !GetFileInformationByHandleEx(handle, FileStandardInfo, out StandardInfo standard, (uint)Marshal.SizeOf<StandardInfo>()))
        {
            return new(TreeKind.Unreadable, null, null, 0, 0, 0, 0, false);
        }
        bool unsafeEntry = (basic.Attributes & (Reparse | Offline | RecallOnOpen | RecallOnDataAccess)) != 0;
        TreeKind kind = (basic.Attributes & Reparse) != 0 ? TreeKind.Link : (basic.Attributes & DirectoryAttribute) != 0 ? TreeKind.Folder : TreeKind.File;
        string device = info.VolumeSerialNumber.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new(kind, device, $"{device}:{info.FileIndexHigh}:{info.FileIndexLow}", standard.NumberOfLinks, standard.AllocationSize, basic.LastWriteTime, basic.ChangeTime, unsafeEntry);
    }

    private sealed class Walk(Func<string, bool>? callback, CancellationToken cancellation)
    {
        private readonly Dictionary<string, (uint Links, long Seen, long Allocation)> links = [];
        private readonly Stack<string> folders = new();
        private long allocated, count, write, fileWrite, change;
        private bool unreadable, otherDevice;
        private string? device;

        internal TreeUsageReport Run(string path)
        {
            cancellation.ThrowIfCancellationRequested();
            Entry root = Read(path);
            if (root.Kind is TreeKind.Missing or TreeKind.Unreadable)
            {
                return Report(root, false);
            }
            device = root.Device;
            if (!Count(path, root))
            {
                return Report(root, true);
            }
            if (root.Kind == TreeKind.Folder && !root.Unsafe)
            {
                folders.Push(path);
            }
            bool stopped = false;
            while (folders.Count > 0 && !stopped)
            {
                cancellation.ThrowIfCancellationRequested();
                string folder = folders.Pop();
                try
                {
                    foreach (string child in Directory.EnumerateFileSystemEntries(folder))
                    {
                        cancellation.ThrowIfCancellationRequested();
                        Entry entry = Read(child);
                        if (entry.Kind == TreeKind.Missing)
                        {
                            continue;
                        }
                        if (entry.Kind == TreeKind.Unreadable)
                        {
                            unreadable = true;
                            continue;
                        }
                        if (entry.Device != device)
                        {
                            otherDevice = true;
                            continue;
                        }
                        if (!Count(child, entry))
                        {
                            stopped = true;
                            break;
                        }
                        if (entry.Kind == TreeKind.Folder && !entry.Unsafe)
                        {
                            folders.Push(child);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    unreadable = true;
                }
            }
            // A link outside this tree keeps its allocation alive.
            foreach (var item in links.Values)
            {
                if (item.Seen == item.Links)
                {
                    allocated += item.Allocation;
                }
            }
            return Report(root, stopped);
        }

        private bool Count(string path, Entry entry)
        {
            count++;
            unreadable |= entry.Unsafe;
            if (entry.Kind != TreeKind.Folder && entry.Links > 1 && entry.Identity is not null)
            {
                links.TryGetValue(entry.Identity, out var seen);
                links[entry.Identity] = (entry.Links, seen.Seen + 1, entry.Allocation);
            }
            else
            {
                allocated += entry.Allocation;
            }
            write = Math.Max(write, entry.Write);
            change = Math.Max(change, entry.Change);
            if (entry.Kind == TreeKind.File)
            {
                fileWrite = Math.Max(fileWrite, entry.Write);
            }
            return entry.Unsafe || callback is null || callback(path);
        }

        private TreeUsageReport Report(Entry root, bool stopped) =>
            new(root.Kind, allocated, count, Time(write), Time(fileWrite), Time(change), root.Identity, root.Device,
                unreadable || root.Kind == TreeKind.Unreadable, otherDevice, stopped);

        private static DateTime? Time(long value) => value <= 0 ? null : DateTime.FromFileTimeUtc(value);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HandleInfo
    {
        public uint Attributes, CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh, VolumeSerialNumber, SizeHigh, SizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo
    {
        public long CreationTime, LastAccessTime, LastWriteTime, ChangeTime;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StandardInfo
    {
        public long AllocationSize, EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending, Directory;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out HandleInfo info);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass, out BasicInfo info, uint size);

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "GetFileInformationByHandleEx")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass, out StandardInfo info, uint size);
}
