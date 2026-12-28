using System.Buffers;
using System.Runtime.Versioning;

namespace Shared.Core;

/// <summary>
/// The unpacking: each entry is planned, then written into the temporary folder. Files are written with CreateNew, after an earlier entry of
/// the same path is removed. Symbolic links come after all files and only where nothing is, so that nothing is written through a link. Hard
/// links copy a file that is already unpacked. The folders get their modes and times last, deepest first.
/// </summary>
internal sealed partial class ArchiveExtractRun
{
    private const int ChunkSize = 64 * 1024;
    private const UnixFileMode PermissionBits = (UnixFileMode)0x1FF;
    private const UnixFileMode OwnerReadWrite = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode OwnerAll = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>The mode of a file whose archive gives none: 0666, so that the umask decides, as for any new file.</summary>
    private const UnixFileMode UnknownFileMode = (UnixFileMode)0x1B6;

    private readonly List<PlanNode> _directories = [];
    private readonly List<PlanNode> _links = [];
    private readonly List<PlanNode> _hardLinks = [];

    /// <summary>The permission bits that the umask allows for a new file, read from a probe file. Folders are kept within them.</summary>
    private UnixFileMode _allowed = PermissionBits;

    /// <param name="contents">What the scan counted. Its format is the format that the entries are read in.</param>
    /// <param name="selection">The entries to read from the selection instead of the archive, or null for the whole archive.</param>
    private void Unpack(ArchiveContents contents, ArchiveSelection? selection)
    {
        ExtractOptions options = _request.Extract!;
        using IArchiveReader reader = selection is null ? OpenArchive(contents.Format) : selection.OpenReader(_cancel);
        var planner = new ArchivePlanner(Layout, options.NewName, contents.TopLevelDirectory, contents.Format.BackslashSeparates(), _caseInsensitive);
        _allowed = ProbeUmask();
        _progress.AddTotals(contents.ItemCount, contents.TotalSize);
        foreach (PlanNode root in planner.InitialDirectories)
        {
            CreateDirectoryNode(root);
        }

        ArchiveEntry? entry;
        while ((entry = reader.Next()) is not null)
        {
            _cancel.ThrowIfCancellationRequested();
            PlanResult result = planner.Plan(entry);
            if (result.Action == PlanAction.Accepted)
            {
                WriteEntry(entry, result, reader.Content);
            }
        }

        _refusals = planner.Refusals;
        CreateLinks();
        CreateHardLinks();
        FinishDirectories();
    }

    /// <summary>Opens the whole archive for the forward pass. A file that is not the format the scan saw has changed since, so nothing is written.</summary>
    private IArchiveReader OpenArchive(ArchiveFormat format)
    {
        OpenedArchive opened = ArchiveOpener.Open(_archive, _cancel, forward: true);
        if (opened.Format != format)
        {
            opened.Dispose();
            throw new ArchiveException($"'{Path.GetFileName(_archive)}' changed while it was being read, so nothing was extracted.");
        }

        return opened.Reader;
    }

    /// <summary>Writes one placed entry. A failure of the entry is recorded and the rest goes on, unless the disk is full.</summary>
    private void WriteEntry(ArchiveEntry entry, PlanResult result, Stream content)
    {
        PlanNode node = result.Node!;
        try
        {
            if (result.NewDirectories is not null)
            {
                foreach (PlanNode folder in result.NewDirectories)
                {
                    CreateDirectoryNode(folder);
                }
            }

            // A later entry of the same path replaces what an earlier one wrote: the last entry counts.
            if (result.Replaced is { Written: true, Kind: ArchiveEntryKind.File } replaced)
            {
                File.Delete(PathOf(replaced));
                replaced.Written = false;
            }

            switch (node.Kind)
            {
                case ArchiveEntryKind.Directory:
                    if (!node.Written)
                    {
                        CreateDirectoryNode(node);
                    }

                    break;

                case ArchiveEntryKind.File:
                    WriteFile(entry, node, content);
                    break;

                case ArchiveEntryKind.SymbolicLink:
                    _links.Add(node);
                    break;

                case ArchiveEntryKind.HardLink:
                    _hardLinks.Add(node);
                    break;
            }
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            EntryFailed(node, ex);
        }
    }

