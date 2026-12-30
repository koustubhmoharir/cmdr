using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Shared.Core;

/// <summary>
/// Deleting a tree by folder handles (<see cref="FileJobRequest.ByFolderHandles"/>). Every folder is opened from its parent's handle without
/// following a link, listed through its own handle, and every entry is removed from its parent's handle. A path is only a text for progress and
/// errors, so a folder that another program moves or swaps for a link meanwhile cannot lead the job elsewhere. Otherwise it does what
/// <see cref="DeleteEntry"/> does, with the same words for the same errors.
/// </summary>
internal sealed partial class FileJobRun
{
    /// <summary>
    /// The most folders of one source that are held open, so that a deep tree does not run out of descriptors. A folder above these is closed
    /// and opened again, as the parent of the one below it, when the walk comes back.
    /// </summary>
    internal const int MaxOpenFolders = 32;

    private const uint StatxTypeAndInode = 0x1 | 0x100; // STATX_TYPE | STATX_INO
    private const int Eperm = 1;
    private const int Enoent = 2;
    private const int Eacces = 13;
    private const int Enotdir = 20;
    private const int Eloop = 40;

    /// <summary>A folder of the walk: what <see cref="Frame"/> has, with its handle and its identity.</summary>
    private sealed class OpenFolder(string path, string name, List<string> names, ulong device, ulong inode, int errorsAtStart)
    {
        public string Path { get; } = path;
        public string Name { get; } = name;
        public List<string> Names { get; } = names;
        public ulong Device { get; } = device;
        public ulong Inode { get; } = inode;
        public int ErrorsAtStart { get; } = errorsAtStart;
        public int Next { get; set; }

        /// <summary>The open handle, or -1 while the folder is closed to save descriptors.</summary>
        public int Handle { get; set; } = -1;
    }

    /// <summary>The walk of one source: the handle of its parent, the device that it stays on, and the folders that are open.</summary>
    private sealed class HandleWalk : IDisposable
    {
        public int Parent { get; set; } = -1;
        public ulong Device { get; set; }
        public List<OpenFolder> Folders { get; } = [];

        public void Dispose()
        {
            foreach (OpenFolder folder in Folders)
            {
                Close(folder.Handle);
            }

            Close(Parent);
        }

        public static void Close(int handle)
        {
            if (handle >= 0)
            {
                LinuxDirectory.CloseFile(handle);
            }
        }
    }

    /// <summary>Deletes one top-level source.</summary>
    [SupportedOSPlatform("linux")]
    private void DeleteByHandles(string source)
    {
        _cancel.ThrowIfCancellationRequested();
        _progress.SetCurrent(source);
        using var walk = new HandleWalk();
        try
        {
            // The 64-bit layout of a folder entry is the only one that is read.
            if (!Environment.Is64BitProcess)
            {
                Fail(source, $"Cannot delete '{source}' because it cannot be done safely on this system.");
                return;
            }

            if (!OpenParent(source, walk))
            {
                return;
            }

            HandleEntry(walk, walk.Parent, Path.GetFileName(source), source, listed: false);
            while (walk.Folders.Count > 0)
            {
                OpenFolder folder = walk.Folders[^1];
                if (folder.Next < folder.Names.Count)
                {
                    string name = folder.Names[folder.Next++];
                    string path = Path.Join(folder.Path, name);
                    _cancel.ThrowIfCancellationRequested();
                    _progress.SetCurrent(path);
                    HandleEntry(walk, folder.Handle, name, path, listed: true);
                }
                else if (!LeaveFolder(walk))
                {
                    return;
                }
            }
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            FailFrom(source, ex);
        }
        catch (EntryPointNotFoundException)
        {
            // A C library without one of the calls.
            Fail(source, $"Cannot delete '{source}' because it cannot be done safely on this system.");
        }
    }

    // Opens the folder that holds the source, one name at a time from the root, so that a link on the way is an error and never followed.
    private bool OpenParent(string source, HandleWalk walk)
    {
        int handle = LinuxDirectory.OpenRoot(out int error);
        string at = "/";
        string[] names = Path.GetDirectoryName(source)!.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; handle >= 0 && i < names.Length; i++)
        {
            int above = handle;
            at = Path.Join(at, names[i]);
            handle = LinuxDirectory.OpenFolderAt(above, names[i], readable: false, out error);
            HandleWalk.Close(above);
        }

        if (handle >= 0)
        {
            walk.Parent = handle;
            if (LinuxDirectory.StatAt(handle, "", StatxTypeAndInode, out LinuxNative.StatxBuffer parent, out error) == 0)
            {
                walk.Device = DeviceOf(Path.GetDirectoryName(source)!, parent);
                return true;
            }
        }

        if (error == Enoent)
        {
            Fail(source, $"Cannot delete '{source}' because it does not exist.");
        }
        else if (error is Enotdir or Eloop)
        {
            Fail(source, $"Cannot delete '{source}' because '{at}' is a link or not a folder.");
        }
        else
        {
            FailFrom(source, ErrorOf(error, source));
        }

