namespace Shared.Core;

internal sealed partial class FileJobRun
{
    private const int BatchAtFdcwd = -100;
    private const int BatchNoFollow = 0x100;
    private const uint BatchStatxInode = 0x100;
    private const uint BatchStatxBirthTime = 0x800;
    private const uint BatchStatxIdentity = 0x1 | BatchStatxInode | BatchStatxBirthTime;
    private readonly List<(string From, string To)> _renamed = [];
    private sealed class BatchTop(string source)
    {
        public string Source { get; } = source;
        public bool Started { get; set; }
        public bool Finished { get; set; }
        public bool Skipped { get; set; }
        public bool Error { get; set; }
        public int Pending { get; set; }
    }

    private sealed record BatchItem(BatchTop Top, FileConflict Conflict, string? SourceIdentity, string? TargetIdentity, bool TopLevel);
    private sealed record BatchAnswer(BatchItem Item, ConflictDecision Decision);
    private readonly List<BatchItem> _batchPending = [];
    private readonly List<(BatchTop Top, string Source, string? Identity)> _batchFolders = [];
    private readonly List<(BatchTop Top, Frame Frame, string? Identity)> _batchCreatedFolders = [];
    private readonly HashSet<string> _overwriteTrees = new(PathComparison.Comparer);
    private readonly HashSet<string> _mergeTrees = new(PathComparison.Comparer);
    private readonly HashSet<string> _newTrees = new(PathComparison.Comparer);
    private readonly HashSet<string> _skippedSources = new(PathComparison.Comparer);
    private readonly HashSet<string> _reservedTargets = new(PathComparison.Comparer);
    private readonly Dictionary<string, BatchAnswer> _batchAnswers = new(PathComparison.Comparer);
    private readonly List<BatchTop> _batchTops = [];
    private IReadOnlyList<string> _batchReserved = [];
    private IConflictBatchHost _batchHost = null!;
    private bool _batchFinished;
    private BatchTop _batchCurrent = null!;
    private int _batchSourceCount;

