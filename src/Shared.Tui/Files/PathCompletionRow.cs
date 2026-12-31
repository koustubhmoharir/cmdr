using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui.Files;

/// <summary>
/// The row of a suggested path, coloured as a name is in <see cref="FileListView"/>: the directory part in the normal foreground, the last segment in
/// the folder colour with its separator for a folder, or in the file colour for a file, with the extension in the colour of its category.
/// </summary>
internal static class PathCompletionRow
{
    private static readonly char[] Separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];

    /// <summary>
    /// The row of a path, which is a folder when it ends with a separator. The pieces fit the width: the directory part is cut in the middle so that the
    /// last segment stays whole, and a last segment that does not fit alone is cut at its end. The text of the row is the whole path.
    /// </summary>
    /// <param name="path">The suggested path or name.</param>
    /// <param name="width">The columns inside the popup.</param>
    /// <param name="normal">The normal attribute of the popup. Its foreground may be the terminal's default.</param>
    /// <param name="terminalDefaults">The terminal's default attribute, used when the background is transparent.</param>
    public static CompletionRow Of(string path, int width, Attribute normal, Attribute? terminalDefaults)
    {
        string shown = FileListText.Printable(path);
        bool folder = shown.Length > 0 && Separators.Contains(shown[^1]);

        // A separator that ends the path does not start a segment, so a root is all in the folder colour.
        int start = shown.Length > 1 ? shown.LastIndexOfAny(Separators, shown.Length - 2) + 1 : 0;
        string last = shown[start..];
        string directory = FilePaths.CutMiddle(shown[..start], width - TextWidth.Columns(last));
        string extension = folder ? string.Empty : FileCategories.ExtensionOf(last);

        Color background = normal.Background;
        Color name = folder ? PickerColors.FolderName(background, terminalDefaults) : PickerColors.Name(background, terminalDefaults);
        CompletionPiece[] whole =
        [
            new(directory, normal.Foreground),
            new(last[..^extension.Length], name),
            new(extension, FileCategoryColors.Of(FileCategories.Of(extension), background, terminalDefaults) ?? name),
        ];
        return new CompletionRow(path, Pieces: Cut(whole, width));
    }

    // The pieces cut to the width as one text, so that the ellipsis has the colour of the piece the text is cut in. Empty pieces are left out.
    private static List<CompletionPiece> Cut(CompletionPiece[] pieces, int width)
    {
        string text = string.Concat(pieces.Select(piece => piece.Text));
        string label = TextWidth.Truncate(text, width);
        int kept = TextWidth.Columns(text) > width ? Math.Max(0, label.Length - 1) : label.Length;
        var cut = new List<CompletionPiece>();
        int start = 0;
        foreach (CompletionPiece piece in pieces)
        {
            int end = start + piece.Text.Length;
            bool holdsEllipsis = label.Length > kept && kept >= start && kept < end;
            string part = label[Math.Min(start, kept)..Math.Min(end, kept)] + (holdsEllipsis ? label[kept..] : string.Empty);
            if (part.Length > 0) cut.Add(piece with { Text = part });
            start = end;
        }

        return cut;
    }
}
