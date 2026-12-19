using Cleanup.Core.Safety;

namespace Cleanup.Core.Scan;

/// <summary>An item that may go: its size in bytes (what deleting it gives back), its entries, its newest time and its identity.</summary>
/// <param name="Path">The full path of the item.</param>
/// <param name="CategoryId">The id of the category that found it.</param>
/// <param name="Size">The bytes that deleting the item gives back.</param>
/// <param name="Entries">The entries in the item, the item itself included.</param>
/// <param name="LastUsedUtc">The newest time that the category measures the item by, or null when there is none.</param>
/// <param name="Identity">The identity of the item when it was found; deletion checks that it is still the same entry.</param>
public sealed record ScanItem(string Path, string CategoryId, long Size, long Entries, DateTime? LastUsedUtc, string? Identity);

/// <summary>An item that was found but refused by the guard, with the refusal. Its size is null when the guard did not get as far as walking it.</summary>
public sealed record RefusedItem(string Path, long? Size, CleanupRefusal Refusal);

/// <summary>
/// One category's result: its items, biggest first, and the items refused. A <see cref="Message"/> says why a category has no folder to look in.
/// </summary>
public sealed record CategoryResult(
    string Id,
    string Title,
    string? Message,
    IReadOnlyList<ScanItem> Items,
    IReadOnlyList<RefusedItem> Refused);

/// <summary>The result of a scan. A <see cref="Message"/> without categories means the scan did not run, for example on another system or as root.</summary>
/// <param name="UncheckedProcesses">The processes of other users, whose open files could not be checked.</param>
public sealed record CleanupScanResult(string? Message, IReadOnlyList<CategoryResult> Categories, int UncheckedProcesses = 0);