    private void ExecuteBatch(List<string> sources, IConflictBatchHost host)
    {
        _batchHost = host;
        _batchSourceCount = sources.Count;
        bool rename = _request.RenameTo is not null;
        if (rename && (!Moving || sources.Count != 1 || !ValidLeaf(_request.RenameTo!) || !InFolder(sources[0], _destination)))
        {
            Fail(_request.RenameTo!, "A rename needs one source, a valid name, and its current parent folder as destination.");
            return;
        }

        var initial = new List<BatchItem>();
        foreach (string source in sources)
        {
            _cancel.ThrowIfCancellationRequested();
            var top = new BatchTop(source);
            _batchTops.Add(top);
            try
            {
                EntryKind kind = FileEntry.Kind(source);
                if (kind == EntryKind.Missing || (Copying && kind == EntryKind.Special))
                {
                    Fail(source, $"Cannot {Verb} '{source}': the source is missing or unsupported.");
                    top.Error = true;
                    continue;
                }
                string? refusal = Moving ? _host.Guard("move", source) : null;
                if (refusal is not null) { Fail(source, refusal); top.Error = true; continue; }
                if (!CheckTopLevel(source, kind, _destination)) { top.Error = true; continue; }
                string target = Path.Join(_destination, rename ? _request.RenameTo! : Path.GetFileName(source));
                if (rename && FileEntry.Same(source, target))
                {
                    Fail(source, $"Cannot rename '{source}' to the same name."); top.Error = true; continue;
                }
                bool duplicate = !_reservedTargets.Add(target);
                EntryKind targetKind = FileEntry.Kind(target);
                if (Copying && InFolder(source, _destination) && !duplicate) continue;
                if (targetKind != EntryKind.Missing || duplicate)
                    initial.Add(MakeBatchItem(top, source, kind, target, targetKind, topLevel: true, duplicate));
            }
            catch (Exception ex) when (FolderListing.IsExpectedFailure(ex)) { FailFrom(source, ex); top.Error = true; }
        }
        _batchReserved = _reservedTargets.ToArray();
        bool hasInitialConflicts = initial.Count != 0;
        // Resolve the entire immediate set before creating a destination or transferring any item.
        while (initial.Count != 0)
        {
            ConflictResolution answer = AskBatch(initial, pending: false);
            if (answer.Cancel) throw new OperationCanceledException(_cancel);
            var remaining = new List<BatchItem>();
            foreach (BatchItem item in initial)
            {
                if (answer.Decisions.TryGetValue(item.Conflict.Source, out ConflictDecision? decision)) _batchAnswers[item.Conflict.Source] = new(item, decision);
                else remaining.Add(item);
            }
            initial = remaining;
        }
        if (_request.CreateDestination && !Directory.Exists(_destination) && !CreateDestination(sources)) return;
        if (!hasInitialConflicts) Scan(sources);
        foreach (BatchTop top in _batchTops)
        {
            _cancel.ThrowIfCancellationRequested();
            if (top.Error) continue;
            top.Started = true;
            _batchCurrent = top;
            RunBatchWork(() =>
            {
                if (Moving && _host.Guard("move", top.Source) is { } refusal) { Fail(top.Source, refusal); return; }
                var stack = new Stack<Frame>();
                string target = Path.Join(_destination, rename ? _request.RenameTo! : Path.GetFileName(top.Source));
                string? placed = BatchPlace(top.Source, target, stack, topLevel: true);
                if (placed is not null) _created.Add(placed);
                DrainBatch(stack);
            });
        }
        while (_batchPending.Count != 0)
        {
            _cancel.ThrowIfCancellationRequested();
            ConflictResolution answer = AskBatch(_batchPending, pending: true);
            if (answer.Cancel) throw new OperationCanceledException(_cancel);
            BatchItem[] offered = _batchPending.ToArray();
            _batchPending.Clear();
            foreach (BatchItem item in offered)
            {
                if (!answer.Decisions.TryGetValue(item.Conflict.Source, out ConflictDecision? decision)) { _batchPending.Add(item); continue; }
                item.Top.Pending--;
                _batchCurrent = item.Top;
                _batchAnswers[item.Conflict.Source] = new(item, decision);
                RunBatchWork(() =>
                {
                    var stack = new Stack<Frame>();
                    string? placed = BatchPlace(item.Conflict.Source, item.Conflict.Target, stack, item.TopLevel);
                    if (item.TopLevel && placed is not null) _created.Add(placed);
                    DrainBatch(stack);
                });
            }
        }
        FinishBatch();
    }

    private void RunBatchWork(Action work)
    {
        int errors = _errors.Count, skips = _skipEvents;
        _batchCurrent.Finished = false;
        try { work(); _batchCurrent.Finished = true; }
        finally
        {
            _batchCurrent.Error |= _errors.Count != errors;
            _batchCurrent.Skipped |= _skipEvents != skips;
        }
    }

    private void FinishBatch()
    {
        _batchFinished = true;
        // Keep new folders writable until deferred children have been handled.
        foreach (var (top, frame, identity) in _batchCreatedFolders.AsEnumerable().Reverse())
        {
            _batchCurrent = top;
            try
            {
                if (identity is null || !BatchTargetParentSafe(frame.Target) || BatchIdentity(frame.Target) != identity || FileEntry.Kind(frame.Target) != EntryKind.Folder)
                { Fail(frame.Target, "The created folder changed before its attributes could be restored."); top.Error = true; }
                else if (!SetFolderAttributes(frame)) top.Error = true;
            }
            catch (Exception ex) when (FolderListing.IsExpectedFailure(ex)) { FailFrom(frame.Target, ex); top.Error = true; }
        }
        // Children were queued before their parents. Never remove a folder while that top-level source has unresolved work.
        foreach (var (top, source, identity) in _batchFolders)
        {
            if (!top.Finished || top.Error || top.Pending != 0) continue;
            _batchCurrent = top;
            if (!BatchSourceParentSafe(source)) { Fail(source, "The source folder changed or contains a symbolic link."); top.Error = true; continue; }
            if (identity is null || !Directory.Exists(source) || BatchIdentity(source) != identity ||
                _skippedSources.Contains(source)) continue;
            try { Directory.Delete(source, recursive: false); }
            catch (Exception ex) when (FolderListing.IsExpectedFailure(ex)) { FailFrom(source, ex); top.Error = true; }
        }
        foreach (BatchTop top in _batchTops)
        {
            if (!top.Started || !top.Finished || top.Pending != 0 || top.Error) continue;
            if (top.Skipped) _skipped++;
            else
            {
                _done++;
                if (_request.RenameTo is not null && Moving && !_renamed.Any(x => FileEntry.Same(x.From, top.Source)))
                    _renamed.Add((top.Source, Path.Join(_destination, _request.RenameTo)));
            }
        }
    }

