using Cleanup.Core.Safety;

namespace Cleanup.Core.Scan;

/// <summary>An item that may go: its size in bytes (what deleting it gives back), its entries and its newest time.</summary>
/// <param name="Path">The full path of the item.</param>
/// <param name="CategoryId">The id of the category that found it.</param>
/// <param name="Size">The bytes that deleting the item gives back.</param>
/// <param name="Entries">The entries in the item, the item itself included.</param>
/// <param name="LastUsedUtc">The newest time that the category measures the item by, or null when there is none.</param>
public sealed record ScanItem(string Path, string CategoryId, long Size, long Entries, DateTime? LastUsedUtc)
{
    /// <summary>The path with no link on the way to the item, as the check resolved it. The deletion on Linux goes by it.</summary>
    public string? PhysicalPath { get; init; }

    /// <summary>Whether the item itself belongs to another user than the one the cleanup runs for. Only an elevated check lists such items.</summary>
    public bool OfOtherUser { get; init; }
}

/// <summary>An item that was found but refused by the guard, with the refusal. Size requires a complete walk. Only an explicit OverrideItem can be approved for deletion.</summary>
public sealed record RefusedItem(string Path, long? Size, CleanupRefusal Refusal, ScanItem? OverrideItem = null, DateTime? LastUsedUtc = null);

/// <summary>
/// One category's result: its items, biggest first, and the items refused. A <see cref="Message"/> says why a category has no folder to look in.
/// What the tab shows of the category is here too: its title, why its items are safe and what they cost, whether they come back by themselves,
/// whether they start ticked, and the folders it looked in.
/// </summary>
public sealed record CategoryResult(
    string Id,
    string Title,
    string? Message,
    IReadOnlyList<ScanItem> Items,
    IReadOnlyList<RefusedItem> Refused,
    string Why,
    string Cost,
    bool Rebuildable,
    bool StartsTicked,
    IReadOnlyList<string> Folders)
{
    /// <summary>Why nothing of the category can ever be deleted, when it is shown for information only; else null.</summary>
    public string? ProtectionReason { get; init; }
}

/// <summary>A configured path of this system that does not exist, with the member of the configuration it is in (such as <c>allowed</c>).</summary>
public sealed record MissingPath(string Path, string Member);

/// <summary>
/// The result of a scan. A <see cref="Message"/> without categories means the scan did not run, for example on another system or as root.
/// </summary>
/// <param name="CheckedAtUtc">When the check ended, in UTC.</param>
/// <param name="UncheckedProcesses">The processes of other users, whose open files could not be checked.</param>
/// <param name="MissingPaths">The configured paths of this system that do not exist.</param>
public sealed record CleanupScanResult(
    string? Message,
    IReadOnlyList<CategoryResult> Categories,
    int UncheckedProcesses = 0,
    DateTime CheckedAtUtc = default,
    IReadOnlyList<MissingPath>? MissingPaths = null)
{
    /// <summary>The configured paths that do not exist, or none.</summary>
    public IReadOnlyList<MissingPath> Missing => MissingPaths ?? [];
}
