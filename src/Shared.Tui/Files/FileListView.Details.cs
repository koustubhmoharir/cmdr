using Shared.Core;

namespace Shared.Tui.Files;

/// <summary>
/// The platform details of the entries, read after they are shown. The rows appear first without details. Then the missing details are read on
/// the thread pool, one entry after another in the order they were shown, and the results reach the UI thread in batches, so the list is not
/// redrawn for every entry.
/// </summary>
/// <remarks>
/// A new listing or search starts a new generation: the reads of the old one stop, and what they produce is dropped. A batch applies by path to the
/// entries shown now, so it moves neither the cursor, the scroll, the marks nor the sort. Only the UI thread changes the generation.
/// </remarks>
public sealed partial class FileListView
{
    // How often the results of the reads are published while they run. The last results are published when the reads end.
    private static readonly TimeSpan DetailsPublishInterval = TimeSpan.FromMilliseconds(100);

    // The reader given to the list, or null when the list shows no details. The queue, the running flag and the
    // paths that are queued, or read and not yet applied, are guarded by _detailGate.
    private readonly Func<FolderEntry, FileDetails>? _readDetails;
    private readonly object _detailGate = new();
    private readonly Queue<FolderEntry> _detailQueue = new();
    private readonly HashSet<string> _queuedDetails = new(PathComparison.Comparer);
    private int _detailGeneration;
    private bool _detailRunning;

    // Queues the entries shown that have no details, and starts the reads when none are running. Called whenever the entries shown are put in place.
    // With again, the entries that have details are read again too, after a refresh, also those under a collapsed row, which can be marked.
    private void QueueDetails(bool again = false)
    {
        if (_readDetails is null || _disposed)
        {
            return;
        }

        int generation;
        lock (_detailGate)
        {
            // The reads of before a refresh are dropped, as what they read may be old by now.
            if (again)
            {
                EndDetailGeneration();
            }

            // A header with no folder has no entry, so it has no details to read.
            foreach (FolderEntry entry in (again ? _listed.Select(row => row.Entry) : _entries).OfType<FolderEntry>())
            {
                if ((again || entry.Details is null) && _queuedDetails.Add(entry.FullPath))
                {
                    _detailQueue.Enqueue(entry);
                }
            }

            if (_detailQueue.Count == 0 || _detailRunning)
            {
                return;
            }

            _detailRunning = true;
            generation = _detailGeneration;
        }

        Task.Run(() => ReadDetails(generation));
    }

    // Ends the reads and drops the queue. A read that is running ends at its next entry, and its results are dropped when they arrive.
    private void StopDetails()
    {
        lock (_detailGate)
        {
            EndDetailGeneration();
        }
    }

    // The caller holds the gate.
    private void EndDetailGeneration()
    {
        _detailGeneration++;
        _detailQueue.Clear();
        _queuedDetails.Clear();
        _detailRunning = false;
    }

    // The worker on the thread pool: reads the queued entries of its generation, and publishes the results in batches and then the rest. A
    // generation that has ended publishes what it has, which the UI thread drops.
    private void ReadDetails(int generation)
    {
        var gate = new Lock();
        var pending = new List<(string Path, FileDetails Details)>();
        void Publish()
        {
            lock (gate)
            {
                if (pending.Count == 0)
                {
                    return;
                }

                (string Path, FileDetails Details)[] batch = [.. pending];
                pending.Clear();
                _post(() => ApplyDetails(generation, batch));
            }
        }

        using Timer timer = new(_ => Publish(), null, DetailsPublishInterval, DetailsPublishInterval);
        while (NextDetailEntry(generation) is { } entry)
        {
            FileDetails details = ReadOne(entry);
            lock (gate)
            {
                pending.Add((entry.FullPath, details));
            }
        }

        Publish();
    }

    // The next entry to read, or null when the queue is empty or the generation has ended. The running flag is cleared only by the generation
    // that owns it, so an ended generation does not clear the flag of the one that replaced it.
    private FolderEntry? NextDetailEntry(int generation)
    {
        lock (_detailGate)
        {
            if (generation != _detailGeneration)
            {
                return null;
            }

            if (_detailQueue.Count == 0)
            {
                _detailRunning = false;
                return null;
            }

            return _detailQueue.Dequeue();
        }
    }

    // A reader that throws leaves that entry without details, so the reads of the others go on.
    private FileDetails ReadOne(FolderEntry entry)
    {
        try
        {
            return _readDetails!(entry);
        }
        catch (Exception)
        {
            return new FileDetails(null, null, null);
        }
    }

    // Puts a batch of details into the entries, by path, on the UI thread. A batch of a generation that has ended, or after the view is disposed,
    // is dropped. The entries keep their order, so the cursor, the scroll, the marks and the sort stay as they are.
    private void ApplyDetails(int generation, (string Path, FileDetails Details)[] batch)
    {
        bool current;
        lock (_detailGate)
        {
            current = generation == _detailGeneration;
            if (current)
            {
                // Only now, so that rows published between the read and this do not queue the entry again.
                _queuedDetails.ExceptWith(batch.Select(item => item.Path));
            }
        }

        if (_disposed || !current)
        {
            return;
        }

        var byPath = new Dictionary<string, FileDetails>(batch.Length, PathComparison.Comparer);
        foreach ((string path, FileDetails details) in batch)
        {
            byPath[path] = details;
        }

        var raw = new FolderEntry[_raw.Count];
        for (int i = 0; i < raw.Length; i++)
        {
            FolderEntry entry = _raw[i];
            raw[i] = byPath.TryGetValue(entry.FullPath, out FileDetails? details) ? entry with { Details = details } : entry;
        }

        _raw = raw;
        _results = [.. _results.Select(result => byPath.TryGetValue(result.Entry.FullPath, out FileDetails? details)
            ? result with { Entry = result.Entry with { Details = details } }
            : result)];
        _listed = [.. _listed.Select(row => row.Entry is { } entry && byPath.TryGetValue(entry.FullPath, out FileDetails? details)
            ? row with { Entry = entry with { Details = details } }
            : row)];
        ShowRows();
        Measure();
        Notify();
    }

    // The results of a search that is published again keep the details they had, by path, as the entries do.
    private void CarryDetails(FolderSearchResult[] results)
    {
        Dictionary<string, FileDetails>? known = null;
        for (int i = 0; i < results.Length; i++)
        {
            if (results[i].Entry.Details is not null)
            {
                continue;
            }

            known ??= KnownDetails();
            if (known.TryGetValue(results[i].Entry.FullPath, out FileDetails? details))
            {
                results[i] = results[i] with { Entry = results[i].Entry with { Details = details } };
            }
        }
    }

    // The results of a search that is published again keep the details they had, by path, so a result is read once.
    private void CarryDetails(FolderEntry[] results)
    {
        Dictionary<string, FileDetails>? known = null;
        for (int i = 0; i < results.Length; i++)
        {
            if (results[i].Details is not null)
            {
                continue;
            }

            known ??= KnownDetails();
            if (known.TryGetValue(results[i].FullPath, out FileDetails? details))
            {
                results[i] = results[i] with { Details = details };
            }
        }
    }

    // The details the entries shown already have, by path.
    private Dictionary<string, FileDetails> KnownDetails()
    {
        var known = new Dictionary<string, FileDetails>(PathComparison.Comparer);
        foreach (FolderEntry entry in _raw)
        {
            if (entry.Details is { } details)
            {
                known[entry.FullPath] = details;
            }
        }

        return known;
    }
}
