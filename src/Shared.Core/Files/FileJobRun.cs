using System.Runtime.Versioning;

namespace Shared.Core;

/// <summary>
/// One run of a <see cref="FileJob"/>. It runs on one thread. Trees are walked with an explicit stack of folders, so depth does not
/// use the thread's stack. The same rules protect data for each operation: a target name is written only by an atomic rename, a source
/// is removed only once its copy is in place, and a link is never followed.
/// </summary>
internal sealed partial class FileJobRun
{
    private const int MaxAttempts = 100;
    private const int MaxFreeNumber = 10000;
    private const UnixFileMode Permissions = (UnixFileMode)0x1FF; // the nine permission bits, no setuid, setgid or sticky
    private const UnixFileMode UserWritable = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private readonly FileJobRequest _request;
    private readonly IFileJobHost _host;
    private readonly FileJobProgress _progress;
    private readonly CancellationToken _cancel;
    private readonly List<FileJobError> _errors = [];
    private readonly List<string> _created = [];
    private int _done;
    private int _skipped;
    private int _deleted;
    private int _left;

    /// <summary>Every skip, nested or top-level. A folder whose subtree had a skip is not removed by a move.</summary>
    private int _skipEvents;

    // The answers for all the rest. A conflict whose target cannot be overwritten has its own, so that "skip all" there does not also skip the files
    // that the user chose to overwrite.
    private ConflictChoice? _forAll;
    private ConflictChoice? _forAllBlocked;
    private string _destination = "";
    private string _destinationPhysical = "";

    internal FileJobRun(FileJobRequest request, IFileJobHost host, FileJobProgress progress, CancellationToken cancel)
    {
        _request = request;
        _host = host;
        _progress = progress;
        _cancel = cancel;
    }

    private bool Copying => _request.Kind == FileJobKind.Copy;

    private bool Moving => _request.Kind == FileJobKind.Move;

    private bool Deleting => _request.Kind == FileJobKind.Delete;

    /// <summary>Whether the sources have a destination folder. A delete and a move to the Trash have none.</summary>
    private bool HasDestination => Copying || Moving;

    /// <summary>Whether the walk removes entries: a delete does, and so does a Trash job's set-aside phase, once the host agrees.</summary>
    private bool Removing => Deleting || _removingSetAside;

    private string Verb => _request.Kind switch
    {
        FileJobKind.Copy => "copy",
        FileJobKind.Move => "move",
        _ => "delete",
    };

    /// <summary>Where a placement ended up, and whether the name was taken meanwhile, so the caller asks again.</summary>
    private readonly record struct PlaceResult(string? Path, bool Taken);

    private static readonly PlaceResult TakenAgain = new(null, true);
    private static readonly PlaceResult Failed = new(null, false);

    /// <summary>
    /// A folder whose entries are being handled. The counters say whether anything in its subtree failed or was skipped. <c>Kinds</c>, when
    /// set, has the kind of each name in <c>Names</c>, from the same listing; only a Windows delete sets it.
    /// </summary>
    private sealed record Frame(
        string Source,
        string Target,
        List<string> Names,
        bool Created,
        bool Moving,
        UnixFileMode? Mode,
        DateTime? Modified,
        int ErrorsAtStart,
        int SkipsAtStart,
        IReadOnlyList<EntryKind>? Kinds = null)
    {
        public int Next { get; set; }
    }

