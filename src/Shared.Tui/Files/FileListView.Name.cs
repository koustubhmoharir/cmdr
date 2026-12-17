using System.Globalization;
using System.Text;
using Shared.Core;

namespace Shared.Tui.Files;

/// <summary>
/// The name of the rows as they are drawn: the indent of the depth, the glyph of a directory row, the bullet of a pinned row, the icon, the directory
/// part and the name. Each character has a tone, which gives its colour, and whether it is a matched character of the search (see <see cref="FindRows"/>).
/// </summary>
/// <remarks>
/// A plain listing draws the same as before: its name is one piece, with the colour of its entry. In a search the directory part and a
/// directory row's name are in the folder colour, the file name in the file colour, and the matched characters are bold and underlined.
/// </remarks>
public sealed partial class FileListView
{
    // The tone of a character of a name: plain for the indent, the folder colour for a folder's part, and the file colour for a file's part. A dim tone
    // is the secondary text of a row, such as a file's count of matching lines and a line's number. The text tone is the normal foreground, for a
    // line's text. The bullet of a pinned row has the repository colour.
    private enum NameTone
    {
        Plain,
        Folder,
        File,
        Dim,
        Text,
        Pin,
    }

    // A name as drawn: its text, and the tone and the match of each character of it.
    private sealed record NameLine(string Text, IReadOnlyList<NameTone> Tones, IReadOnlyList<bool> Matched);

    // The name of a row as drawn after the gutter. The icon and the name take the entry's tone. The directory part takes the folder tone, and so does the
    // glyph of a directory row, which is a triangle, pointing down when the row is expanded and right when it is collapsed. A pinned row has its bullet
    // after the glyph, before the icon.
    private NameLine NameLineOf(int row)
    {
        FindRow found = _shown[row];
        FolderEntry entry = found.Entry;
        NameTone nameTone = entry.IsFolder ? NameTone.Folder : NameTone.File;
        var matches = new HashSet<int>(found.Matched);
        var text = new StringBuilder();
        var tones = new List<NameTone>();
        var matched = new List<bool>();

        // Adds a piece of the name. Its characters are matched when they are at the given place in the directory part and the name, when it has one.
        void Add(string piece, NameTone tone, int start)
        {
            string shown = FileListText.Printable(piece);
            for (int i = 0; i < shown.Length; i++)
            {
                text.Append(shown[i]);
                tones.Add(tone);
                matched.Add(start >= 0 && matches.Contains(start + i));
            }
        }

        Add(new string(' ', 2 * found.Depth), NameTone.Plain, -1);
        if (found.IsDirectory)
        {
            // A Given session that shows every row expanded draws the expanded glyph, whatever rows its collapsed set holds.
            Add(!_expandAll && _collapsed.Contains(entry.FullPath) ? "▸ " : "▾ ", NameTone.Folder, -1);
        }

        if (found.Pinned)
        {
            Add("• ", NameTone.Pin, -1);
        }

        if (UseNerdIcons)
        {
            Add(_icons.GetIconWithOptionalSpace(entry.IsFolder ? Files.DirectoryInfo.New(entry.FullPath) : Files.FileInfo.New(entry.FullPath)), nameTone, -1);
        }

        Add(found.Directory, NameTone.Folder, 0);
        Add(found.Name, nameTone, found.Directory.Length);
        if (found.LineCount > 0)
        {
            Add("  ", nameTone, -1);
            Add(found.LineCount.ToString(CultureInfo.InvariantCulture), NameTone.Dim, -1);
        }

        return new NameLine(text.ToString(), tones, matched);
    }

    // The name as drawn after the gutter, which is what FitName measures.
    private string NameCell(int row) => NameLineOf(row).Text;
}
