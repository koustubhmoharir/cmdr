using System.IO.Enumeration;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Shared.Core;

/// <summary>
/// The content walk's file system operations through the managed APIs: <see cref="FileSystemEnumerable{T}"/> lists a folder, and
/// <see cref="File.OpenHandle(string, FileMode, FileAccess, FileShare, FileOptions, long)"/> with <see cref="RandomAccess"/> reads a file.
/// It is the path on Windows, and on Linux when the search is asked to use it. The listing builds no <c>FileInfo</c> per entry.
/// The handle is opened with read access and with sharing for reads, writes and deletes.
/// </summary>
/// <remarks>
/// <para>
/// On Linux, a FIFO is listed as a file, and opening it blocks until a writer appears. The managed path therefore asks the kernel for the
/// file type (<c>statx</c>, without following a link) before it opens a file, and opens only a regular file. Other Unix systems are not
/// covered: the type is not checked there, so a FIFO would block.
/// </para>
/// <para>
/// NOT VERIFIED ON WINDOWS: the reparse point check, the listing and the handle flags are written against the documented behaviour of the
/// .NET APIs, without a Windows machine to run them on.
/// </para>
/// </remarks>
internal sealed class ContentWalkManaged : ContentWalkIo
{
    /// <summary>Lists hidden and system entries too, and fails on an unreadable folder rather than skipping it.</summary>
    private static readonly EnumerationOptions Entries = new()
    {
        AttributesToSkip = FileAttributes.None,
        RecurseSubdirectories = false,
        IgnoreInaccessible = false,
        ReturnSpecialDirectories = false,
        MatchType = MatchType.Simple,
    };

    /// <inheritdoc/>
    public override ContentChild Root(string fullPath)
    {
        return new ContentChild(string.Empty, fullPath, null, ContentKind.Folder);
    }

    /// <inheritdoc/>
    public override List<ContentChild>? List(ContentChild folder)
    {
        try
        {
            var children = new List<ContentChild>();
            foreach (ContentChild? child in new FileSystemEnumerable<ContentChild?>(folder.FullPath, Transform, Entries))
            {
                if (child is not null)
                {
                    children.Add(child);
                }
            }

            return children;
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public override ContentReader? Open(ContentChild file)
    {
        try
        {
            if (OperatingSystem.IsLinux() && !IsRegularFileOnLinux(file.FullPath))
            {
                return null;
            }

            // NOT VERIFIED ON WINDOWS. Sharing read, write and delete lets an editor keep a file open while it is searched.
            SafeFileHandle handle = File.OpenHandle(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return new ManagedReader(handle);
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// One entry of a listing. A <c>.git</c> entry is kept, because the walk needs to know it. A reparse point, which is a link, is left
    /// out. Any other entry is a folder or a file, as its attributes say.
    /// </summary>
    private static ContentChild? Transform(ref FileSystemEntry item)
    {
        string name = item.FileName.ToString();
        string fullPath = item.ToFullPath();
        if (item.FileName.SequenceEqual(".git".AsSpan()))
        {
            return new ContentChild(name, fullPath, null, ContentKind.GitEntry);
        }

        if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            return null;
        }

        return new ContentChild(name, fullPath, null, item.IsDirectory ? ContentKind.Folder : ContentKind.File);
    }

    /// <summary>Whether the path is a regular file, from <c>statx</c> without following a link. False when the kind cannot be read.</summary>
    private static bool IsRegularFileOnLinux(string path)
    {
        const int AtFdCwd = -100;
        const int AtSymlinkNoFollow = 0x100;
        const uint StatxTypeMask = 0x1;
        const int ModeTypeMask = 0xF000;
        const int ModeRegular = 0x8000;

        int result = LinuxNative.Statx(AtFdCwd, path, AtSymlinkNoFollow, StatxTypeMask, out LinuxNative.StatxBuffer buffer);
        return result == 0 && (buffer.Mode & ModeTypeMask) == ModeRegular;
    }

    /// <summary>A file opened through the managed APIs. The handle is closed once.</summary>
    private sealed class ManagedReader : ContentReader
    {
        private readonly SafeFileHandle _handle;

        public ManagedReader(SafeFileHandle handle)
        {
            _handle = handle;
        }

        public override int Read(Span<byte> buffer, long offset)
        {
            try
            {
                return RandomAccess.Read(_handle, buffer, offset);
            }
            catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
            {
                return 0;
            }
        }

        public override void Dispose()
        {
            _handle.Dispose();
        }
    }
}
