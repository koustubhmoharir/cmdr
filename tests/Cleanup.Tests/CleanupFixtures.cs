using Cleanup.Core.Deletion;
using Cleanup.Core.Safety;
using Cleanup.Core.Scan;

namespace Cleanup.Tests;

/// <summary>The results the tests build by hand: categories, items and scans, with a fixed check time.</summary>
internal static class CleanupFixtures
{
    /// <summary>The time the checks were made in the fixtures, in UTC.</summary>
    public static readonly DateTime CheckedUtc = new(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>The last use of every item the fixtures make.</summary>
    public static readonly DateTime Used = new(2026, 12, 16, 9, 10, 0, DateTimeKind.Utc);

    /// <summary>A category of items, given as (path, bytes) pairs, ticked as <paramref name="startsTicked"/> says.</summary>
    public static CategoryResult Category(string id, string title, bool startsTicked, params (string Path, long Size)[] items) =>
        new(
            id,
            title,
            null,
            items.Select(item => new ScanItem(item.Path, id, item.Size, 1, Used)).ToList(),
            [],
            "It is safe to delete.",
            "It is slower the next time.",
            Rebuildable: true,
            StartsTicked: startsTicked,
            Folders: ["/work/" + id]);

    /// <summary>A category that cannot be rebuilt, which starts unticked.</summary>
    public static CategoryResult Unrebuildable(string id, string title, params (string Path, long Size)[] items) =>
        Category(id, title, startsTicked: false, items) with { Rebuildable = false };

    /// <summary>A category with no items and a message in their place.</summary>
    public static CategoryResult WithMessage(string id, string title, string message) =>
        new(id, title, message, [], [], "Why.", "Cost.", Rebuildable: true, StartsTicked: false, Folders: []);

    /// <summary>A category with items that the guard refused.</summary>
    public static CategoryResult Refusing(string id, string title, params string[] refused) =>
        Category(id, title, startsTicked: false) with
        {
            Refused = refused.Select(path => new RefusedItem(path, 5, new CleanupRefusal(RefusalKind.TooRecent, "It changed recently."))).ToList(),
        };

    /// <summary>A scan result with the given categories and the given configured paths that do not exist.</summary>
    public static CleanupScanResult Scan(
        IEnumerable<CategoryResult> categories,
        int uncheckedProcesses = 0,
        params MissingPath[] missing) =>
        new(null, categories.ToList(), uncheckedProcesses, CheckedUtc, missing);

    /// <summary>A left item, with the reason the deletion gave.</summary>
    public static LeftItem Left(ScanItem item, string reason) => new(item, reason);
}