    /// <summary>Runs the job. Cancellation and a full disk end it here, and are reported in the result.</summary>
    internal FileJobResult Execute()
    {
        bool cancelled = false;
        try
        {
            if (HasDestination && !PrepareDestination())
            {
                return Result(cancelled: false);
            }

            List<string> sources = PrepareSources();
            if (HasDestination && _host is IConflictBatchHost batchHost)
            {
                ExecuteBatch(sources, batchHost);
                return Result(cancelled: false);
            }
            if (HasDestination && _request.CreateDestination && !Directory.Exists(_destination) && !CreateDestination(sources))
            {
                return Result(cancelled: false);
            }
            Scan(sources);
            foreach (string source in sources)
            {
                ProcessTop(source);
            }

            if (Trashing)
            {
                SettleSetAside();
            }
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        catch (DiskFullStop)
        {
            // Recorded where the disk filled. Nothing else is touched after that.
        }
        finally
        {
            if (_batchHost is not null && !_batchFinished) FinishBatch();
            _progress.SetCurrent(null);
        }

        return Result(cancelled);
    }

    private FileJobResult Result(bool cancelled) => new(_done, _skipped, _errors.ToArray(), cancelled, _created.ToArray(), _deleted, _left) { Renamed = _renamed.ToArray() };

    private bool PrepareDestination()
    {
        string given = _request.Destination!;
        string? full = Normalize(given);
        if (full is null || (!_request.CreateDestination && !Directory.Exists(full)))
        {
            Fail(given, $"Cannot {Verb} into '{given}' because it is not an existing folder.");
            return false;
        }

        try
        {
            _destinationPhysical = PhysicalPath.Resolve(full);
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            Fail(given, $"Cannot {Verb} into '{given}': {ex.Message}");
            return false;
        }

        _destination = full;
        return true;
    }

    // Check every source before writing anything. Creating a destination inside a source
    // would change the tree before the normal per-entry checks run.
    private bool CreateDestination(IReadOnlyList<string> sources)
    {
        _cancel.ThrowIfCancellationRequested();
        try
        {
            if (_errors.Count != 0 || sources.Count == 0) return false;
            foreach (string source in sources)
            {
                _cancel.ThrowIfCancellationRequested();
                EntryKind kind = FileEntry.Kind(source);
                if (kind == EntryKind.Missing)
                {
                    Fail(source, $"Cannot {Verb} '{source}' because it does not exist.");
                    return false;
                }
                if (!CheckTopLevel(source, kind, _destination)) return false;
            }
            _cancel.ThrowIfCancellationRequested();
            FileOperations.CreateItem(_destination, isFolder: true, createParents: true);
            return true;
        }
        catch (FileOperationException ex)
        {
            Fail(_destination, ex.Message);
            return false;
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            Fail(_destination, $"Cannot {Verb} into '{_destination}': {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// The sources as full paths, in order. A root is refused. A source inside another folder source is dropped, because that folder's
    /// operation already covers it; a repeated source is dropped too. A link is never a container, so a source beneath a link is kept.
    /// </summary>
    private List<string> PrepareSources()
    {
        var sources = new List<string>();
        var seen = new HashSet<string>(PathComparison.Comparer);
        foreach (string given in _request.Sources)
        {
            string? full = Normalize(given);
            if (full is null)
            {
                Fail(given, $"Cannot {Verb} '{given}' because the path is not valid.");
            }
            else if (Path.GetPathRoot(full) == full)
            {
                Fail(given, $"Cannot {Verb} '{given}' because it is a drive or the root folder.");
            }
            else if (seen.Add(full))
            {
                sources.Add(full);
            }
        }

        bool IsCovered(string source)
        {
            for (string? parent = Path.GetDirectoryName(source); parent is not null; parent = Path.GetDirectoryName(parent))
            {
                if (seen.Contains(parent) && IsFolder(parent))
                {
                    return true;
                }
            }

            return false;
        }

        return sources.Where(source => !IsCovered(source)).ToList();
    }

    /// <summary>Full path without trailing separators. Null when the path cannot be a path.</summary>
    private static string? Normalize(string path)
    {
        if (path.Contains('\0'))
        {
            return null;
        }

        try
        {
            string full = Path.GetFullPath(path);
            string trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return trimmed.Length == 0 ? full : trimmed;
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return null;
        }
    }

    private bool IsFolder(string path)
    {
        try
        {
            return FileEntry.Kind(path) == EntryKind.Folder;
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return false;
        }
    }

    /// <summary>Handles one top-level source: its guard, then the operation, then the walk of what it holds.</summary>
    private void ProcessTop(string source)
    {
        _cancel.ThrowIfCancellationRequested();
        if (Trashing)
        {
            TrashTop(source);
            return;
        }

        int errorsBefore = _errors.Count;
        int skipsBefore = _skipEvents;
        string? refusal = _request.Kind switch
        {
            FileJobKind.Move => _host.Guard("move", source),
            FileJobKind.Delete => _host.Guard("delete", source),
            _ => null,
        };

        var stack = new Stack<Frame>();
        string? placed = null;
        if (refusal is not null)
        {
            Fail(source, refusal);
        }
        else if (Deleting && _request.ByFolderHandles && OperatingSystem.IsLinux())
        {
            DeleteByHandles(source);
        }
        else if (Deleting)
        {
            DeleteEntry(source, stack);
        }
        else
        {
            placed = PlaceEntry(source, _destination, stack, top: true);
        }

        Drain(stack);
        if (placed is not null)
        {
            _created.Add(placed);
        }

        if (_errors.Count != errorsBefore)
        {
            return;
        }

        if (_skipEvents != skipsBefore)
        {
            _skipped++;
        }
        else
        {
            _done++;
        }
    }

    /// <summary>Works through the open folders, innermost first, until none is left.</summary>
    private void Drain(Stack<Frame> stack)
    {
        while (stack.Count > 0)
        {
            Frame frame = stack.Peek();
            if (frame.Next < frame.Names.Count)
            {
                string child = Path.Join(frame.Source, frame.Names[frame.Next]);
                EntryKind? known = frame.Kinds?[frame.Next];
                frame.Next++;
                if (Removing)
                {
                    DeleteEntry(child, stack, known);
                }
                else
                {
                    PlaceEntry(child, frame.Target, stack, top: false);
                }

                continue;
            }

            stack.Pop();
            FinishFolder(frame);
        }
    }

    /// <summary>
    /// Handles one entry, placing it in <paramref name="folder"/> under its own name. A new folder is pushed onto <paramref name="stack"/>
    /// to be filled. Returns the path the entry now has, or null when it was skipped or failed.
    /// </summary>
    private string? PlaceEntry(string source, string folder, Stack<Frame> stack, bool top)
    {
        _cancel.ThrowIfCancellationRequested();
        _progress.SetCurrent(source);
        EntryKind kind = EntryKind.Missing;
        try
        {
            kind = FileEntry.Kind(source);
            return PlaceKind(source, kind, folder, stack, top);
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            FailFrom(source, ex);
            return null;
        }
        finally
        {
            if (kind is EntryKind.File or EntryKind.Link or EntryKind.Special)
            {
                _progress.ItemDone();
            }
        }
    }

    private string? PlaceKind(string source, EntryKind kind, string folder, Stack<Frame> stack, bool top)
    {
        if (kind == EntryKind.Missing)
        {
            Fail(source, $"Cannot {Verb} '{source}' because it does not exist.");
            return null;
        }

        if (Copying && kind == EntryKind.Special)
        {
            Fail(source, $"Cannot copy '{source}' because it is a FIFO, socket or device.");
            return null;
        }

        if (top && !CheckTopLevel(source, kind, folder))
        {
            return null;
        }

        string name = Path.GetFileName(source);
        string target = Path.Join(folder, name);
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            EntryKind targetKind = FileEntry.Kind(target);
            if (targetKind == EntryKind.Missing)
            {
                PlaceResult placed = PlaceNew(source, kind, target, stack);
                if (!placed.Taken)
                {
                    return placed.Path;
                }

                continue; // The name was taken after it was looked at, so it is a conflict now.
            }

            if (Copying && InFolder(source, folder))
            {
                // A copy into its own folder never asks. The copy takes a free name beside the original.
                target = FreeName(folder, name, kind);
                continue;
            }

            bool sameItem = SameItem(source, target);
            if (kind == EntryKind.Folder && targetKind == EntryKind.Folder)
            {
                if (sameItem)
                {
                    Fail(source, $"Cannot {Verb} '{source}' because '{target}' is the same folder.");
                    return null;
                }

                return MergeInto(source, target, stack);
            }

            bool folderInvolved = kind == EntryKind.Folder || targetKind == EntryKind.Folder;
            bool canOverwrite = !folderInvolved && !sameItem;
            switch (Decide(Describe(source, kind, target, targetKind, folderInvolved, canOverwrite)))
            {
                case ConflictChoice.Skip:
                    _skipEvents++;
                    return null;

                case ConflictChoice.Cancel:
                    throw new OperationCanceledException(_cancel);

                case ConflictChoice.KeepBoth:
                    target = FreeName(folder, name, kind);
                    continue;

                default:
                    if (!canOverwrite)
                    {
                        Fail(source, $"'{target}' cannot be overwritten, so '{source}' was left alone.");
                        return null;
                    }

                    string? refusal = _host.Guard("overwrite", target);
                    if (refusal is not null)
                    {
                        Fail(target, refusal);
                        return null;
                    }

                    return PlaceOver(source, kind, target, stack).Path;
            }
        }

        Fail(source, $"Cannot {Verb} '{source}' because '{target}' keeps changing.");
        return null;
    }

    /// <summary>The checks that only a top-level source needs. Returns false, having recorded the error, when it must not go on.</summary>
    private bool CheckTopLevel(string source, EntryKind kind, string folder)
    {
        if (Moving && InFolder(source, folder) && !(_host is IConflictBatchHost && _request.RenameTo is not null))
        {
            Fail(source, $"Cannot move '{source}' because it is already in '{folder}'.");
            return false;
        }

        if (kind == EntryKind.Folder && FileEntry.IsInside(_destinationPhysical, PhysicalPath.Resolve(source)))
        {
            Fail(source, $"Cannot {Verb} '{source}' into itself, because '{folder}' is inside it.");
            return false;
        }

        return true;
    }

    /// <summary>Places an entry whose target name is free: a rename when moving, a copy otherwise. A folder is created and filled later.</summary>
    private PlaceResult PlaceNew(string source, EntryKind kind, string target, Stack<Frame> stack)
    {
        if (Copying)
        {
            if (kind == EntryKind.Folder)
            {
                return StartFolder(source, target, stack, moving: false);
            }

            return CopyToTarget(source, kind, target, replace: false) ? TakenAgain : new PlaceResult(target, false);
        }

        RenameOutcome outcome = TryRename(source, target, replace: false);
        if (outcome == RenameOutcome.Renamed)
        {
            return new PlaceResult(target, false);
        }

        if (outcome == RenameOutcome.Taken)
        {
            return TakenAgain;
        }

        // The rename refused to cross file systems, and nothing moved.
        if (kind == EntryKind.Special)
        {
            Fail(source, $"Cannot move '{source}' to another file system, because it is a FIFO, socket or device.");
            return Failed;
        }

        if (kind == EntryKind.Folder)
        {
            return StartFolder(source, target, stack, moving: true);
        }

        return MoveByCopy(source, kind, target, replace: false);
    }

    /// <summary>Replaces an existing file or link. The old entry is replaced in one rename, so it stays whole until the new one is in place.</summary>
    private PlaceResult PlaceOver(string source, EntryKind kind, string target, Stack<Frame> stack)
    {
        if (kind == EntryKind.Folder)
        {
            Fail(source, $"'{target}' is a folder, so '{source}' cannot replace it.");
            return Failed;
        }

        if (Copying)
        {
            return CopyToTarget(source, kind, target, replace: true) ? TakenAgain : new PlaceResult(target, false);
        }

        if (TryRename(source, target, replace: true) == RenameOutcome.Renamed)
        {
            return new PlaceResult(target, false);
        }

        if (kind == EntryKind.Special)
        {
            Fail(source, $"Cannot move '{source}' to another file system, because it is a FIFO, socket or device.");
            return Failed;
        }

        return MoveByCopy(source, kind, target, replace: true);
    }

    /// <summary>
    /// A move across file systems: the copy is complete in place before the source is removed. If the removal fails, both exist and the
    /// error says so.
    /// </summary>
    private PlaceResult MoveByCopy(string source, EntryKind kind, string target, bool replace)
    {
        if (CopyToTarget(source, kind, target, replace))
        {
            return TakenAgain;
        }

        try
        {
            DeleteLeaf(source, kind);
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            Fail(source, $"'{source}' was copied to '{target}', but it was not removed: {ex.Message}");
        }

        return new PlaceResult(target, false);
    }

    private PlaceResult StartFolder(string source, string target, Stack<Frame> stack, bool moving)
    {
        if (_batchHost is not null) return StartBatchFolder(source, target, stack, moving);
        List<string> names = ListNames(source);
        (UnixFileMode? mode, DateTime modified) = ReadFolderAttributes(source);
        if (moving && OperatingSystem.IsLinux())
        {
            if (!TryCreateFolder(source, target, ref mode, moving)) return TakenAgain;
        }
        else
        {
            CreateFilledFolder(target, mode);
        }

        stack.Push(new Frame(source, target, names, Created: true, Moving: moving, mode, modified, _errors.Count, _skipEvents));
        return new PlaceResult(target, false);
    }

    private string MergeInto(string source, string target, Stack<Frame> stack)
    {
        List<string> names = ListNames(source);
        stack.Push(new Frame(source, target, names, Created: false, Moving: Moving, Mode: null, Modified: null, _errors.Count, _skipEvents));
        return target;
    }

    /// <summary>
    /// Sets a created folder's mode and modified time once everything in it has been handled. A move then removes the source folder, but
    /// only when nothing in it failed or was skipped.
    /// </summary>
    private void FinishFolder(Frame frame)
    {
        bool clean = _errors.Count == frame.ErrorsAtStart && _skipEvents == frame.SkipsAtStart;
        if (Removing)
        {
            if (!clean)
            {
                return; // What is left holds whatever could not be deleted, and its error is recorded.
            }

            try
            {
                Directory.Delete(frame.Source, recursive: false);
                _progress.ItemDone();
            }
            catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
            {
                FailFrom(frame.Source, ex);
            }

            return;
        }

        if (frame.Created && !SetFolderAttributes(frame))
        {
            clean = false;
        }

        if (frame.Moving && clean)
        {
            RemoveMovedFolder(frame.Source);
        }
    }

    private bool SetFolderAttributes(Frame frame)
    {
        try
        {
            if (OperatingSystem.IsLinux() && frame.Mode is { } mode)
            {
                if (frame.Moving)
                {
                    FinishMovedFolder(frame.Source, frame.Target, mode);
                }
                else
                {
                    SetFolderMode(frame.Target, mode);
                }
            }

            if (frame.Modified is { } modified)
            {
                Directory.SetLastWriteTimeUtc(frame.Target, modified);
            }

            if (frame.Moving)
            {
                // The source goes next, so the new folder and its own entry must be on the disk.
                FlushFolder(frame.Target);
                FlushFolder(Path.GetDirectoryName(frame.Target)!);
            }

            return true;
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            Fail(frame.Target, $"Its mode or modified time could not be set: {ex.Message}");
            return false;
        }
    }

    private void RemoveMovedFolder(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: false);
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            Fail(folder, $"Its contents were moved, but the folder was not removed: {ex.Message}");
        }
    }

    /// <summary>Whether a conflict has been answered for all the rest, and if not, asks the host.</summary>
    private ConflictChoice Decide(FileConflict conflict)
    {
        ConflictChoice? stored = conflict.CanOverwrite
            ? _forAll
            : _forAllBlocked ?? (_forAll == ConflictChoice.Overwrite ? null : _forAll);
        if (stored is { } choice)
        {
            return choice;
        }

        ConflictAnswer answer = _host.Resolve(conflict);
        if (answer.ForAll && answer.Choice != ConflictChoice.Cancel)
        {
            if (conflict.CanOverwrite)
            {
                _forAll = answer.Choice;
            }
            else
            {
                _forAllBlocked = answer.Choice;
            }
        }

        return answer.Choice;
    }

    private static FileConflict Describe(string source, EntryKind kind, string target, EntryKind targetKind, bool folderInvolved, bool canOverwrite)
    {
        (long? sourceSize, DateTime? sourceModified) = DetailsOf(source, kind);
        (long? targetSize, DateTime? targetModified) = DetailsOf(target, targetKind);
        return new FileConflict(source, target, folderInvolved, canOverwrite, sourceSize, sourceModified, targetSize, targetModified)
            { TargetIsFolder = targetKind == EntryKind.Folder, SourceIsFolder = kind == EntryKind.Folder };
    }

    private static (long? Size, DateTime? Modified) DetailsOf(string path, EntryKind kind)
    {
        if (kind is EntryKind.Missing or EntryKind.Link)
        {
            return (null, null);
        }

        try
        {
            if (kind == EntryKind.Folder)
            {
                return (null, new DirectoryInfo(path).LastWriteTime);
            }

            var file = new FileInfo(path);
            return (file.Length, file.LastWriteTime);
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return (null, null);
        }
    }

    /// <summary>
    /// The first free name beside <paramref name="name"/> in <paramref name="folder"/>: "name (2).ext", "name (3).ext" and so on. The
    /// suffix goes before the extension of a file, and at the end of a folder's name and of a dot-file's name.
    /// </summary>
    private static string FreeName(string folder, string name, EntryKind kind)
    {
        int dot = name.LastIndexOf('.');
        bool split = kind != EntryKind.Folder && dot > 0;
        string stem = split ? name[..dot] : name;
        string extension = split ? name[dot..] : "";
        for (int number = 2; number <= MaxFreeNumber; number++)
        {
            string candidate = Path.Join(folder, $"{stem} ({number}){extension}");
            if (FileEntry.Kind(candidate) == EntryKind.Missing)
            {
                return candidate;
            }
        }

        throw new IOException($"No free name for '{name}' is left in '{folder}'.");
    }

    /// <summary>
    /// Whether the two paths name one item: the same path, the same path through linked parents, or the same file (a hard link). A link
    /// to the file counts, which is a conservative answer: overwriting then refuses.
    /// </summary>
    private static bool SameItem(string source, string target)
    {
        if (FileEntry.Same(source, target))
        {
            return true;
        }

        string physicalSource = Path.Join(PhysicalPath.Resolve(Path.GetDirectoryName(source)!), Path.GetFileName(source));
        string physicalTarget = Path.Join(PhysicalPath.Resolve(Path.GetDirectoryName(target)!), Path.GetFileName(target));
        if (FileEntry.Same(physicalSource, physicalTarget))
        {
            return true;
        }

        string? identity = FileIdentity.TryGet(source);
        return identity is not null && identity == FileIdentity.TryGet(target);
    }

    /// <summary>Whether the item is directly in the folder, judged through linked parents.</summary>
    private static bool InFolder(string item, string folder) =>
        FileEntry.Same(PhysicalPath.Resolve(Path.GetDirectoryName(item)!), PhysicalPath.Resolve(folder));

    private static List<string> ListNames(string folder)
    {
        List<string> names = FolderListing.Names(folder).ToList();
        names.Sort(StringComparer.Ordinal);
        return names;
    }

    /// <summary>
    /// Sets a created folder's permission bits. The setgid bit that it inherited from its parent stays: without it, what is created in the
    /// folder later would not get the shared group. Nothing is done when the bits are already right, and a file system that refuses
    /// chmod is left as it is.
    /// </summary>
    [SupportedOSPlatform("linux")]
    internal static void SetFolderMode(string folder, UnixFileMode permissions) =>
        UnixAttributes.TrySetMode(folder, permissions | (File.GetUnixFileMode(folder) & UnixFileMode.SetGroup));

    /// <summary>
    /// Creates a folder that is about to be filled. It is created with the source's bits and write access for its owner, so that it is
    /// never open to more users than the source is, and a read-only source folder can still receive its entries. A move on Linux
    /// creates it for its owner alone instead (see <see cref="PrepareMovedFolder"/>).
    /// </summary>
    private static void CreateFilledFolder(string folder, UnixFileMode? mode)
    {
        UnixOwnership.CreateDirectory(folder, mode is { } bits ? (bits & Permissions) | UserWritable : null);

        // The umask may have taken the owner's bits away.
        if (OperatingSystem.IsLinux() && (File.GetUnixFileMode(folder) & UserWritable) != UserWritable)
        {
            SetFolderMode(folder, UserWritable);
        }
    }

    private (UnixFileMode? Mode, DateTime Modified) ReadFolderAttributes(string folder)
    {
        UnixFileMode? mode = null;
        if (OperatingSystem.IsLinux())
        {
            mode = File.GetUnixFileMode(folder) & Permissions;
            if (Copying)
            {
                mode = UnixAttributes.GroupBitsWithoutAcl(folder, mode.Value);
            }
        }

        return (mode, new DirectoryInfo(folder).LastWriteTimeUtc);
    }

    /// <summary>Records one item's failure as "Cannot {verb} '{path}': {reason}". A full disk is recorded too, and then stops the job.</summary>
    private void FailFrom(string path, Exception ex)
    {
        if (IsDiskFull(ex))
        {
            Fail(path, $"Cannot {Verb} '{path}': {ex.Message} The disk is full, so the job stopped.");
            throw new DiskFullStop();
        }

        Fail(path, $"Cannot {Verb} '{path}': {ex.Message}");
    }

    private void Fail(string path, string message) => _errors.Add(new FileJobError(path, message));

    /// <summary>ENOSPC or EDQUOT on Unix, ERROR_DISK_FULL or ERROR_HANDLE_DISK_FULL on Windows.</summary>
    internal static bool IsDiskFull(Exception ex)
    {
        if (ex is not IOException io)
        {
            return false;
        }

        return OperatingSystem.IsWindows()
            ? (io.HResult & 0xFFFF) is 112 or 39
            : io.HResult is 28 or 122;
    }

    /// <summary>Raised when the disk fills. It ends the job at once, so that nothing else is written after a failed write.</summary>
    private sealed class DiskFullStop : Exception
    {
    }
}
