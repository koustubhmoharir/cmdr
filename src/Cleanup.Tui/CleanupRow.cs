namespace Cleanup.Tui;

/// <summary>The kinds of row of the cleanup tab.</summary>
public enum CleanupRowKind
{
    Safe,
    Directory,

    /// <summary>A category: its title, its size and its count. Expands to its items.</summary>
    Category,

    /// <summary>An item that may go, below its category.</summary>
    Item,

    /// <summary>The <c>Not safe to delete</c> row: what the checks refused. Expands to a row for each category that refused something.</summary>
    Kept,

    /// <summary>A category under <c>Not safe to delete</c>, with the count it refused. Expands to its refused items.</summary>
    KeptCategory,

    /// <summary>An item the checks refused, with the reason.</summary>
    Refused,

    /// <summary>The <c>Paths not found</c> row: the configured paths of this system that do not exist. Expands to them.</summary>
    PathsNotFound,

    /// <summary>A configured path that does not exist, with the member of the configuration it is in.</summary>
    MissingPath,
}

/// <summary>The identity of a row: its kind and its key, a category's id, an item's path, or a missing path's member and path.</summary>
/// <param name="Kind">The kind of the row.</param>
/// <param name="Id">The key within the kind. Empty for the rows that are single, such as <c>Not safe to delete</c>.</param>
public readonly record struct CleanupRowKey(CleanupRowKind Kind, string Id);

/// <summary>What a row's box shows: none for a row that has no box, off, on, or some of its items ticked.</summary>
public enum CleanupBox
{
    /// <summary>The row has no box.</summary>
    None,

    /// <summary>Nothing is ticked.</summary>
    Off,

    /// <summary>Everything is ticked.</summary>
    On,

    /// <summary>Some of the items are ticked.</summary>
    Some,
}

/// <summary>
/// One row of the tab as the model shows it. The texts are the plain values; the explanation of a row is made by <see cref="CleanupTexts"/> when
/// the row is the cursor's.
/// </summary>
/// <param name="Key">The row's identity.</param>
/// <param name="Depth">0 for the top rows, 1 below them, 2 for the refused items below a category under <c>Not safe to delete</c>.</param>
/// <param name="Title">The category's title, the path, or the word of the row (<c>Not safe to delete</c>, <c>Paths not found</c>).</param>
/// <param name="Expandable">Whether the row has rows below it.</param>
/// <param name="Expanded">Whether those rows are shown.</param>
/// <param name="ShowPath">The path that Enter shows in a browser, or null when the row has none.</param>
/// <param name="Size">The bytes the row would free, or the size of a refused item, or null when there is none.</param>
/// <param name="Count">The number of items below the row, or null when the row does not count.</param>
/// <param name="LastUsedUtc">The newest time the category measures the item by, or null.</param>
/// <param name="Message">The category's message, when it has no items (a folder that is not there, for example).</param>
/// <param name="CannotBeRebuilt">Whether the category's items do not come back by themselves.</param>
/// <param name="CategoryId">The id of the category the row belongs to, or null.</param>
/// <param name="Reason">Why an item is left or refused. Null for none.</param>
/// <param name="Note">The explanation of a row that is not an item: a category's why, or the note of a kept or missing row.</param>
/// <param name="Cost">What deleting a category costs, or null.</param>
public sealed record CleanupRow(
    CleanupRowKey Key,
    int Depth,
    string Title,
    bool Expandable,
    bool Expanded,
    string? ShowPath,
    long? Size,
    int? Count,
    DateTime? LastUsedUtc,
    string? Message,
    bool CannotBeRebuilt,
    string? CategoryId,
    string? Reason,
    string? Note,
    string? Cost = null,
    bool PartialSize = false,
    string? Progress = null);
