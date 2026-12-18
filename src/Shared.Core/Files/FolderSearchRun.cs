namespace Shared.Core;

/// <summary>
/// One search below a folder, from <see cref="FolderSearch.Start"/>. <see cref="Run"/> walks the whole source and keeps the best matches as it
/// goes; <see cref="Snapshot"/> reads what has been kept so far, from any thread, while the run goes on.
/// </summary>
/// <remarks>
/// <para>
/// The search keeps the best <see cref="FolderSearchOptions.MaxResults"/> matches in a bounded heap, with the worst of them at the top, so a match
/// that is better than the worst kept one replaces it. It keeps no more than that, however many entries match, and it does not stop at the limit:
/// a match found late can still be better than the ones found early, so the whole source is walked.
/// </para>
/// <para>
/// Each entry is matched by its own name, not by its path: every word must match the name of the file or folder, and a folder's name does not
/// count for the files below it. The positions of a result are indexes into its relative path, so they can be highlighted there.
/// </para>
/// <para>
/// The ranking is by score, highest first. A tie goes to a file before a folder, then to the folder that comes first, compared part by part
/// ignoring case, then to the shorter name, and then to the earlier one in ordinal order (see <c>CompareRank</c>). The order is therefore the same whatever
/// order the source gives the entries in.
/// </para>
/// <para>
/// A run can be run once. Its snapshots are taken under a lock that is held only while the results are copied, so a snapshot is never a
/// half-updated list.
/// </para>
/// </remarks>
public sealed class FolderSearchRun
{
    private static readonly IComparer<FolderSearchResult> Rank = Comparer<FolderSearchResult>.Create(CompareRank);

    private readonly string? _root;
    private readonly FuzzyQuery _query;
    private readonly int _maxResults;
    private readonly IReadOnlyList<string> _excluded;
    private readonly Func<FolderEntry, bool>? _filter;
    private readonly IFileCandidateSource _source;
    private readonly Func<FolderEntry, FolderEntry> _readDetails;

    // The kept matches, with the worst at the top (Rank puts the best highest, so the queue's minimum is the one to drop).
    private readonly PriorityQueue<FolderSearchResult, FolderSearchResult> _best = new(Rank);

    // The details read for the kept results, by full path. A snapshot replaces it with the details of what it keeps, so an evicted result drops out.
    private Dictionary<string, FolderEntry> _details = new(PathComparison.Comparer);
    private readonly Lock _gate = new();
    private long _candidates;
    private long _matched;
    private bool _finished;
    private int _started;

    internal FolderSearchRun(string? root, FuzzyQuery query, FolderSearchOptions options)
    {
        _root = root;
        _query = query;
        _maxResults = options.MaxResults;
        _excluded = options.ExcludedFolders;
        _filter = options.Filter;
        _source = options.Source ?? FolderWalk.Default;
        _readDetails = options.ReadDetails ?? FolderListing.WithDetails;
    }

