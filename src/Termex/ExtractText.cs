using System.Globalization;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Termex;

/// <summary>The colour role of a piece of the extract dialog's text.</summary>
internal enum ExtractPart { Plain, Name, FolderName, Count, Section, Muted, Warning, Field }

/// <summary>
/// A piece of a line of the extract dialog. A <see cref="ExtractPart.Field"/> piece is the space that a text field is drawn over, and its text is
/// blanks of the field's width.
/// </summary>
internal readonly record struct ExtractPiece(string Text, ExtractPart Part, bool Bold = false);

/// <summary>
/// The text of the extract dialog: what an archive holds, the layouts it offers, and the lines of the dialog. The lines are made of pieces, so that
/// the parts have their colours and the names are shortened to fit. Everything but <see cref="Draw"/> is pure.
/// </summary>
internal static class ExtractText
{
    /// <summary>The width of the mark of a layout row, "(•) ".</summary>
    internal const int MarkWidth = 4;

    /// <summary>The column where the name field of the new folder starts: the mark, "target/" and "[".</summary>
    internal const int NameColumn = MarkWidth + 8;

    /// <summary>The column where the target field starts, after "Target location: [".</summary>
    internal const int TargetColumn = 18;

    private const string TargetWord = "target/";

    /// <summary>True for an archive of one file, which has no top-level folder: its default layout puts it in a folder of its own name only when asked.</summary>
    internal static bool OneFile(ArchiveContents contents) => contents.TopLevelDirectory is null && contents.DirectItems == 1 && contents.FileCount == 1;

    /// <summary>The layouts the archive offers, in the order of the dialog. Without a top-level folder there is no layout that keeps one.</summary>
    internal static IReadOnlyList<ArchiveLayout> Offered(ArchiveContents contents) =>
        contents.TopLevelDirectory is null
            ? [ArchiveLayout.NewFolder, ArchiveLayout.AsIs]
            : [ArchiveLayout.AsIs, ArchiveLayout.Contents, ArchiveLayout.NewFolder];

    /// <summary>The layout chosen when the dialog opens.</summary>
    internal static ArchiveLayout Default(ArchiveContents contents) =>
        contents.TopLevelDirectory is null && !OneFile(contents) ? ArchiveLayout.NewFolder : ArchiveLayout.AsIs;

    /// <summary>The count of items, in the singular for one, with thousands separators.</summary>
    internal static string Items(int count) => count == 1 ? "1 item" : $"{count.ToString("N0", CultureInfo.InvariantCulture)} items";

    /// <summary>The count of items as the layouts draw it, in angle brackets.</summary>
    internal static string Angled(int count) => $"<{Items(count)}>";

    /// <summary>The line that says how many entries an extraction leaves out, or nothing when it leaves none.</summary>
    internal static IReadOnlyList<ExtractPiece> Refused(int count) =>
        count == 0
            ? []
            : [new(count == 1 ? "1 entry will be left out because it is unsafe or not supported" : $"{count.ToString("N0", CultureInfo.InvariantCulture)} entries will be left out because they are unsafe or not supported", ExtractPart.Warning)];

    /// <summary>The line of a problem with the target or the name, in the warning colour, or nothing when there is no problem.</summary>
    internal static IReadOnlyList<ExtractPiece> Problem(string? message) =>
        message is null ? [] : [new(TextWidth.Clean(message), ExtractPart.Warning)];

    /// <summary>The heading above the layouts.</summary>
    internal static IReadOnlyList<ExtractPiece> Heading() => [new("Choose layout", ExtractPart.Section, true)];

    /// <summary>The line of the target: its label, and the field that the dialog draws over the rest of the line.</summary>
    internal static IReadOnlyList<ExtractPiece> TargetRow(int width) =>
        [new("Target location:", ExtractPart.Section, true), new(" [", ExtractPart.Plain), new(Blanks(width - TargetColumn - 1), ExtractPart.Field), new("]", ExtractPart.Plain)];

    /// <summary>
    /// The first line: the archive's name, what it holds, and its top-level folder when it has one. The names are shortened in the middle so that the
    /// count stays in view, and a read that has not ended says so.
    /// </summary>
    /// <param name="contents">What the archive holds, or null while it is read.</param>
    /// <param name="fileName">The archive's file name.</param>
    /// <param name="width">The columns the line may take.</param>
    internal static IReadOnlyList<ExtractPiece> Summary(ArchiveContents? contents, string fileName, int width)
    {
        string name = TextWidth.Clean(fileName);
        if (contents is null)
        {
            return [new("Reading ", ExtractPart.Plain), new(Cut(name, width - Cols("Reading ", "…")), ExtractPart.Name, true), new("…", ExtractPart.Plain)];
        }

        if (contents.DirectItems == 0)
        {
            return [new(Cut(name, width - Cols(" contains no items")), ExtractPart.Name, true), new(" contains no items", ExtractPart.Plain)];
        }

        string items = Items(contents.DirectItems);
        if (contents.TopLevelDirectory is { } top)
        {
            string folder = TextWidth.Clean(top);
            int room = width - Cols(" contains ", "directory:", " ", " with ", items);
            (string shownName, string shownFolder) = Share(name, folder, room);
            return
            [
                new(shownName, ExtractPart.Name, true),
                new(" contains ", ExtractPart.Plain),
                new("directory:", ExtractPart.Plain, true),
                new(" ", ExtractPart.Plain),
                new(shownFolder, ExtractPart.FolderName, true),
                new(" with ", ExtractPart.Plain),
                new(items, ExtractPart.Count, true),
            ];
        }

        int roomForName = width - Cols(" contains ", items, " without a top-level directory");
        return
        [
            new(Cut(name, roomForName), ExtractPart.Name, true),
            new(" contains ", ExtractPart.Plain),
            new(items, ExtractPart.Count, true),
            new(" without a top-level directory", ExtractPart.Warning),
        ];
    }