    private void WriteFile(ArchiveEntry entry, PlanNode node, Stream content)
    {
        string path = PathOf(node);
        RequireRealFolder(Path.GetDirectoryName(path)!);
        RequireMissing(path);
        long written = CopyIntoNewFile(path, node.Mode, content, entry.RawName);
        if (written != entry.Size)
        {
            // A cut-off tar may end inside the content without an error.
            throw new ArchiveException($"'{entry.RawName}' in '{Path.GetFileName(_archive)}' is damaged: its content is {written:N0} bytes, but its header says {entry.Size:N0}.");
        }

        if (node.ModifiedUtc is { } modified)
        {
            File.SetLastWriteTimeUtc(path, modified);
        }

        node.Written = true;
        _progress.ItemDone();
    }

    private void CreateDirectoryNode(PlanNode node)
    {
        string path = PathOf(node);
        RequireRealFolder(Path.GetDirectoryName(path)!);
        RequireMissing(path);
        UnixOwnership.CreateDirectory(path);
        node.Written = true;
        _directories.Add(node);
    }

    /// <summary>
    /// Creates the symbolic links, once every file is in place. A link is made only where nothing is, and its folder must be a real folder,
    /// so that the link cannot be made through another link.
    /// </summary>
    private void CreateLinks()
    {
        foreach (PlanNode node in _links)
        {
            if (!node.Alive)
            {
                continue;
            }

            try
            {
                string path = PathOf(node);
                RequireRealFolder(Path.GetDirectoryName(path)!);
                RequireMissing(path);

                // NOT VERIFIED ON WINDOWS: a link to a folder needs a folder link there, and that is not checked here.
                File.CreateSymbolicLink(path, node.LinkTarget!);
                if (OperatingSystem.IsLinux())
                {
                    FileJobRun.GiveLinkAway(path, Path.GetDirectoryName(path)!);
                    if (node.ModifiedUtc is { } modified)
                    {
                        SetLinkTime(path, modified);
                    }
                }

                node.Written = true;
                _progress.ItemDone();
            }
            catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
            {
                EntryFailed(node, ex);
            }
        }
    }