    private ConflictResolution AskBatch(IReadOnlyList<BatchItem> items, bool pending) => _batchHost.ResolveBatch(
        new ConflictBatch(_request.Kind, _destination, items.Select(x => x.Conflict).ToArray(), _batchSourceCount,
            pending, _batchReserved, _batchTops.Count(x => x.Started && x.Finished && !x.Error && !x.Skipped && x.Pending == 0), _errors.Count, _request.RenameTo is not null));

    private BatchItem MakeBatchItem(BatchTop top, string source, EntryKind kind, string target, EntryKind targetKind, bool topLevel, bool incoming = false)
    {
        bool same = targetKind != EntryKind.Missing && SameItem(source, target);
        bool folders = kind == EntryKind.Folder || targetKind == EntryKind.Folder;
        bool allowed = targetKind != EntryKind.Missing && !incoming && !same && _host.Guard("overwrite", target) is null;
        bool canOverwrite = !folders && allowed;
        FileConflict conflict = Describe(source, kind, target, targetKind, folders, canOverwrite) with
        {
            IncomingCollision = incoming,
            CanRenameExisting = allowed,
        };
        return new(top, conflict, BatchIdentity(source), targetKind == EntryKind.Missing ? null : BatchIdentity(target), topLevel);
    }

    private void QueueBatch(string source, EntryKind kind, string target, EntryKind targetKind, bool topLevel)
    {
        BatchItem item = MakeBatchItem(_batchCurrent, source, kind, target, targetKind, topLevel);
        _batchPending.Add(item);
        _batchCurrent.Pending++;
    }

    private void DrainBatch(Stack<Frame> stack)
    {
        while (stack.Count != 0)
        {
            _cancel.ThrowIfCancellationRequested();
            Frame frame = stack.Peek();
            if (frame.Next < frame.Names.Count)
            {
                string name = frame.Names[frame.Next++];
                BatchPlace(Path.Join(frame.Source, name), Path.Join(frame.Target, name), stack, topLevel: false);
                continue;
            }
            stack.Pop();
            if (frame.Moving) _batchFolders.Add((_batchCurrent, frame.Source, BatchIdentity(frame.Source)));
        }
    }

