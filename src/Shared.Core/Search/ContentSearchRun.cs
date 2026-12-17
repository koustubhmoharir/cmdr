using System.Runtime.ExceptionServices;

namespace Shared.Core;

/// <summary>
/// One content search below a folder, from <see cref="ContentSearch.Start"/>. <see cref="Run"/> walks the tree and searches its files;
/// <see cref="Snapshot"/> reads what has been found so far, from any thread, while the run goes on.
/// </summary>
/// <remarks>
/// <para>
/// Walk. Workers, one per thread of <see cref="ContentSearchOptions.Threads"/>, share a queue of folders. A worker takes a folder, lists it,
/// queues its subfolders and then searches its files one by one. A folder's ignore rules travel in its queue item: the rules of the parent
/// are entered when the worker lists the folder, because only the listing shows whether it holds a <c>.git</c> entry or a
/// <c>.gitignore</c>. An idle worker waits on the queue; it does not spin. The run ends when the queue is empty and no worker is busy.
/// </para>
/// <para>
/// Stopping. The caller's cancellation, the line limit and a timeout all cancel one internal token that every worker checks before each
/// folder, file and chunk. The caller's cancellation makes <see cref="Run"/> throw, and the results so far stay readable. A stop at the limit
/// or a timeout ends the run normally, with <see cref="ContentSearchSnapshot.Finished"/> set.
/// </para>
/// <para>
/// Merging. A file is searched without the lock, and its lines are merged under it, keeping no more than the lines still under the limit.
/// The file's search is given that remainder as its own limit. The lock is held only for a merge and for the copy in a snapshot, so a
/// snapshot never holds half of a file.
/// </para>
/// </remarks>
public sealed class ContentSearchRun
{
    private readonly string? _root;
    private readonly SearchPattern _pattern;
    private readonly ContentPrefilter _prefilter;
    private readonly GlobList _include;
    private readonly GlobList _exclude;
    private readonly IReadOnlyList<string> _excluded;
    private readonly bool _includeIgnored;
    private readonly GitEnvironment _git;
    private readonly ContentWalkIo _io;
    private readonly int _threads;
    private readonly int _maxLines;
    private readonly int _bufferSize;
    private readonly int _maxLineUnits;
    private readonly Action<string>? _beforeFile;
    private readonly Func<FolderEntry, FolderEntry> _readDetails;
    private readonly WorkQueue _queue = new();

    // Everything below is guarded by the gate.
    private readonly Lock _gate = new();
    private readonly List<ContentFileMatch> _files = new();
    private readonly Dictionary<string, FolderEntry> _details = new(PathComparison.Comparer);
    private long _filesSearched;
    private long _binaryFiles;
    private long _longLineFiles;
    private long _matchedLines;
    private bool _truncated;
    private bool _timedOut;
    private bool _finished;
    private Exception? _failure;
    private int _started;

    internal ContentSearchRun(
        string? root,
        SearchPattern pattern,
        ContentPrefilter prefilter,
        GlobList include,
        GlobList exclude,
        IReadOnlyList<string> excluded,
        bool includeIgnored,
        ContentSearchOptions options)
    {
        _root = root;
        _pattern = pattern;
        _prefilter = prefilter;
        _include = include;
        _exclude = exclude;
        _excluded = excluded;
        _includeIgnored = includeIgnored;
        _git = options.Git ?? GitEnvironment.Current;
        _threads = options.Threads;
        _maxLines = options.MaxLines;
        _bufferSize = options.BufferSize;
        _maxLineUnits = options.MaxLineUnits;
        _beforeFile = options.BeforeFile;
        _readDetails = options.ReadDetails ?? FolderListing.WithDetails;

        // The libc path needs a 64-bit Linux process, because its dirent layout is the 64-bit one. Everything else uses the managed APIs.
        _io = options.ManagedIo || !OperatingSystem.IsLinux() || !Environment.Is64BitProcess
            ? new ContentWalkManaged()
            : new ContentWalkLinux();
    }

