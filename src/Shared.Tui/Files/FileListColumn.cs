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
/// normal foreground. The whole function may be null, which gives every entry the normal foreground. Not used when <paramref name="Parts"/> is given.
/// </param>
/// <param name="NameWidthNeeded">
/// The narrowest the name may be while this column is shown. Layout drops the columns from the last one while the name would be narrower
/// than the last shown column needs.
/// </param>
/// <param name="HideWhenEmpty">Whether the column is left out while the text of every entry is empty, as a column of rare marks is.</param>
/// <param name="Menu">The menu the owner offers for a right click on the header, or null when the column has none.</param>
/// <param name="Parts">
/// The text of an entry in parts, each with its colour, given the colours the list draws with. The texts of the parts together are the <paramref name="Text"/>
/// of the entry, which is still the text measured. Null draws the text in one part, coloured by <paramref name="Foreground"/>.
/// </param>
public sealed record FileListColumn(
    string Title,
    FolderSortColumn? Sort,
    Func<FolderEntry, string> Text,
    bool RightAligned,
    int MinWidth,
    int MaxWidth,
    Func<FolderEntry, Color, Color?>? Foreground,
    int NameWidthNeeded = FileListLayout.MinNameWidth,
    bool HideWhenEmpty = false,
    FileListColumnMenu? Menu = null,
    Func<FolderEntry, FileListColors, IReadOnlyList<FileListPart>>? Parts = null)
{
    // The parts an entry is drawn in: the given parts, or the text in one part with the column's colour.
    internal IReadOnlyList<FileListPart> PartsOf(FolderEntry entry, FileListColors colors) =>
        Parts is { } parts ? parts(entry, colors) : [new FileListPart(Text(entry), Foreground?.Invoke(entry, colors.Normal))];
}

/// <summary>The colours a list draws with, for the columns that colour their text to match. They suit the terminal's background.</summary>
/// <param name="Normal">The normal foreground, resolved to a real colour.</param>
/// <param name="FileName">The colour of file names.</param>
/// <param name="FolderName">The colour of folder names.</param>
/// <param name="Match">The colour of the characters a find matched in a name.</param>
public readonly record struct FileListColors(Color Normal, Color FileName, Color FolderName, Color Match)
{
    /// <summary>The colour of the entry's name.</summary>
    public Color NameOf(FolderEntry entry) => entry.IsFolder ? FolderName : FileName;
}

/// <summary>A piece of the text of a column, with its colour. A null colour is the normal foreground.</summary>
/// <param name="Text">The text of the piece.</param>
/// <param name="Foreground">The colour of the piece, or null for the normal foreground.</param>
/// <param name="KeepsWeight">
/// Whether the piece is drawn in regular weight even on the cursor's row, whose text is bold. A bold colour looks brighter, so a colour that must
/// stay as it is (such as a date's) keeps its weight.
/// </param>
public readonly record struct FileListPart(string Text, Color? Foreground, bool KeepsWeight = false);

/// <summary>The columns whose owner offers a menu for a right click on the header, and the format the menu changes.</summary>
public enum FileListColumnMenu
{
    /// <summary>The Name header: what the list is sorted by. It is the header of the name, not of a column.</summary>
    Sort,

    /// <summary>The Size column: its unit.</summary>
    Size,

    /// <summary>The Modified column: its format.</summary>
    Modified,

    /// <summary>The Mode column: its format.</summary>
    Mode,
}
