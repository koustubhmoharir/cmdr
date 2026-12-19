using Cleanup.Core.Categories;
using Cleanup.Core.Config;
using Cleanup.Core.Safety;
using Shared.Core;

namespace Cleanup.Core.Scan;

/// <summary>
/// Finds what can be deleted. Opening the tab only scans: nothing is deleted here. Each category that exists on this system and is enabled
/// finds its candidates, and the guard judges each one. Categories run in parallel, bounded by the processor count.
/// </summary>
public static class CleanupScan
{
    /// <summary>Runs the scan. Off Linux, and as root, it answers with a message and scans nothing.</summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellation"/> was cancelled.</exception>
    public static CleanupScanResult Run(CleanupSettings settings, CleanupEnvironment environment, CleanupProgress progress, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(progress);

        ICleanupPlatform platform = environment.Platform;
        if (!platform.IsSupported)
        {
            return new CleanupScanResult($"Cleanup is not supported on this system yet ({platform.Kind}).", []);
        }

        if (platform.RunsElevated)
        {
            return new CleanupScanResult("Cleanup does not run as root or as an administrator. Run it as your own user.", []);
        }

        List<EffectiveCategory> categories = CleanupCategories.All
            .Where(category => category.Platforms.Contains(platform.Kind))
            .Select(category => settings.Resolve(category, environment))
            .Where(category => category.Enabled)
            .ToList();

        var git = new GitState();
        CleanupLocations locations = CleanupLocations.For(settings, environment);
        var results = new CategoryResult[categories.Count];
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = Environment.ProcessorCount,
            CancellationToken = cancellation,
        };
        Parallel.For(0, categories.Count, options, i =>
        {
            results[i] = RunCategory(categories[i], settings, environment, locations, git, progress, cancellation);
            progress.CategoryDone(categories[i].Category.Id);
        });

        return new CleanupScanResult(null, Unique(results), platform.UncheckedProcesses);
    }

    private static CategoryResult RunCategory(
        EffectiveCategory effective,
        CleanupSettings settings,
        CleanupEnvironment environment,
        CleanupLocations locations,
        GitState git,
        CleanupProgress progress,
        CancellationToken cancellation)
    {
        CleanupCategory category = effective.Category;
        if (effective.Patterns.Count == 0)
        {
            return Empty(category, "No folder is configured for it on this system.");
        }

        if (effective.Folders.Count == 0)
        {
            return Empty(category, $"None of its folders exists: {string.Join(", ", effective.Patterns)}");
        }

        List<string> folders = effective.Folders.Where(category.AcceptsFolder).ToList();
        if (folders.Count == 0)
        {
            return Empty(category, $"It takes only {category.ExpectedFolder}, not {string.Join(", ", effective.Folders)}");
        }

        try
        {
            List<string> candidates = category.Candidates(folders, environment)
                .Distinct(PathComparison.Comparer)
                .OrderBy(path => path.Length) // an outer item comes before the items in it
                .ToList();
            git.Prefetch(candidates);

            var items = new List<ScanItem>();
            var refused = new List<RefusedItem>();
            foreach (string path in candidates)
            {
                cancellation.ThrowIfCancellationRequested();
                progress.ItemSeen();
                if (!category.ConditionHolds(path, environment))
                {
                    continue;
                }

                var candidate = new CleanupCandidate(category, path, category.IdleFor(path, effective, environment), ExpectedIdentity: null);
                CleanupRefusal? refusal = CleanupGuard.Check(candidate, settings, environment, git, out TreeUsageReport? measure, cancellation, locations);
                if (refusal is not null)
                {
                    refused.Add(new RefusedItem(path, measure?.AllocatedBytes, refusal));
                    continue;
                }

                TreeUsageReport report = measure!;
                items.Add(new ScanItem(path, category.Id, report.AllocatedBytes, report.EntryCount, LastUsed(report, category.Clock), report.Identity));
                progress.ItemAccepted(report.AllocatedBytes);
            }

            return new CategoryResult(
                category.Id,
                category.Title,
                null,
                items.OrderByDescending(item => item.Size).ThenBy(item => item.Path, PathComparison.Comparer).ToList(),
                refused.OrderBy(item => item.Path, PathComparison.Comparer).ToList());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Empty(category, $"The scan of this category failed: {ex.Message}");
        }
    }

    private static CategoryResult Empty(CleanupCategory category, string message) =>
        new(category.Id, category.Title, message, [], []);

    /// <summary>
    /// Lists each item once. Categories are taken in their order, and an item that is the same as, inside or around an item already listed is
    /// dropped, so that its size is never counted twice.
    /// </summary>
    private static IReadOnlyList<CategoryResult> Unique(IReadOnlyList<CategoryResult> results)
    {
        var claimed = new Claims();
        var unique = new List<CategoryResult>(results.Count);
        foreach (CategoryResult result in results)
        {
            // Outer paths first, so that an item inside another one of the same category is the one dropped.
            var items = new List<ScanItem>();
            foreach (ScanItem item in result.Items.OrderBy(item => item.Path.Length))
            {
                if (claimed.Take(item.Path))
                {
                    items.Add(item);
                }
            }

            var refused = new List<RefusedItem>();
            foreach (RefusedItem item in result.Refused.OrderBy(item => item.Path.Length))
            {
                if (claimed.Take(item.Path))
                {
                    refused.Add(item);
                }
            }

            unique.Add(result with
            {
                Items = items.OrderByDescending(item => item.Size).ThenBy(item => item.Path, PathComparison.Comparer).ToList(),
                Refused = refused.OrderBy(item => item.Path, PathComparison.Comparer).ToList(),
            });
        }

        return unique;
    }

    /// <summary>The paths listed already, with every folder above each, so that a look-up does not go through all of them.</summary>
    private sealed class Claims
    {
        private readonly HashSet<string> _taken = new(PathComparison.Comparer);
        private readonly HashSet<string> _above = new(PathComparison.Comparer);

        /// <summary>Takes a path when no path taken before is the same as it, inside it, or around it. Returns false otherwise.</summary>
        public bool Take(string path)
        {
            if (_above.Contains(path))
            {
                return false;
            }

            for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
            {
                if (_taken.Contains(current))
                {
                    return false;
                }
            }

            _taken.Add(path);
            for (string? above = Path.GetDirectoryName(path); above is not null && _above.Add(above); above = Path.GetDirectoryName(above))
            {
            }

            return true;
        }
    }

    private static DateTime? LastUsed(TreeUsageReport report, ClockMeasure clock) => clock switch
    {
        ClockMeasure.FileWrites => report.NewestFileWriteUtc,
        ClockMeasure.ChangeTimes => report.NewestChangeUtc,
        _ => Newest(report.NewestWriteUtc, report.NewestChangeUtc),
    };

    private static DateTime? Newest(DateTime? first, DateTime? second) =>
        first is null ? second : second is null ? first : first > second ? first : second;
}
