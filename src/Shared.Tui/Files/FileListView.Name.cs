using System.Globalization;
using System.Text;
using Shared.Core;

namespace Shared.Tui.Files;

/// <summary>
/// The name of the rows as they are drawn: the indent of the depth, the glyph of a directory row, the icon, the label of a
/// header, the directory part and the name. Each character has a tone, which gives its colour, and whether it is a matched character: of the search (see
/// <see cref="FindRows"/>), or of a typed prefix (see <see cref="NameTypeAhead"/>).
/// </summary>
/// <remarks>
/// <para>
/// A plain listing draws the same as before: its name is one piece, with the colour of its entry. In a search only the last part of a name is in the
/// colour of its entry (the folder colour for a folder, the file colour for a file): the label and the parent folders, such as the directory part of
/// a file, are in the normal foreground. The label of a header is in the label colour, bold. The matched characters take the match colour, in bold,
/// whatever their part.
/// </para>
/// <para>
/// The extension of a file (the last dot and what follows it) is in the colour of its category (see <see cref="FileCategoryColors"/>), so the kind of
/// file shows in the name. A folder's name has no extension, and an extension no category lists is in the file colour, as is the rest of the name.
/// </para>
/// <para>
/// The last part of a symbolic link's name, stem and extension, is underlined, for a file and a folder. A broken link's is also in
/// <see cref="PickerColors.Missing"/>, in place of its file and category colours. Matched characters keep the match colour.
/// </para>
/// </remarks>
public sealed partial class FileListView
{
    // The tone of a character of a name: plain for the indent, the folder colour for a folder's part, and the file colour for a file's part. The
    // extension of a file has the extension tone, which takes its category's colour. A dim tone is the secondary text of a row, such as a file's count of
    // matching lines and a line's number. The text tone is the normal foreground, for a line's text. The label of a header has
    // the section colour.
    private enum NameTone
    {
        Plain,
        Folder,
        File,
        Extension,
        Dim,
        Text,
        Section,
    }

    // A name as drawn: its text, and the tone and the match of each character of it, and the category of its extension, which the extension's colour
    // is by (see FileCategoryColors). The category is Other for a folder, and for a name with no extension. A link's last part is the characters in
    // LinkPart, which is empty for an entry that is not a link.
    private sealed record NameLine(
        string Text,
        IReadOnlyList<NameTone> Tones,
        IReadOnlyList<bool> Matched,
        FileCategory Category,
        (int Start, int End) LinkPart,
        bool Broken);

    // The name of a row as drawn after the gutter. The icon and the last part of the name take the entry's tone, except the extension of a file, which
    // takes the extension tone, so that its category's colour shows. The label, the directory part and the parent folders of the name are in the normal
    // foreground, so that the folder or file is what stands out. The glyph of a directory row is a triangle, pointing down when the row is expanded and
    // right when it is collapsed, and it takes the folder tone. The directory part of a row
    // that does not fit the width is cut in the middle, so that its start and its name stay visible, and the name is cut at its end only when it does not
    // fit alone (see FilePaths.CutMiddle). A header with no folder has no entry, and no icon.
    private NameLine NameLineOf(int row, int width)
    {
        FindRow found = _shown[row];
        FolderEntry? entry = found.Entry;
        NameTone nameTone = entry is { IsFolder: true } ? NameTone.Folder : NameTone.File;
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
            Add(CollapsedSetOf(found.IsGiven).Contains(FindRows.CollapseKey(found)) ? "▸ " : "▾ ", NameTone.Folder, -1);
        }

        if (UseNerdIcons && entry is not null)
        {
            Add(_icons.GetIconWithOptionalSpace(entry.IsFolder ? Files.DirectoryInfo.New(entry.FullPath) : Files.FileInfo.New(entry.FullPath)), nameTone, -1);
        }

        Add(found.Label, NameTone.Section, -1);

        // The directory part is the text before the name: the row's directory and the parent folders of its name, which is the part that is cut.
        int parents = ParentsLength(found.Name);
        string last = found.Name[parents..];
        string directory = FileListText.Printable(found.Directory + found.Name[..parents]);

        // The characters of a typed prefix are matched ones too, at the start of the last part, which is the entry's name in a row that can match it.
        if (MatchesTyped(row) && _typeAhead.Matches(last))
        {
            matches.UnionWith(Enumerable.Range(directory.Length, _typeAhead.Prefix.Length));
        }

        int room = width - TextWidth.Columns(text.ToString()) - TextWidth.Columns(FileListText.Printable(last));
        string kept = FilePaths.CutMiddle(directory, room, out int head, out int tail);
        for (int k = 0; k < kept.Length; k++)
        {
            // A character of the cut text is the character of the directory it keeps, or none for the ellipsis between the head and the tail.
            int source = k < head ? k : k >= kept.Length - tail ? directory.Length - (kept.Length - k) : -1;
            text.Append(kept[k]);
            tones.Add(NameTone.Text);
            matched.Add(source >= 0 && matches.Contains(source));
        }

        // Only a file's extension takes its category's colour. Its stem, the icon and the line count keep the entry's tone. A name with no extension has an
        // empty extension, which adds nothing.
        string extension = entry is { IsFolder: false } ? FileCategories.ExtensionOf(last) : string.Empty;
        int stem = last.Length - extension.Length;
        int linkStart = text.Length;
        Add(last[..stem], nameTone, directory.Length);
        Add(extension, NameTone.Extension, directory.Length + stem);
        EntryLink link = entry?.Link ?? EntryLink.None;
        (int, int) linkPart = link == EntryLink.None ? (0, 0) : (linkStart, text.Length);
        if (found.LineCount > 0)
        {
            Add("  ", nameTone, -1);
            Add(found.LineCount.ToString(CultureInfo.InvariantCulture), NameTone.Dim, -1);
        }

        return new NameLine(text.ToString(), tones, matched, FileCategories.Of(extension), linkPart, link == EntryLink.Broken);
    }

    // The name as drawn after the gutter when there is room for all of it, which is what FitName measures.
    private string NameCell(int row) => NameLineOf(row, int.MaxValue).Text;

    // The length of the parent folders of a name, which are the part up to and including its last separator. A separator that ends the name does not
    // count, so that the name of a row that is only a separator, such as the root, is all in the folder's tone.
    private static int ParentsLength(string name) => name.Length > 1 ? name.LastIndexOf('/', name.Length - 2) + 1 : 0;
}
