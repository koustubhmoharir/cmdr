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
    /// <summary>
    /// The number of categories a check of this system runs: those that exist on this system and are enabled. Zero where the check would not run
    /// (on another system, or as root without <see cref="CleanupEnvironment.AllowElevated"/>). Reads the processes once, through the environment's platform.
    /// </summary>
    /// <param name="settings">The configuration.</param>
    /// <param name="environment">The run's environment, which a check of the same settings uses.</param>
    public static int CountEnabled(CleanupSettings settings, CleanupEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(environment);
        if (!environment.Platform.IsSupported || Refused(environment))
        {
            return 0;
        }

        return Enabled(settings, environment).Count;
    }

    private static bool Refused(CleanupEnvironment environment) => environment.Platform.RunsElevated && !environment.AllowElevated;

    // The categories of this system that are enabled, with their settings resolved, in the design's order.
    private static List<EffectiveCategory> Enabled(CleanupSettings settings, CleanupEnvironment environment)
    {
        ICleanupPlatform platform = environment.Platform;
        return CleanupCategories.All
            .Where(category => category.Platforms.Contains(platform.Kind))
            .Select(category => settings.Resolve(category, environment))
            .Where(category => category.Enabled)
            .ToList();
    }

    /// <summary>
    /// Runs the scan unless the platform is unsupported, or the process is elevated and the environment does not say that the user agreed.
    /// </summary>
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

        if (Refused(environment))
        {
            return new CleanupScanResult("Cleanup does not run as root or as an administrator. Run it as your own user.", []);
        }

        List<EffectiveCategory> categories = Enabled(settings, environment);

        progress.Ready(categories.Select(c => (c.Category.Id, c.Category.Title)).ToArray());

        var git = new GitState(environment.GitCeiling);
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
            progress.CategoryDone(results[i]);
        });

        IReadOnlyList<CategoryResult> unique = Unique(results);
        return new CleanupScanResult(
            null,
            unique,
            platform.UncheckedProcesses,
            CheckedAtUtc: environment.UtcNow(),
            MissingPaths: Missing(settings, environment, categories));
    }

    /// <summary>
    /// The configured paths of this system that do not exist: allowed folders, excluded paths, and the folders of each category that have no
    /// <c>*</c>. A path of the other system is not one of them.
    /// </summary>
    private static List<MissingPath> Missing(CleanupSettings settings, CleanupEnvironment environment, IReadOnlyList<EffectiveCategory> categories)
    {
        ICleanupPlatform platform = environment.Platform;
        string home = platform.HomeFolder;
        var missing = new List<MissingPath>();

        foreach (ConfiguredPath path in settings.Allowed)
        {
            if (path.On(platform.Kind, home) is { } full && !Directory.Exists(full))
            {
                missing.Add(new MissingPath(full, "allowed"));
            }
        }

        foreach (ExcludedEntry entry in settings.Excluded)
        {
            if (entry.Path?.On(platform.Kind, home) is { } full && !Directory.Exists(full) && !File.Exists(full))
            {
                missing.Add(new MissingPath(full, "excluded"));
            }
        }

        foreach (EffectiveCategory category in categories)
        {
            if (!settings.Categories.TryGetValue(category.Category.Id, out CategorySettings? given) || given.Folders is null)
            {
                continue;
            }

            foreach (ConfiguredPath folder in given.Folders)
            {
                if (folder.On(platform.Kind, home) is { } full && !folder.Text.Contains('*') && !Directory.Exists(full))
                {
                    missing.Add(new MissingPath(full, $"categories.{category.Category.Id}.folders"));
                }
            }
        }

        return missing;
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
        progress.Advance(category.Id, 0);
        if (effective.Patterns.Count == 0)
        {
            return Empty(effective, "The config names no folder for it on this system.");
        }

        // Asked first: below a closed folder, the wanted ones may not even be seen to exist.
        string? problem = category.FolderProblem(effective.Patterns, environment);
        if (effective.Folders.Count == 0)
        {
            return Empty(effective, problem ?? $"None of its folders exists: {string.Join(", ", effective.Patterns)}");
        }

        List<string> folders = effective.Folders.Where(category.AcceptsFolder).ToList();
        if (folders.Count == 0)
        {
            return Empty(effective, $"It takes only {category.ExpectedFolder}, not {string.Join(", ", effective.Folders)}");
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
            long seen = 0;
            foreach (string path in candidates)
            {
                cancellation.ThrowIfCancellationRequested();
                progress.ItemSeen();
                if (++seen % 256 == 0) progress.Advance(category.Id, seen);
                if (!category.ConditionHolds(path, environment))
                {
                    continue;
                }

                var candidate = new CleanupCandidate(category, path, category.IdleFor(path, effective, environment));
                CleanupRefusal? refusal = CleanupGuard.Check(
                    candidate, settings, environment, git, out TreeUsageReport? measure, out ItemFacts facts, cancellation, locations);
                if (refusal is not null)
                {
                    DateTime? lastUsed = measure is null ? null : LastUsed(measure, category.Clock);
                    ScanItem? overrideItem = measure is not null && refusal.Kind is RefusalKind.InUse or RefusalKind.TooRecent
                        ? new ScanItem(path, category.Id, measure.AllocatedBytes, measure.EntryCount, lastUsed)
                        {
                            PhysicalPath = facts.PhysicalPath,
                            OfOtherUser = facts.OfOtherUser,
                        }
                        : null;
                    refused.Add(new RefusedItem(path, measure?.AllocatedBytes, refusal, overrideItem, lastUsed));
                    continue;
                }

                TreeUsageReport report = measure!;
                items.Add(new ScanItem(path, category.Id, report.AllocatedBytes, report.EntryCount, LastUsed(report, category.Clock))
                {
                    PhysicalPath = facts.PhysicalPath,
                    OfOtherUser = facts.OfOtherUser,
                });
                progress.ItemAccepted(report.AllocatedBytes);
            }

            return Result(
                effective,
                problem,
                items.OrderByDescending(item => item.Size).ThenBy(item => item.Path, PathComparison.Comparer).ToList(),
                refused.OrderBy(item => item.Path, PathComparison.Comparer).ToList());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Empty(effective, $"The scan of this category failed: {ex.Message}");
        }
    }

    private static CategoryResult Empty(EffectiveCategory effective, string message) =>
        Result(effective, message, [], []);

    private static CategoryResult Result(
        EffectiveCategory effective,
        string? message,
        IReadOnlyList<ScanItem> items,
        IReadOnlyList<RefusedItem> refused)
    {
        CleanupCategory category = effective.Category;
        return new CategoryResult(
            category.Id,
            category.Title,
            message,
            items,
            refused,
            category.Why,
            category.Cost,
            category.Rebuildable,
            effective.Selected,
            effective.Folders)
        {
            ProtectionReason = category.ProtectionReason,
        };
    }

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
