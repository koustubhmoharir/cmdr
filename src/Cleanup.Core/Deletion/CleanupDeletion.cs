using Cleanup.Core.Scan;
using Shared.Core;

namespace Cleanup.Core.Deletion;

/// <summary>An item that was not deleted, with the reason in plain words for the tab.</summary>
public sealed record LeftItem(ScanItem Item, string Reason);

/// <summary>
/// The outcome of a deletion: the items that are gone (with their bytes, which are what the check said they give back), the items left with the
/// reason, and whether the run was cancelled. A cancelled run still lists what is gone.
/// </summary>
public sealed record CleanupDeletionResult(
    IReadOnlyList<ScanItem> Deleted,
    long DeletedBytes,
    IReadOnlyList<LeftItem> Left,
    bool Cancelled);

/// <summary>
/// Deletes the items that the user ticked, from one check. It deletes only items that the scan result lists, leaves out every item that is,
/// or holds, an open document, and treats an item that is already gone as deleted. The deletion is permanent and runs as a
/// <see cref="FileJob"/> with <see cref="FileJobKind.Delete"/>, on a thread of its own. Links are never followed: the job removes a link as a
/// link.
/// </summary>
public static class CleanupDeletion
{
    /// <summary>The reason an item is left when it holds an open document, in plain words for the tab.</summary>
    public const string HoldsOpenDocumentReason = "It holds an open document, whose changes may be unsaved.";