    /// <summary>
    /// Walks the whole tree and searches its files. Nothing is read when the search is only started, so this is where the folder is read.
    /// Call <see cref="Snapshot"/> from another thread to show the results while this runs.
    /// </summary>
    /// <param name="cancellation">Stops every worker promptly. The results found so far remain readable.</param>
    /// <exception cref="InvalidOperationException">The run has already been run.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested before the run finished.</exception>
    public void Run(CancellationToken cancellation = default)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new InvalidOperationException("A search runs once. Start another search to search again.");
        }

        cancellation.ThrowIfCancellationRequested();

        // A folder that cannot be given a full path has nothing to walk.
        if (_root is null)
        {
            Finish();
            return;
        }

        IgnoreRules? rules = _includeIgnored ? null : IgnoreRules.ForFolder(_root, _git);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        using CancellationTokenRegistration wake = stop.Token.Register(_queue.WakeAll);

        _queue.Add(new WalkItem(_io.Root(_root), string.Empty, rules, EnterRules: false));
        var workers = new Task[_threads];
        for (int i = 0; i < workers.Length; i++)
        {
            workers[i] = Task.Factory.StartNew(() => Worker(stop), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        Task.WaitAll(workers);

        Exception? failure;
        lock (_gate)
        {
            failure = _failure;
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Throw(failure);
        }

        // A stop at the limit or a timeout is not cancellation; only the caller's own token makes the run throw.
        cancellation.ThrowIfCancellationRequested();
        Finish();
    }

    /// <summary>
    /// The results so far, from any thread and at any time. The files are sorted by their relative path, and their details are read for
    /// the files kept, once each. It is the final result once <see cref="ContentSearchSnapshot.Finished"/> is true.
    /// </summary>
    public ContentSearchSnapshot Snapshot()
    {
        var files = new List<ContentFileMatch>();
        long filesSearched;
        long binaryFiles;
        long longLineFiles;
        long matchedLines;
        bool truncated;
        bool timedOut;
        bool finished;
        lock (_gate)
        {
            files.AddRange(_files);
            filesSearched = _filesSearched;
            binaryFiles = _binaryFiles;
            longLineFiles = _longLineFiles;
            matchedLines = _matchedLines;
            truncated = _truncated;
            timedOut = _timedOut;
            finished = _finished;
        }

        files.Sort((x, y) => CompareRelativePaths(x.RelativePath, y.RelativePath));

        // The details are read outside the lock, for the files that have none cached yet. Two snapshots may read the same file's details,
        // which is harmless, and each is then cached.
        var entries = new FolderEntry?[files.Count];
        lock (_gate)
        {
            for (int i = 0; i < files.Count; i++)
            {
                if (_details.TryGetValue(files[i].Entry.FullPath, out FolderEntry? cached))
                {
                    entries[i] = cached;
                }
            }
        }

        var read = new List<FolderEntry>();
        for (int i = 0; i < files.Count; i++)
        {
            if (entries[i] is null)
            {
                FolderEntry entry = _readDetails(files[i].Entry);
                entries[i] = entry;
                read.Add(entry);
            }
        }

        if (read.Count > 0)
        {
            lock (_gate)
            {
                foreach (FolderEntry entry in read)
                {
                    _details[entry.FullPath] = entry;
                }
            }
        }

        var results = new List<ContentFileMatch>(files.Count);
        for (int i = 0; i < files.Count; i++)
        {
            results.Add(files[i] with { Entry = entries[i]! });
        }

        return new ContentSearchSnapshot(results, filesSearched, binaryFiles, longLineFiles, matchedLines, truncated, timedOut, finished);
    }

    /// <summary>One worker: it takes folders from the queue until the queue is empty and no worker is busy, or until the run is stopped.</summary>
    private void Worker(CancellationTokenSource stop)
    {
        while (true)
        {
            WalkItem? item = _queue.Take(stop.Token);
            if (item is null)
            {
                return;
            }

            try
            {
                Process(item, stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // The run was stopped by the caller, the limit or a timeout. The next Take returns nothing.
            }
            catch (Exception ex)
            {
                Fail(ex, stop);
            }
            finally
            {
                _queue.Complete();
            }
        }
    }

    /// <summary>Lists one folder, queues its subfolders, and then searches its files.</summary>
    private void Process(WalkItem item, CancellationTokenSource stop)
    {
        stop.Token.ThrowIfCancellationRequested();

        // An unreadable folder is skipped, and its files with it.
        List<ContentChild>? children = _io.List(item.Folder);
        if (children is null)
        {
            return;
        }

        bool hasGitEntry = false;
        bool hasGitIgnore = false;
        foreach (ContentChild child in children)
        {
            if (child.Kind == ContentKind.GitEntry)
            {
                hasGitEntry = true;
            }
            else if (child.Kind == ContentKind.File && child.Name == ".gitignore")
            {
                hasGitIgnore = true;
            }
        }

        IgnoreRules? rules = item.Rules;
        if (rules is not null && item.EnterRules)
        {
            rules = rules.Enter(item.Folder.FullPath, hasGitEntry, hasGitIgnore);
        }

        var folders = new List<WalkItem>();
        var files = new List<(ContentChild Child, string RelativePath)>();
        foreach (ContentChild child in children)
        {
            if (child.Kind == ContentKind.GitEntry)
            {
                continue;
            }

            string relative = JoinRelative(item.RelativePath, child.Name);
            if (child.Kind == ContentKind.Folder)
            {
                if (ExcludedFolders.IsExcluded(child.FullPath, _excluded)
                    || (rules is not null && rules.IsIgnored(child.FullPath, isFolder: true))
                    || _exclude.MatchesEntry(relative, isFolder: true))
                {
                    continue;
                }

                folders.Add(new WalkItem(child, relative, rules, EnterRules: true));
                continue;
            }

            if ((rules is not null && rules.IsIgnored(child.FullPath, isFolder: false))
                || _exclude.MatchesEntry(relative, isFolder: false)
                || (!_include.IsEmpty && !_include.IncludesFile(relative)))
            {
                continue;
            }

            files.Add((child, relative));
        }

        // The subfolders are queued before the files are searched, so that other workers can start on them meanwhile.
        _queue.Add(folders);
        foreach ((ContentChild child, string relative) in files)
        {
            stop.Token.ThrowIfCancellationRequested();
            SearchFile(child, relative, stop);
        }
    }

    /// <summary>Searches one file, with the lines left under the limit as its own limit, and merges what it found.</summary>
    private void SearchFile(ContentChild child, string relative, CancellationTokenSource stop)
    {
        _beforeFile?.Invoke(relative);
        ContentReader? reader = _io.Open(child);
        if (reader is null)
        {
            // A file that cannot be opened is skipped.
            return;
        }

        using (reader)
        {
            int remaining;
            lock (_gate)
            {
                remaining = (int)(_maxLines - _matchedLines);
            }

            ContentFileResult result = ContentFileSearch.SearchWithLineLimit(
                reader.Read,
                _pattern,
                _prefilter,
                remaining,
                _bufferSize,
                _maxLineUnits,
                stop.Token);
            Merge(child, relative, result, stop);
        }
    }

    /// <summary>
    /// Merges one file's result. A binary file only counts. Lines beyond the limit are dropped. The run stops when the limit is passed by a
    /// line that was found, or when the regex timed out.
    /// </summary>
    private void Merge(ContentChild child, string relative, ContentFileResult result, CancellationTokenSource stop)
    {
        bool stopRun;
        lock (_gate)
        {
            _filesSearched++;
            if (result.IsBinary)
            {
                _binaryFiles++;
                return;
            }

            if (result.StoppedAtLongLine)
            {
                _longLineFiles++;
            }

            long room = _maxLines - _matchedLines;
            int keep = (int)Math.Min(room, result.Lines.Count);
            if (keep > 0)
            {
                var entry = new FolderEntry(child.Name, child.FullPath, IsFolder: false, IsReparsePoint: false, Size: null, Modified: null);
                _files.Add(new ContentFileMatch(entry, relative, result.Lines.Take(keep).ToArray()));
                _matchedLines += keep;
            }

            // A line that matched beyond the limit, whether the file's search found it or the merge dropped it, means the results are truncated.
            if (keep < result.Lines.Count || result.StoppedAtMaxLines)
            {
                _truncated = true;
            }

            if (result.TimedOut)
            {
                _timedOut = true;
            }

            stopRun = _truncated || _timedOut;
        }

        if (stopRun)
        {
            stop.Cancel();
        }
    }

    /// <summary>Keeps the first unexpected failure, and stops the other workers so that the run ends.</summary>
    private void Fail(Exception ex, CancellationTokenSource stop)
    {
        lock (_gate)
        {
            _failure ??= ex;
        }

        stop.Cancel();
    }

    private void Finish()
    {
        lock (_gate)
        {
            _finished = true;
        }
    }

    /// <summary>The relative path of a child: the parent's path, a <c>/</c>, then the name. The root's relative path is empty.</summary>
    private static string JoinRelative(string parent, string name)
    {
        return parent.Length == 0 ? name : parent + "/" + name;
    }

    /// <summary>
    /// Orders relative paths name by name: each name compares without case, then in ordinal order, and a path whose names are a prefix of
    /// another's comes first. Two paths that differ only in case compare in ordinal order.
    /// </summary>
    private static int CompareRelativePaths(string x, string y)
    {
        string[] xs = x.Split('/');
        string[] ys = y.Split('/');
        int common = Math.Min(xs.Length, ys.Length);
        for (int i = 0; i < common; i++)
        {
            int byName = string.Compare(xs[i], ys[i], StringComparison.OrdinalIgnoreCase);
            if (byName != 0)
            {
                return byName;
            }
        }

        if (xs.Length != ys.Length)
        {
            return xs.Length.CompareTo(ys.Length);
        }

        return string.CompareOrdinal(x, y);
    }

    /// <summary>A folder waiting to be listed: the folder, its path relative to the search folder, its ignore rules, and whether a worker must enter them.</summary>
    /// <param name="Folder">The folder.</param>
    /// <param name="RelativePath">The folder's path relative to the search folder, empty for the root.</param>
    /// <param name="Rules">The rules in effect in the folder's parent, or in the root's own folder; null when ignored files are included.</param>
    /// <param name="EnterRules">True when the folder's own ignore files must be entered when it is listed. The root's are read already.</param>
    private sealed record WalkItem(ContentChild Folder, string RelativePath, IgnoreRules? Rules, bool EnterRules);

    /// <summary>
    /// The folders waiting to be listed, and how many workers are busy with one. A worker waits until a folder is queued, or until the queue is
    /// empty and nobody is busy, which ends the walk.
    /// </summary>
    private sealed class WorkQueue
    {
        private readonly object _sync = new();
        private readonly Queue<WalkItem> _items = new();
        private int _busy;

        /// <summary>Queues folders, and wakes the workers waiting for them.</summary>
        public void Add(WalkItem item)
        {
            lock (_sync)
            {
                _items.Enqueue(item);
                Monitor.PulseAll(_sync);
            }
        }

        /// <summary>Queues folders, and wakes the workers waiting for them. Nothing is queued for an empty list.</summary>
        public void Add(List<WalkItem> items)
        {
            if (items.Count == 0)
            {
                return;
            }

            lock (_sync)
            {
                foreach (WalkItem item in items)
                {
                    _items.Enqueue(item);
                }

                Monitor.PulseAll(_sync);
            }
        }

        /// <summary>
        /// The next folder, which the caller is then busy with. Waits while the queue is empty and another worker is busy. Returns null when the run
        /// is stopped, or when the walk is done.
        /// </summary>
        public WalkItem? Take(CancellationToken stop)
        {
            lock (_sync)
            {
                while (true)
                {
                    if (stop.IsCancellationRequested)
                    {
                        return null;
                    }

                    if (_items.Count > 0)
                    {
                        _busy++;
                        return _items.Dequeue();
                    }

                    if (_busy == 0)
                    {
                        Monitor.PulseAll(_sync);
                        return null;
                    }

                    Monitor.Wait(_sync);
                }
            }
        }

        /// <summary>Marks the folder that the caller took as done. The last one done ends the walk for the workers that wait.</summary>
        public void Complete()
        {
            lock (_sync)
            {
                _busy--;
                if (_busy == 0 && _items.Count == 0)
                {
                    Monitor.PulseAll(_sync);
                }
            }
        }

        /// <summary>Wakes every waiting worker, so that a stopped run is seen at once.</summary>
        public void WakeAll()
        {
            lock (_sync)
            {
                Monitor.PulseAll(_sync);
            }
        }
    }
}
