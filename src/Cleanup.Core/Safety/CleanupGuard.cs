using Cleanup.Core.Categories;
using Cleanup.Core.Config;
using Shared.Core;

namespace Cleanup.Core.Safety;

/// <summary>
/// Checks one candidate during the scan. Process and age warnings can be overridden only if every other check passes.
/// A protection found later in the walk takes precedence over those warnings.
/// </summary>
internal static class CleanupGuard
{
    /// <param name="locations">The places of these settings and this environment, when the caller has worked them out already.</param>
    /// <param name="measure">The complete measurement, or null if the walk stopped early.</param>
    /// <param name="facts">The physical path and the owner, as far as the check got.</param>
    public static CleanupRefusal? Check(
        CleanupCandidate candidate,
        CleanupSettings settings,
        CleanupEnvironment environment,
        IGitAnswers git,
        out TreeUsageReport? measure,
        out ItemFacts facts,
        CancellationToken cancellation = default,
        CleanupLocations? locations = null)
    {
        measure = null;
        facts = default;
        ICleanupPlatform platform = environment.Platform;
        string path = candidate.Path;
        // A managed disk can be measurable even when its owner cannot be read. Never request delete access.
        if (candidate.Category.ProtectionReason is { } reason)
        {
            TreeUsageReport usage = platform.Measure(path, null, cancellation);
            if (usage.Kind == TreeKind.File && !usage.Unreadable) measure = usage;
            return Refuse(RefusalKind.Protected, reason);
        }

        locations ??= CleanupLocations.For(settings, environment);

        // Rule 1: strictly inside an allowed folder by its physical path, of the current user (any user, when elevated and agreed), on the
        // device of its folder.
        string? parent = Path.GetDirectoryName(path);
        if (parent is null || !Directory.Exists(parent))
        {
            return Refuse(RefusalKind.Changed, "its folder is no longer there");
        }

        if (!Path.Exists(path) && new FileInfo(path).LinkTarget is null)
        {
            return Refuse(RefusalKind.Changed, "is no longer there");
        }

        string physicalItem;
        string? parentDevice;
        try
        {
            physicalItem = Path.Join(PhysicalPath.ResolveExisting(parent), Path.GetFileName(path));
            parentDevice = platform.DeviceOf(parent);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Refuse(RefusalKind.Unreadable, $"its folder cannot be read: {ex.Message}");
        }

        if (!locations.Allowed.Any(allowed => CleanupPaths.IsInside(physicalItem, allowed)))
        {
            return Refuse(RefusalKind.Protected, "is not inside a folder that the cleanup may empty");
        }

        try
        {
            bool own = platform.BelongsToCurrentUser(path);
            if (!own && !(platform.RunsElevated && environment.AllowElevated && platform.MayBeTakenFromAnyUser(path)))
            {
                return Refuse(RefusalKind.Protected, "belongs to another user");
            }

            facts = new ItemFacts(physicalItem, !own);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Refuse(RefusalKind.Unreadable, $"its owner cannot be read: {ex.Message}");
        }

        // Rule 2: never the home folder, an allowed folder, a folder of a category, the configuration or the current folder, nor one that holds any.
        foreach ((string protectedPath, string what) in ProtectedPlaces(locations))
        {
            if (CleanupPaths.IsSameOrInside(protectedPath, physicalItem))
            {
                return Refuse(RefusalKind.Protected, $"contains {what}");
            }
        }

        // Rule 3, for the item and the folders above it. Excluded paths and names inside it are found by the walk.
        if (locations.IsBelowExcludedName(physicalItem) || locations.ExcludedPaths.Any(excluded => CleanupPaths.IsSameOrInside(physicalItem, excluded)))
        {
            return Refuse(RefusalKind.Protected, "is excluded");
        }

        // Rule 4: a repository must ignore it and track nothing in it.
        GitVerdict verdict = git.Check(path);
        if (!verdict.Clean)
        {
            return Refuse(RefusalKind.Protected, verdict.Text);
        }

        // Rule 5: no process has it, or anything in it, open, mapped, as its program or as its folder. Unknown refuses too.
        InUseAnswer use = platform.CheckUsePerEntry ? InUseAnswer.No : platform.InUse(physicalItem);

        // The walk: links are not followed, and it does not leave the device. Excluded entries inside it stop the walk.
        string? excludedFound = null;
        TreeUsageReport report;
        try
        {
            report = platform.Measure(
                physicalItem,
                entry =>
                {
                    excludedFound = ExcludedIn(entry, locations);
                    if (excludedFound is null && platform.CheckUsePerEntry && use != InUseAnswer.Yes)
                    {
                        InUseAnswer entryUse = platform.InUse(entry);
                        if (entryUse != InUseAnswer.No) use = entryUse;
                    }
                    return excludedFound is null;
                },
                cancellation);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Refuse(RefusalKind.Unreadable, $"cannot be walked: {ex.Message}");
        }

        if (report.Kind == TreeKind.Missing)
        {
            return Refuse(RefusalKind.Changed, "is no longer there");
        }

        if (report.Kind == TreeKind.Unreadable)
        {
            return Refuse(RefusalKind.Unreadable, "cannot be read");
        }

        if (excludedFound is not null)
        {
            return Refuse(RefusalKind.Protected, excludedFound);
        }

        if (!report.Unreadable && !report.OtherDeviceInside) measure = report;
        if (report.Kind == TreeKind.Link)
        {
            return Refuse(RefusalKind.Protected, "is a link");
        }

        if (parentDevice is null || report.Device != parentDevice)
        {
            return Refuse(RefusalKind.Protected, "is a mount point, or is on another file system than its folder");
        }

        // Rule 6: nothing in it changed within the idle time, and no time lies in the future.
        CleanupRefusal? soft = use == InUseAnswer.No ? null : Refuse(
            RefusalKind.InUse,
            use == InUseAnswer.Yes ? "a process uses it, or something in it" : "the processes cannot be checked for it");
        DateTime now = environment.UtcNow();
        DateTime? newest = candidate.Category.Clock switch
        {
            ClockMeasure.FileWrites => report.NewestFileWriteUtc,
            ClockMeasure.ChangeTimes => report.NewestChangeUtc,
            _ => Newest(report.NewestWriteUtc, report.NewestChangeUtc),
        };
        if (newest is { } time)
        {
            if (time > now)
            {
                soft ??= Refuse(RefusalKind.TooRecent, "has a time in the future");
            }

            TimeSpan age = now - time;
            if (candidate.Idle > TimeSpan.Zero && age < candidate.Idle)
            {
                soft ??= Refuse(
                    RefusalKind.TooRecent,
                    $"was changed {Describe(age)} ago, and the idle time is {Describe(candidate.Idle)}");
            }
        }

        // Rule 7: all of it can be read and stays on the device.
        if (report.Unreadable || report.OtherDeviceInside)
        {
            return Refuse(RefusalKind.Unreadable, "part of it cannot be read, or lies on another file system");
        }

        // Rule 8: its category's own condition holds.
        if (!candidate.Category.ConditionHolds(path, environment))
        {
            return Refuse(RefusalKind.Changed, "no longer matches its category");
        }

        return soft;
    }