    /// <summary>
    /// Walks the whole source and keeps the best matches. Nothing is read when the search is only started, so this is where the folder is read.
    /// Call <see cref="Snapshot"/> from another thread to show the results while this runs.
    /// </summary>
    /// <param name="cancellation">Checked before each candidate, so that a long search can be stopped.</param>
    /// <exception cref="InvalidOperationException">The run has already been run.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. The results kept so far remain readable, but are not final.</exception>
    public void Run(CancellationToken cancellation = default)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new InvalidOperationException("A search runs once. Start another search to search again.");
        }

        // A blank search, or a folder that cannot be given a full path, has nothing to walk.
        if (_root is null || _query.IsEmpty)
        {
            Finish();
            return;
        }

        foreach (FolderEntry entry in _source.Candidates(_root, _query, _excluded, cancellation))
        {
            cancellation.ThrowIfCancellationRequested();
            lock (_gate)
            {
                _candidates++;
            }

            // A source may give more than the folders it was asked for, so the exclusions are checked here as well.
            if (ExcludedFolders.IsBelow(entry.FullPath, _excluded))
            {
                continue;
            }

            // Only the entry's own name is matched, so every word must match that one name and a match cannot span folders. The positions
            // are then shifted to the relative path, which is what the result reports them against.
            string relative = Path.GetRelativePath(_root, entry.FullPath).Replace(Path.DirectorySeparatorChar, '/');
            int nameStart = relative.LastIndexOf('/') + 1;
            if (!FuzzyMatch.TryMatch(_query, relative.Substring(nameStart), 0, out FuzzyResult? match))
            {
                continue;
            }

            if (_filter is not null && !_filter(entry))
            {
                continue;
            }

            var positions = new List<int>(match.Positions.Count);
            foreach (int position in match.Positions)
            {
                positions.Add(position + nameStart);
            }

            Offer(new FolderSearchResult(entry, relative, match.Score, positions));
        }

        Finish();
    }

    /// <summary>
    /// Where the candidates came from, for the status (see <see cref="IFileCandidateSource.SourceNote"/>), or null. It is read after the candidates
    /// have been given, so it is null before the run has begun to read them.
    /// </summary>
    public string? SourceNote => _source.SourceNote;

    /// <summary>
    /// The results so far, best first, with the counts. It can be taken at any time, from any thread, and it is the final list once
    /// <see cref="FolderSearchSnapshot.Finished"/> is true.
    /// </summary>
    public FolderSearchSnapshot Snapshot()
    {
        lock (_gate)
        {
            var kept = new List<FolderSearchResult>(_best.Count);
            foreach ((FolderSearchResult result, _) in _best.UnorderedItems)
            {
                kept.Add(result);
            }

            kept.Sort((x, y) => Rank.Compare(y, x));

            // The details are read for the kept results only, and each once: a result read by an earlier snapshot is taken from the cache.
            // The cache is rebuilt from what is kept now, so a result that has been evicted leaves it.
            var details = new Dictionary<string, FolderEntry>(PathComparison.Comparer);
            var results = new List<FolderSearchResult>(kept.Count);
            foreach (FolderSearchResult result in kept)
            {
                string path = result.Entry.FullPath;
                if (!_details.TryGetValue(path, out FolderEntry? entry))
                {
                    entry = _readDetails(result.Entry);
                }

                details[path] = entry;
                results.Add(result with { Entry = entry });
            }

            _details = details;
            return new FolderSearchSnapshot(results, _candidates, _matched, _matched > _maxResults, _finished);
        }
    }

    private void Offer(FolderSearchResult result)
    {
        lock (_gate)
        {
            _matched++;
            if (_maxResults == 0)
            {
                return;
            }

            if (_best.Count < _maxResults)
            {
                _best.Enqueue(result, result);
            }
            else if (Rank.Compare(result, _best.Peek()) > 0)
            {
                _best.Dequeue();
                _best.Enqueue(result, result);
            }
        }
    }

    private void Finish()
    {
        lock (_gate)
        {
            _finished = true;
        }
    }

    // A higher result ranks higher. A better score ranks higher. With equal scores a file ranks above a folder, then the result whose folder comes first
    // ranks higher, folders being compared part by part and ignoring case, so that a folder comes before what is below it and "a/x" is never split by
    // "a.b/x". The folders are then compared ordinally, so that the order is total; then the shorter name, and the name ordinally. Spans keep it free of
    // allocations, as it runs for every candidate of the heap.
    private static int CompareRank(FolderSearchResult x, FolderSearchResult y)
    {
        int byScore = x.Score.CompareTo(y.Score);
        if (byScore != 0)
        {
            return byScore;
        }

        int byKind = y.Entry.IsFolder.CompareTo(x.Entry.IsFolder);
        if (byKind != 0)
        {
            return byKind;
        }

        ReadOnlySpan<char> xFolder = FolderOf(x.RelativePath);
        ReadOnlySpan<char> yFolder = FolderOf(y.RelativePath);
        int byFolder = CompareFolders(yFolder, xFolder);
        if (byFolder != 0)
        {
            return byFolder;
        }

        int byFolderText = yFolder.CompareTo(xFolder, StringComparison.Ordinal);
        if (byFolderText != 0)
        {
            return byFolderText;
        }

        ReadOnlySpan<char> xName = NameOf(x.RelativePath);
        ReadOnlySpan<char> yName = NameOf(y.RelativePath);
        int byLength = yName.Length.CompareTo(xName.Length);
        if (byLength != 0)
        {
            return byLength;
        }

        return yName.CompareTo(xName, StringComparison.Ordinal);
    }

    // The folder part of a relative path: everything before its last separator, which is empty for a file at the top.
    private static ReadOnlySpan<char> FolderOf(string relative)
    {
        int slash = relative.LastIndexOf('/');
        return slash < 0 ? [] : relative.AsSpan(0, slash);
    }

    // The name part of a relative path: what follows its last separator.
    private static ReadOnlySpan<char> NameOf(string relative) => relative.AsSpan(relative.LastIndexOf('/') + 1);

    // Compares two folders in order, part by part, ignoring case: the folder that ends first comes first, so a folder is before the folders below it.
    // Returns a negative number when x comes first.
    private static int CompareFolders(ReadOnlySpan<char> x, ReadOnlySpan<char> y)
    {
        while (true)
        {
            if (x.IsEmpty || y.IsEmpty)
            {
                return x.IsEmpty == y.IsEmpty ? 0 : x.IsEmpty ? -1 : 1;
            }

            int xSlash = x.IndexOf('/');
            int ySlash = y.IndexOf('/');
            int xEnd = xSlash < 0 ? x.Length : xSlash;
            int yEnd = ySlash < 0 ? y.Length : ySlash;
            int part = x[..xEnd].CompareTo(y[..yEnd], StringComparison.OrdinalIgnoreCase);
            if (part != 0)
            {
                return part;
            }

            x = x[Math.Min(x.Length, xEnd + 1)..];
            y = y[Math.Min(y.Length, yEnd + 1)..];
        }
    }
}