    /// <summary>
    /// Starts the deletion on a thread of its own, and returns its result when it ends. The items are deleted in the order given.
    /// </summary>
    /// <param name="items">The items to delete, from <paramref name="scan"/>.</param>
    /// <param name="scan">The check that listed the items. An item that it does not list is refused.</param>
    /// <param name="openDocuments">The paths of the documents open in the editor. An item that is, or holds, one of them is left.</param>
    /// <param name="progress">Receives the progress of the job.</param>
    /// <param name="cancellation">Stops the job between items and within a file. The result still lists what is gone.</param>
    /// <param name="approvedUnsafe">Paths explicitly approved after the warning, limited to override items from this scan.</param>
    /// <exception cref="ArgumentNullException">An argument or an item is null.</exception>
    public static Task<CleanupDeletionResult> StartAsync(
        IReadOnlyList<ScanItem> items,
        CleanupScanResult scan,
        IReadOnlyList<string> openDocuments,
        FileJobProgress progress,
        CancellationToken cancellation,
        IReadOnlySet<string>? approvedUnsafe = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(openDocuments);
        ArgumentNullException.ThrowIfNull(progress);
        ScanItem[] snapshot = items.ToArray();
        foreach (ScanItem item in snapshot)
        {
            ArgumentNullException.ThrowIfNull(item);
        }

        string[] documents = openDocuments.ToArray();
        var approved = approvedUnsafe?.ToHashSet(PathComparison.Comparer);
        return Task.Factory.StartNew(
            () => Run(snapshot, scan, documents, progress, cancellation, approved),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    /// <summary>The deletion, on the calling thread. <see cref="StartAsync"/> runs it on a thread of its own.</summary>
    internal static CleanupDeletionResult Run(
        IReadOnlyList<ScanItem> items,
        CleanupScanResult scan,
        IReadOnlyList<string> openDocuments,
        FileJobProgress progress,
        CancellationToken cancellation,
        IReadOnlySet<string>? approvedUnsafe = null)
    {
        var listed = new HashSet<string>(PathComparison.Comparer);
        foreach (CategoryResult category in scan.Categories)
        {
            foreach (ScanItem item in category.Items)
            {
                listed.Add(item.Path);
            }
        }

        var overrides = scan.Categories.SelectMany(category => category.Refused)
            .Where(refused => refused.OverrideItem is not null)
            .Select(refused => refused.OverrideItem!).ToHashSet();

        var deleted = new List<ScanItem>();
        var left = new List<LeftItem>();
        var sources = new List<ScanItem>();
        var seen = new HashSet<string>(PathComparison.Comparer);
        foreach (ScanItem item in items)
        {
            if (!seen.Add(item.Path))
            {
                continue;
            }

            if (!listed.Contains(item.Path) && !(approvedUnsafe is not null && approvedUnsafe.Contains(item.Path) && overrides.Contains(item)))
            {
                left.Add(new LeftItem(item, "It is not in the check, so it is not deleted."));
            }
            else
            {
                sources.Add(item);
            }
        }

        // Items already gone count as deleted; an open document keeps its item, and what holds it.
        var candidates = new List<ScanItem>();
        foreach (ScanItem item in sources)
        {
            if (Exists(item.Path))
            {
                candidates.Add(item);
            }
            else
            {
                deleted.Add(item);
            }
        }

        var heldPaths = HoldingOpenDocuments(candidates, openDocuments).Select(item => item.Path).ToHashSet(PathComparison.Comparer);
        var toDelete = new List<ScanItem>();
        foreach (ScanItem item in candidates)
        {
            if (heldPaths.Contains(item.Path))
            {
                left.Add(new LeftItem(item, HoldsOpenDocumentReason));
            }
            else
            {
                toDelete.Add(item);
            }
        }

        bool cancelled = false;
        var errors = new Dictionary<string, string>(PathComparison.Comparer);
        if (toDelete.Count > 0)
        {
            var request = new FileJobRequest(FileJobKind.Delete, toDelete.Select(item => item.Path).ToList(), Destination: null);
            try
            {
                FileJobResult result = FileJob.Run(request, NoQuestions.Instance, progress, cancellation);
                cancelled = result.Cancelled;

                // An error is about an entry in the item, so it is given to the item that holds the entry. The first one is the reason shown.
                var paths = toDelete.Select(item => item.Path).ToHashSet(PathComparison.Comparer);
                foreach (FileJobError error in result.Errors)
                {
                    for (string? path = error.Path; path is not null; path = Path.GetDirectoryName(path))
                    {
                        if (paths.Contains(path))
                        {
                            errors.TryAdd(path, error.Message);
                            break;
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
        }

        // What the job did is read from the disk, here on the thread of the run.
        foreach (ScanItem item in toDelete)
        {
            if (!Exists(item.Path))
            {
                deleted.Add(item);
            }
            else if (errors.TryGetValue(item.Path, out string? message))
            {
                left.Add(new LeftItem(item, message));
            }
            else
            {
                left.Add(new LeftItem(item, cancelled ? "Deleting was stopped before it reached this item." : "It was not deleted."));
            }
        }

        return new CleanupDeletionResult(
            deleted,
            deleted.Sum(item => item.Size),
            left,
            cancelled);
    }

    /// <summary>
    /// The items that are, or hold, one of the open documents, compared by physical path: a document is the item or lies below it. Pure apart from
    /// the reading of the folders' links, which is done once for each folder. The tab uses it to say which items the deletion keeps, and the
    /// deletion uses it to leave them out.
    /// </summary>
    /// <param name="items">The items to test.</param>
    /// <param name="openDocuments">The paths of the open documents.</param>
    /// <returns>The items, in the order given, that are or hold a document.</returns>
    /// <exception cref="ArgumentNullException">An argument or an item is <c>null</c>.</exception>
    public static IReadOnlyList<ScanItem> HoldingOpenDocuments(IEnumerable<ScanItem> items, IReadOnlyList<string> openDocuments)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(openDocuments);
        var held = new List<ScanItem>();
        if (openDocuments.Count == 0)
        {
            return held;
        }

        var folders = new Dictionary<string, string>(PathComparison.Comparer);
        string[] documents = openDocuments.Select(document => Physical(document, folders)).ToArray();
        foreach (ScanItem item in items)
        {
            ArgumentNullException.ThrowIfNull(item);
            string physical = Physical(item.Path, folders);
            if (documents.Any(document => Holds(physical, document)))
            {
                held.Add(item);
            }
        }

        return held;
    }

    /// <summary>Whether the item, as physical, is the document or holds it: the document is the item or lies below it.</summary>
    private static bool Holds(string physicalItem, string physicalDocument)
    {
        StringComparison comparison = PathComparison.Comparer == StringComparer.Ordinal ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return physicalDocument.Equals(physicalItem, comparison) ||
            (physicalDocument.StartsWith(physicalItem, comparison) &&
                physicalDocument.Length > physicalItem.Length &&
                physicalDocument[physicalItem.Length] == Path.DirectorySeparatorChar);
    }

    /// <summary>
    /// The physical path of a path: its folder resolved, its name as it is. A path that cannot be resolved is taken as it is. The resolved folders
    /// are kept in <paramref name="folders"/>, so that the items of one folder resolve it once.
    /// </summary>
    private static string Physical(string path, Dictionary<string, string> folders)
    {
        string full = Path.GetFullPath(path);
        string? folder = Path.GetDirectoryName(full);
        if (folder is null)
        {
            return full;
        }

        if (!folders.TryGetValue(folder, out string? resolved))
        {
            try
            {
                resolved = PhysicalPath.Resolve(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                resolved = folder;
            }

            folders[folder] = resolved;
        }

        return Path.Join(resolved, Path.GetFileName(full));
    }

    /// <summary>Whether something is at the path: a file, a folder or a link, which is not followed.</summary>
    private static bool Exists(string path)
    {
        try
        {
            return File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return true; // unknown: it is not counted as gone
        }
    }

    /// <summary>The host of the deletion. A delete asks no questions, so any question is a fault.</summary>
    private sealed class NoQuestions : IFileJobHost
    {
        public static NoQuestions Instance { get; } = new();

        public ConflictAnswer Resolve(FileConflict conflict) =>
            throw new InvalidOperationException("A deletion asks no conflict questions.");

        public string? Guard(string operation, string path) => null;

        public bool DeletePermanently(IReadOnlyList<FileJobError> setAside) =>
            throw new InvalidOperationException("A deletion has no set-aside items.");
    }
}