    private static CleanupRefusal Refuse(RefusalKind kind, string text) => new(kind, text);

    /// <summary>The places that an item must not contain, with what each is called in a refusal.</summary>
    private static IEnumerable<(string Path, string What)> ProtectedPlaces(CleanupLocations locations)
    {
        yield return (locations.Home, "the home folder");
        yield return (locations.CurrentFolder, "the current folder");
        if (locations.ConfigPath is not null)
        {
            yield return (locations.ConfigPath, "the configuration file");
        }

        foreach (string allowed in locations.Allowed)
        {
            yield return (allowed, "an allowed folder");
        }

        foreach (string folder in locations.CategoryFolders)
        {
            yield return (folder, "a folder of a category");
        }
    }

    /// <summary>The refusal text for an excluded entry met by the walk, or null when the entry is not excluded.</summary>
    private static string? ExcludedIn(string entry, CleanupLocations locations)
    {
        if (locations.ExcludedPaths.Any(excluded => CleanupPaths.Same(entry, excluded)))
        {
            return "contains an excluded entry";
        }

        if (locations.NameIsExcluded(Path.GetFileName(entry)))
        {
            return "contains an entry excluded by its name";
        }

        return null;
    }

    private static DateTime? Newest(DateTime? first, DateTime? second) =>
        first is null ? second : second is null ? first : first > second ? first : second;

    private static string Describe(TimeSpan span) =>
        span.TotalDays >= 1 ? $"{(int)span.TotalDays} days"
        : span.TotalHours >= 1 ? $"{(int)span.TotalHours} hours"
        : $"{(int)span.TotalMinutes} minutes";
}
