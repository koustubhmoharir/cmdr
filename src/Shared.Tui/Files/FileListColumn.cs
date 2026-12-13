using Shared.Core;
using Terminal.Gui.Drawing;

namespace Shared.Tui.Files;

/// <summary>
/// A column of a <see cref="FileListView"/>, after the name. The name column is built in and is not one of these.
/// </summary>
/// <param name="Title">The header text.</param>
/// <param name="Sort">The sort column the header sorts by when clicked, or null when the column cannot be sorted by.</param>
/// <param name="Text">The text of the column for an entry. It may contain control characters, which the list shows as visible substitutes.</param>
/// <param name="RightAligned">Whether the text sits at the right edge of the column, as numbers do.</param>
/// <param name="MinWidth">The narrowest the column is, in columns. The header and its sort arrow always fit at least this wide.</param>
/// <param name="MaxWidth">The widest the column is, in columns. Longer text is cut with an ellipsis.</param>
/// <param name="Foreground">
/// The text colour of an entry in this column, given the list's normal foreground (already resolved to a real colour). Returning null uses the
/// normal foreground. The whole function may be null, which gives every entry the normal foreground.
/// </param>
/// <param name="NameWidthNeeded">
/// The narrowest the name may be while this column is shown. Layout drops the columns from the last one while the name would be narrower
/// than the last shown column needs.
/// </param>
/// <param name="HideWhenEmpty">Whether the column is left out while the text of every entry is empty, as a column of rare marks is.</param>
public sealed record FileListColumn(
    string Title,
    FolderSortColumn? Sort,
    Func<FolderEntry, string> Text,
    bool RightAligned,
    int MinWidth,
    int MaxWidth,
    Func<FolderEntry, Color, Color?>? Foreground,
    int NameWidthNeeded = FileListLayout.MinNameWidth,
    bool HideWhenEmpty = false);