    /// <summary>A hard link is a copy of the file it names, which must already be unpacked. The bytes are counted in the progress.</summary>
    private void CreateHardLinks()
    {
        foreach (PlanNode node in _hardLinks)
        {
            if (!node.Alive)
            {
                continue;
            }

            try
            {
                PlanNode? source = node.Source;
                if (source is not { Alive: true, Written: true, Kind: ArchiveEntryKind.File })
                {
                    throw new IOException("the file it links to is no longer in the archive before it");
                }

                string from = PathOf(source);
                string path = PathOf(node);
                if (FileEntry.Kind(from) != EntryKind.File)
                {
                    throw new IOException("the file it links to is not a file");
                }

                RequireRealFolder(Path.GetDirectoryName(path)!);
                RequireMissing(path);
                using var input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1);
                CopyIntoNewFile(path, node.Mode, input, archiveEntry: null);

                if (node.ModifiedUtc is { } modified)
                {
                    File.SetLastWriteTimeUtc(path, modified);
                }

                node.Written = true;
                _progress.ItemDone();
            }
            catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
            {
                EntryFailed(node, ex);
            }
        }
    }

    /// <summary>
    /// Sets each folder's mode and modified time, deepest first, so that a folder's own time is not changed by its children. The mode keeps
    /// the permission bits the archive gives that the umask allows, and the owner can always read, write and enter it.
    /// </summary>
    private void FinishDirectories()
    {
        for (int i = _directories.Count - 1; i >= 0; i--)
        {
            PlanNode folder = _directories[i];
            try
            {
                string path = PathOf(folder);
                if (OperatingSystem.IsLinux() && folder.Mode is { } mode)
                {
                    FileJobRun.SetFolderMode(path, (mode & PermissionBits & _allowed) | OwnerAll);
                }

                if (folder.ModifiedUtc is { } modified)
                {
                    Directory.SetLastWriteTimeUtc(path, modified);
                }
            }
            catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
            {
                _errors.Add(new FileJobError(_archive, $"Cannot extract '{folder.RawName}': its mode or modified time could not be set: {ex.Message}"));
            }
        }
    }

    /// <summary>
    /// Copies the content of one entry, or of a file of the archive being unpacked, in chunks. Cancellation is checked before each chunk.
    /// A read of the archive that fails is damage, and stops the extraction; a write that fails is the caller's to record.
    /// </summary>
    /// <param name="source">What to read.</param>
    /// <param name="destination">Where the bytes go.</param>
    /// <param name="archiveEntry">The entry's name when the source is the archive, so that a failed read is reported as damage. Null for a copy within the temporary folder.</param>
    /// <returns>How many bytes were copied.</returns>
    private long CopyContent(Stream source, Stream destination, string? archiveEntry)
    {
        long total = 0;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(ChunkSize);
        try
        {
            while (true)
            {
                _cancel.ThrowIfCancellationRequested();
                int read = ReadChunk(source, buffer, archiveEntry);
                if (read == 0)
                {
                    return total;
                }

                destination.Write(buffer, 0, read);
                total += read;
                _progress.AddBytes(read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private int ReadChunk(Stream source, byte[] buffer, string? archiveEntry)
    {
        if (archiveEntry is null)
        {
            return source.Read(buffer, 0, ChunkSize);
        }

        try
        {
            return source.Read(buffer, 0, ChunkSize);
        }
        catch (Exception ex) when (ex is not (ArchiveException or OperationCanceledException))
        {
            throw ArchiveErrors.Translate(ex, Path.GetFileName(_archive), _cancel, archiveEntry);
        }
    }

    /// <summary>
    /// Records a failed entry, and removes what it left. A full disk ends the extraction, since nothing more can be written.
    /// </summary>
    private void EntryFailed(PlanNode node, Exception ex)
    {
        if (FileJobRun.IsDiskFull(ex))
        {
            throw new ArchiveException("The disk is full, so the extraction stopped and nothing was placed.", ex);
        }

        node.Alive = false;
        _errors.Add(new FileJobError(_archive, $"Cannot extract '{node.RawName}': {ex.Message}"));
    }

    /// <summary>The parent must be a real folder: a link is never a place to write through.</summary>
    private static void RequireRealFolder(string folder)
    {
        if (FileEntry.Kind(folder) != EntryKind.Folder)
        {
            throw new IOException($"its folder '{folder}' is not a folder that was made for the archive");
        }
    }

    /// <summary>A path is written only where nothing is. A link counts as something, even a broken one.</summary>
    private static void RequireMissing(string path)
    {
        if (FileEntry.Kind(path) != EntryKind.Missing)
        {
            throw new IOException($"something is already at '{Path.GetFileName(path)}'");
        }
    }

    private string PathOf(PlanNode node)
    {
        string path = _staging;
        foreach (string part in node.Parts)
        {
            path = Path.Join(path, part);
        }

        return path;
    }

    /// <summary>
    /// Copies into a new file. A copy that fails removes the partial file, which is then known to be this run's own, since CreateNew
    /// only succeeds where nothing was. A file that already existed is never touched by this.
    /// </summary>
    private long CopyIntoNewFile(string path, UnixFileMode? mode, Stream source, string? archiveEntry)
    {
        using FileStream output = CreateNewFile(path, mode);
        try
        {
            UnixOwnership.GiveNewFileAway(output.SafeFileHandle, Path.GetDirectoryName(path)!);
            return CopyContent(source, output, archiveEntry);
        }
        catch
        {
            output.Dispose();
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
            {
                // The partial file stays until the temporary folder is removed, which removes it in any case.
            }

            throw;
        }
    }

    /// <summary>A new file: CreateNew, with the nine permission bits of the archive plus owner read and write, so that the umask applies.</summary>
    private static FileStream CreateNewFile(string path, UnixFileMode? mode)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };

        // Windows has no unix mode. The creation mode is set only where it means something.
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = ((mode ?? UnknownFileMode) & PermissionBits) | OwnerReadWrite;
        }

        return new FileStream(path, options);
    }

    /// <summary>Makes a file with the umask applied, to learn what the umask allows. The probe is removed at once.</summary>
    private UnixFileMode ProbeUmask()
    {
        if (!OperatingSystem.IsLinux())
        {
            return PermissionBits;
        }

        string probe = Path.Join(_staging, ".probe" + StagingSuffix);
        using (new FileStream(probe, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, UnixCreateMode = PermissionBits }))
        {
        }

        UnixFileMode allowed = File.GetUnixFileMode(probe) & PermissionBits;
        File.Delete(probe);
        return allowed;
    }

    [UnsupportedOSPlatform("windows")]
    private static void SetLinkTime(string link, DateTime utc)
    {
        if (LinuxNative.UtimensAt(-100, link, FileJobRun.ToTimes(utc), 0x100) != 0)
        {
            throw new IOException($"The modified time of '{Path.GetFileName(link)}' could not be set.");
        }
    }
}