        return false;
    }

    /// <summary>Deletes one entry of an open folder, as <see cref="DeleteEntry"/> does: a folder is only opened and listed here.</summary>
    /// <param name="walk">The walk of the source.</param>
    /// <param name="parent">The handle of the folder that holds the entry.</param>
    /// <param name="name">The entry's name in it.</param>
    /// <param name="path">The path, for progress and errors.</param>
    /// <param name="listed">Whether the name came from a listing, so that an entry that has gone meanwhile is what was asked for.</param>
    private void HandleEntry(HandleWalk walk, int parent, string name, string path, bool listed)
    {
        try
        {
            if (LinuxDirectory.StatAt(parent, name, StatxTypeAndInode, out LinuxNative.StatxBuffer entry, out int error) != 0)
            {
                if (error is not (Enoent or Enotdir))
                {
                    throw new IOException($"Cannot read '{path}': {Marshal.GetPInvokeErrorMessage(error)}", error);
                }

                if (!listed)
                {
                    Fail(path, $"Cannot delete '{path}' because it does not exist.");
                }

                return;
            }

            if ((entry.Mode & LinuxDirectory.ModeTypeMask) == LinuxDirectory.ModeDirectory)
            {
                EnterFolder(walk, parent, name, path, listed);
                return;
            }

            // A name that has gone since counts as removed, as File.Delete has it.
            if (LinuxDirectory.RemoveAt(parent, name, isFolder: false, out error) != 0 && error != Enoent)
            {
                throw ErrorOf(error, path);
            }

            _progress.ItemDone();
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            FailFrom(path, ex);
        }
    }

    private void EnterFolder(HandleWalk walk, int parent, string name, string path, bool listed)
    {
        _progress.OnEntering?.Invoke(path);
        int handle = LinuxDirectory.OpenFolderAt(parent, name, readable: true, out int error);
        if (handle < 0)
        {
            if (error == Enoent && listed)
            {
                return; // The folder went after it was listed.
            }

            throw error is Enotdir or Eloop
                ? new IOException("It was a folder, and now it is a link or something else.")
                : ErrorOf(error, path);
        }

        bool kept = false;
        try
        {
            if (LinuxDirectory.StatAt(handle, "", StatxTypeAndInode, out LinuxNative.StatxBuffer folder, out error) != 0)
            {
                throw ErrorOf(error, path);
            }

            ulong device = DeviceOf(path, folder);
            if (device != walk.Device)
            {
                Fail(path, $"Cannot delete '{path}' because it is on another file system, which is not entered.");
                return;
            }

            List<string> names = LinuxDirectory.ReadNames(handle, out error) ?? throw ErrorOf(error, path);
            names.Sort(StringComparer.Ordinal);
            walk.Folders.Add(new OpenFolder(path, name, names, device, folder.Ino, _errors.Count) { Handle = handle });
            kept = true;
        }
        finally
        {
            if (!kept)
            {
                HandleWalk.Close(handle);
            }
        }

        if (walk.Folders.Count > MaxOpenFolders)
        {
            OpenFolder above = walk.Folders[^(MaxOpenFolders + 1)];
            HandleWalk.Close(above.Handle);
            above.Handle = -1;
        }
    }

    /// <summary>
    /// Leaves the innermost folder, and removes it when nothing in it failed. Its parent is opened again first when it was closed. Returns
    /// false when the parent cannot be had again, which ends the walk of the source.
    /// </summary>
    private bool LeaveFolder(HandleWalk walk)
    {
        OpenFolder folder = walk.Folders[^1];
        OpenFolder? above = walk.Folders.Count > 1 ? walk.Folders[^2] : null;
        if (above is { Handle: < 0 })
        {
            // By "..", which leads elsewhere when the folder was moved meanwhile: it must be the same folder.
            int handle = LinuxDirectory.OpenParentFolder(folder.Handle, out int error);
            LinuxNative.StatxBuffer found = default;
            if (handle < 0 || LinuxDirectory.StatAt(handle, "", StatxTypeAndInode, out found, out error) != 0)
            {
                HandleWalk.Close(handle);
                FailFrom(above.Path, ErrorOf(error, above.Path));
                return false;
            }

            if (found.Ino != above.Inode || DeviceOf(above.Path, found) != above.Device)
            {
                HandleWalk.Close(handle);
                Fail(above.Path, $"Cannot delete '{above.Path}' because it was moved while its contents were deleted.");
                return false;
            }

            above.Handle = handle;
        }

        walk.Folders.RemoveAt(walk.Folders.Count - 1);
        HandleWalk.Close(folder.Handle);
        if (_errors.Count != folder.ErrorsAtStart)
        {
            return true; // What is left holds whatever could not be deleted, and its error is recorded.
        }

        if (LinuxDirectory.RemoveAt(above?.Handle ?? walk.Parent, folder.Name, isFolder: true, out int failure) == 0)
        {
            _progress.ItemDone();
        }
        else
        {
            FailFrom(folder.Path, ErrorOf(failure, folder.Path));
        }

        return true;
    }

    private ulong DeviceOf(string path, in LinuxNative.StatxBuffer buffer)
    {
        ulong device = ((ulong)buffer.DevMajor << 32) | buffer.DevMinor;
        return _progress.DeviceSeen?.Invoke(path, device) ?? device;
    }

    // The exception that .NET gives for this error of a path, so that the messages are the same both ways. The number is the HResult, as
    // IsDiskFull reads it.
    private static Exception ErrorOf(int error, string path) => error switch
    {
        Eacces or Eperm => new UnauthorizedAccessException($"Access to the path '{path}' is denied."),
        Enoent => new DirectoryNotFoundException($"Could not find a part of the path '{path}'."),
        _ => new IOException($"{Marshal.GetPInvokeErrorMessage(error)} : '{path}'", error),
    };
}