    /// <summary>The columns of the name field of the new folder: its name plus four, and never more than the row leaves.</summary>
    /// <param name="stem">The name the field starts with.</param>
    /// <param name="items">The items the layouts count.</param>
    /// <param name="width">The columns of the dialog's content.</param>
    internal static int NameFieldWidth(string stem, int items, int width)
    {
        int room = width - MarkWidth - Cols(TargetWord, "[", "]", "/", Angled(items));
        return Math.Max(1, Math.Min(TextWidth.Columns(stem) + 4, room));
    }

    /// <summary>The name a new folder starts with: the archive's name without its extension, as a clean text.</summary>
    internal static string Stem(string fileName) => TextWidth.Clean(ArchiveNames.Stem(fileName));

    /// <summary>
    /// One layout, without its mark: the target, then the folders and the count. The new folder's field is a <see cref="ExtractPart.Field"/> piece of
    /// the width given by <see cref="NameFieldWidth"/>.
    /// </summary>
    internal static IReadOnlyList<ExtractPiece> Layout(ArchiveLayout layout, ArchiveContents contents, string fileName, int width)
    {
        int available = width - MarkWidth;
        string angled = Angled(contents.DirectItems);
        if (layout == ArchiveLayout.NewFolder)
        {
            int field = NameFieldWidth(Stem(fileName), contents.DirectItems, width);
            return
            [
                new(TargetWord, ExtractPart.Muted),
                new("[", ExtractPart.Plain),
                new(Blanks(field), ExtractPart.Field),
                new("]", ExtractPart.Plain),
                new("/", ExtractPart.Muted),
                new(angled, ExtractPart.Count, true),
            ];
        }

        if (layout == ArchiveLayout.AsIs && contents.TopLevelDirectory is { } top)
        {
            string folder = Cut(TextWidth.Clean(top), available - Cols(TargetWord, "/", angled));
            return
            [
                new(TargetWord, ExtractPart.Muted),
                new(folder, ExtractPart.FolderName, true),
                new("/", ExtractPart.Muted),
                new(angled, ExtractPart.Count, true),
            ];
        }

        return [new(TargetWord, ExtractPart.Muted), new(angled, ExtractPart.Count, true)];
    }

    /// <summary>
    /// Draws pieces from a column of a row of <paramref name="view"/>, clipped to <paramref name="width"/> columns. Bold is drawn only when
    /// <paramref name="allowBold"/> is set, so that a layout that is not chosen has no bold.
    /// </summary>
    internal static void Draw(View view, IReadOnlyList<ExtractPiece> pieces, int column, int row, int width, bool allowBold = true)
    {
        Attribute normal = view.GetAttributeForRole(VisualRole.Normal);
        Color background = normal.Background;
        Attribute? defaults = view.App?.Driver?.DefaultAttribute;
        int left = width - column;
        view.Move(column, row);
        foreach (ExtractPiece piece in pieces)
        {
            if (left <= 0) { break; }

            string shown = TextWidth.Truncate(piece.Text, left);
            bool bold = allowBold && piece.Bold;
            view.SetAttribute(new Attribute(ColorOf(piece.Part, background, defaults, normal), background, bold ? normal.Style | TextStyle.Bold : normal.Style));
            view.AddStr(shown);
            left -= TextWidth.Columns(shown);
        }

        view.SetAttribute(normal);
        if (left > 0) { view.AddStr(new string(' ', left)); }
    }

    private static Color ColorOf(ExtractPart part, Color background, Attribute? defaults, Attribute normal) => part switch
    {
        ExtractPart.Name => PickerColors.Name(background, defaults),
        ExtractPart.FolderName => PickerColors.FolderName(background, defaults),
        ExtractPart.Count => PickerColors.Count(background, defaults),
        ExtractPart.Section => PickerColors.Section,
        ExtractPart.Muted => PickerColors.Directory,
        ExtractPart.Warning => PickerColors.Match(background, defaults),
        _ => normal.Foreground,
    };

    // The two names of one line share the room: each gets half, and a name that is shorter than its half gives the rest to the other.
    private static (string First, string Second) Share(string first, string second, int room)
    {
        room = Math.Max(0, room);
        int firstWidth = TextWidth.Columns(first);
        int secondWidth = TextWidth.Columns(second);
        if (firstWidth + secondWidth <= room) { return (first, second); }

        int firstRoom = room / 2;
        int secondRoom = room - firstRoom;
        if (firstWidth < firstRoom) { secondRoom = room - firstWidth; }
        else if (secondWidth < secondRoom) { firstRoom = room - secondWidth; }

        return (Cut(first, firstRoom), Cut(second, secondRoom));
    }

    private static string Cut(string text, int columns) => columns <= 0 ? string.Empty : FilePaths.CutMiddle(text, columns);

    private static int Cols(params string[] texts) => texts.Sum(TextWidth.Columns);

    private static string Blanks(int columns) => new(' ', Math.Max(1, columns));
}