    private PlaceResult StartBatchFolder(string source, string target, Stack<Frame> stack, bool moving)
    {
        List<string> names = ListNames(source);
        (UnixFileMode? mode, DateTime modified) = ReadFolderAttributes(source);
        string temp = Path.Join(Path.GetDirectoryName(target)!, ".termex-" + Guid.NewGuid().ToString("N") + ".tmp");
        UnixOwnership.CreateDirectory(temp);
        try
        {
            if (OperatingSystem.IsLinux()) File.SetUnixFileMode(temp, UserWritable);
            RenameOutcome outcome = TryRename(temp, target, replace: false);
            if (outcome == RenameOutcome.Taken) return TakenAgain;
            if (outcome != RenameOutcome.Renamed) throw new IOException("The temporary folder could not be put in place.");
            _newTrees.Add(source);
            var frame = new Frame(source, target, names, Created: true, Moving: moving, mode, modified, _errors.Count, _skipEvents);
            // Retain only the metadata needed at completion, not every filename in the tree.
            _batchCreatedFolders.Add((_batchCurrent, frame with { Names = [] }, BatchIdentity(target)));
            stack.Push(frame);
            return new PlaceResult(target, false);
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: false);
        }
    }

    private string? BatchPlace(string source, string target, Stack<Frame> stack, bool topLevel)
    {
        _cancel.ThrowIfCancellationRequested();
        _progress.SetCurrent(source);
        EntryKind kind = EntryKind.Missing;
        int pendingBefore = _batchCurrent.Pending;
        try
        {
            if (!BatchSourceParentSafe(source)) { Fail(source, "The source folder changed or contains a symbolic link."); return null; }
            kind = FileEntry.Kind(source);
            if (!BatchTargetParentSafe(target)) { Fail(target, "The destination folder changed or contains a symbolic link."); return null; }
            if (kind == EntryKind.Missing) { Fail(source, $"Cannot {Verb} '{source}' because it does not exist."); return null; }
            if (Copying && kind == EntryKind.Special) { Fail(source, $"Cannot copy '{source}' because it is a FIFO, socket or device."); return null; }
            EntryKind targetKind = FileEntry.Kind(target);
            _batchAnswers.Remove(source, out BatchAnswer? answer);
            if (answer is not null)
            {
                BatchItem reviewed = answer.Item;
                if (answer.Decision.Action == ConflictAction.Skip) { _skipEvents++; MarkBatchSkipped(source); return null; }
                if (Moving)
                {
                    string? refusal = _host.Guard("move", _batchCurrent.Source);
                    if (refusal is not null) { Fail(_batchCurrent.Source, refusal); return null; }
                }
                if (reviewed.Conflict.IncomingCollision && answer.Decision.Action is ConflictAction.Overwrite or ConflictAction.RenameExisting or ConflictAction.Merge)
                { Fail(source, "An incoming collision cannot overwrite or rename the other incoming item."); return null; }
                BatchItem current = MakeBatchItem(_batchCurrent, source, kind, target, targetKind, topLevel);
                bool incomingRename = answer.Decision.Action == ConflictAction.RenameNew && (reviewed.Conflict.IncomingCollision || targetKind == EntryKind.Missing);
                if (reviewed.Conflict.SourceSize != current.Conflict.SourceSize || reviewed.Conflict.SourceModified != current.Conflict.SourceModified ||
                    reviewed.Conflict.SourceIsFolder != current.Conflict.SourceIsFolder || reviewed.SourceIdentity != current.SourceIdentity ||
                    (!incomingRename && (reviewed.Conflict.TargetSize != current.Conflict.TargetSize || reviewed.Conflict.TargetModified != current.Conflict.TargetModified ||
                    reviewed.Conflict.TargetIsFolder != current.Conflict.TargetIsFolder || reviewed.TargetIdentity != current.TargetIdentity || reviewed.Conflict.CanOverwrite != current.Conflict.CanOverwrite)))
                {
                    QueueBatch(source, kind, target, targetKind, topLevel);
                    return null;
                }
                return ApplyBatchDecision(source, kind, target, targetKind, stack, topLevel, answer.Decision);
            }

            if (targetKind == EntryKind.Missing) return PlaceBatchNew(source, kind, target, stack, topLevel);
            if (Copying && topLevel && InFolder(source, Path.GetDirectoryName(target)!))
                return PlaceBatchNew(source, kind, FreeName(Path.GetDirectoryName(target)!, Path.GetFileName(source), kind), stack, topLevel);
            if (!topLevel && kind == EntryKind.Folder && targetKind == EntryKind.Folder && !SameItem(source, target) &&
                BatchMergeAllowed(source))
                return MergeInto(source, target, stack);
            if (!topLevel && kind != EntryKind.Folder && targetKind != EntryKind.Folder &&
                BatchMergeAllowed(source, requireOverwrite: true) && !SameItem(source, target))
            {
                string? refusal = _host.Guard("overwrite", target);
                if (refusal is not null) { Fail(target, refusal); return null; }
                PlaceResult replaced = PlaceOver(source, kind, target, stack);
                if (replaced.Taken) { QueueBatch(source, kind, target, FileEntry.Kind(target), topLevel); return null; }
                return replaced.Path;
            }
            QueueBatch(source, kind, target, targetKind, topLevel);
            return null;
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex)) { FailFrom(source, ex); return null; }
        finally
        {
            if (_batchCurrent.Pending == pendingBefore && kind is (EntryKind.File or EntryKind.Link or EntryKind.Special)) _progress.ItemDone();
        }
    }

    private string? PlaceBatchNew(string source, EntryKind kind, string target, Stack<Frame> stack, bool topLevel)
    {
        PlaceResult result = PlaceNew(source, kind, target, stack);
        if (result.Taken)
        {
            QueueBatch(source, kind, target, FileEntry.Kind(target), topLevel);
            return null;
        }
        if (result.Path is not null && topLevel && _request.RenameTo is not null && Moving)
            _renamed.Add((source, result.Path));
        return result.Path;
    }

    private string? ApplyBatchDecision(string source, EntryKind kind, string target, EntryKind targetKind, Stack<Frame> stack, bool topLevel, ConflictDecision decision)
    {
        if (decision.Action == ConflictAction.Merge)
        {
            if (kind != EntryKind.Folder || targetKind != EntryKind.Folder || SameItem(source, target))
            { Fail(source, $"Cannot merge '{source}' into '{target}'."); return null; }
            if (decision.OverwriteChildren) _overwriteTrees.Add(source);
            _mergeTrees.Add(source);
            return MergeInto(source, target, stack);
        }
        if (decision.Action == ConflictAction.Overwrite)
        {
            if (targetKind == EntryKind.Missing) return PlaceBatchNew(source, kind, target, stack, topLevel);
            if (kind == EntryKind.Folder || targetKind == EntryKind.Folder || SameItem(source, target))
            { Fail(source, $"'{target}' cannot be overwritten."); return null; }
            string? refusal = _host.Guard("overwrite", target);
            if (refusal is not null) { Fail(target, refusal); return null; }
            PlaceResult replaced = PlaceOver(source, kind, target, stack);
            if (replaced.Taken) { QueueBatch(source, kind, target, FileEntry.Kind(target), topLevel); return null; }
            string? placed = replaced.Path;
            if (placed is not null && topLevel && _request.RenameTo is not null && Moving) _renamed.Add((source, placed));
            return placed;
        }
        if (decision.Action is ConflictAction.RenameNew or ConflictAction.RenameExisting)
        {
            if (decision.Name is null || !ValidLeaf(decision.Name)) { Fail(source, "The chosen name is not a valid file name."); return null; }
            string alternate = Path.Join(Path.GetDirectoryName(target)!, decision.Name);
            if (FileEntry.Same(alternate, target) || FileEntry.Kind(alternate) != EntryKind.Missing || _reservedTargets.Contains(alternate))
            { QueueBatch(source, kind, target, targetKind, topLevel); return null; }
            if (decision.Action == ConflictAction.RenameNew)
            {
                PlaceResult result = PlaceNew(source, kind, alternate, stack);
                if (result.Taken) { QueueBatch(source, kind, target, FileEntry.Kind(target), topLevel); return null; }
                if (result.Path is not null && Moving) _renamed.Add((source, result.Path));
                return result.Path;
            }
            if (targetKind == EntryKind.Missing || SameItem(source, target)) { QueueBatch(source, kind, target, targetKind, topLevel); return null; }
            string? refusal = _host.Guard("overwrite", target);
            if (refusal is not null) { Fail(target, refusal); return null; }
            RenameOutcome moved = TryRename(target, alternate, replace: false);
            if (moved != RenameOutcome.Renamed) { QueueBatch(source, kind, target, targetKind, topLevel); return null; }
            _renamed.Add((target, alternate));
            try
            {
                string? result = PlaceBatchNew(source, kind, target, stack, topLevel);
                if (result is null) RestoreBatchRename(target, alternate);
                return result;
            }
            catch
            {
                RestoreBatchRename(target, alternate);
                throw;
            }
        }
        Fail(source, "The conflict decision is not valid.");
        return null;
    }

    // The closest explicit merge controls its subtree, including a retry inside a newly created folder.
    private bool BatchMergeAllowed(string path, bool requireOverwrite = false)
    {
        for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            if (_mergeTrees.Contains(current)) return !requireOverwrite || _overwriteTrees.Contains(current);
            if (_newTrees.Contains(current)) return false;
        }
        return false;
    }

    private void MarkBatchSkipped(string source)
    {
        for (string? current = source; current is not null && FileEntry.IsInside(current, _batchCurrent.Source); current = Path.GetDirectoryName(current))
            _skippedSources.Add(current);
    }

    private bool BatchSourceParentSafe(string source)
    {
        string root = _batchCurrent.Source;
        if (FileEntry.Same(root, source)) return true;
        if (!FileEntry.IsInside(source, root) || FileEntry.Kind(root) != EntryKind.Folder) return false;
        string current = root;
        string parent = Path.GetDirectoryName(source)!;
        string relative = Path.GetRelativePath(root, parent);
        if (relative == ".") return true;
        foreach (string part in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            current = Path.Join(current, part);
            if (FileEntry.Kind(current) != EntryKind.Folder) return false;
        }
        return true;
    }

    private bool BatchTargetParentSafe(string target)
    {
        string parent = Path.GetDirectoryName(target)!;
        if (!FileEntry.Same(PhysicalPath.Resolve(_destination), _destinationPhysical) || !FileEntry.IsInside(parent, _destination)) return false;
        string relative = Path.GetRelativePath(_destination, parent);
        string current = _destination;
        if (relative == ".") return Directory.Exists(current);
        foreach (string part in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            current = Path.Join(current, part);
            if (FileEntry.Kind(current) != EntryKind.Folder) return false;
        }
        return true;
    }

    private void RestoreBatchRename(string original, string alternate)
    {
        try
        {
            if (FileEntry.Kind(original) == EntryKind.Missing && TryRename(alternate, original, replace: false) == RenameOutcome.Renamed)
            {
                _renamed.Remove((original, alternate));
                return;
            }
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            Fail(alternate, $"The existing entry remains at '{alternate}'; it could not be restored to '{original}': {ex.Message}");
            return;
        }
        Fail(alternate, $"The existing entry remains at '{alternate}'; its original name '{original}' could not be restored.");
    }

    private static string? BatchIdentity(string path)
    {
        if (OperatingSystem.IsLinux())
        {
            try
            {
                if (LinuxNative.Statx(BatchAtFdcwd, path, BatchNoFollow, BatchStatxIdentity, out LinuxNative.StatxBuffer stat) != 0 || (stat.Mask & BatchStatxInode) == 0) return null;
                return $"{stat.DevMajor}:{stat.DevMinor}:{stat.Ino}:{((stat.Mask & BatchStatxBirthTime) != 0 ? stat.BtimeSec : 0)}:{((stat.Mask & BatchStatxBirthTime) != 0 ? stat.BtimeNsec : 0)}";
            }
            catch (EntryPointNotFoundException) { return null; }
        }
        EntryKind kind = FileEntry.Kind(path);
        if (kind == EntryKind.Link)
        {
            var info = new FileInfo(path);
            return $"link:{info.CreationTimeUtc.Ticks}:{info.LinkTarget}";
        }
        return FileIdentity.TryGet(path) ?? (kind == EntryKind.Folder ? new DirectoryInfo(path).CreationTimeUtc.Ticks.ToString() : null);
    }

    private static bool ValidLeaf(string name) => FileOperations.CheckName(name) is null;
}
