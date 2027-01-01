using System.Globalization;
using System.Reflection;
using System.Text;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Editor;
using Terminal.Gui.Editor.Document;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Termex;

/// <summary>What a preview reads of a file: the text shown, and the file's state, for the checks of a later one.</summary>
/// <param name="FilePath">The full path of the file.</param>
/// <param name="Text">The text of the part read, decoded and without the line break that ends a cut part.</param>
/// <param name="Cut">Whether the file is larger than the part read.</param>
/// <param name="Length">The length of the file in bytes, when it was read.</param>
/// <param name="Modified">The last write time of the file in UTC, when it was read.</param>
/// <param name="Layout">The display of the text, with its long lines cut.</param>
internal sealed record PreviewFile(string FilePath, string Text, bool Cut, long Length, DateTime Modified, PreviewLayout Layout)
{
    /// <summary>The full path of the target when the path is a symbolic link, else null.</summary>
    public string? LinkTarget { get; init; }

    /// <summary>
    /// Whether <see cref="Text"/> is not the file's but a message that says why a link cannot be previewed. It has no line numbers or highlighting,
    /// always wraps, and its status counts no lines.
    /// </summary>
    public bool IsMessage { get; init; }
}

/// <summary>The result of a read: the file when it can be previewed, else the reason for the message.</summary>
/// <param name="File">The file read, or null.</param>
/// <param name="Refusal">The reason the file cannot be previewed, for the user, or null.</param>
internal sealed record PreviewRead(PreviewFile? File, string? Refusal);

/// <summary>A match of a search in a file: the query, and the line and column of the match in the file's own text.</summary>
/// <param name="Query">The query that found the match.</param>
/// <param name="Line">The file's line of the match, counted from 1.</param>
/// <param name="Column">The column of the match in the file's line, counted from 0 in UTF-16 units.</param>
internal sealed record FilePlace(SearchQuery Query, int Line, int Column);

/// <summary>
/// The display of a text: its lines, with each line over <see cref="PreviewText.PieceLength"/> characters cut into pieces. For each display line
/// the file's own line number and the characters of that line before the piece are kept, and the display offsets of the breaks that were
/// inserted, so that the status and the copies can be read back in the file's terms.
/// </summary>
/// <param name="Display">The text shown, with a line break after each display line.</param>
/// <param name="FileLineOfLine">The file's line number (from 1) of each display line.</param>
/// <param name="ColumnBaseOfLine">The number of characters of its file line that come before each display line.</param>
/// <param name="BreakOffsets">The offsets in <paramref name="Display"/> of the breaks that were inserted, in order.</param>
/// <param name="FileLineCount">The number of lines of the file's text, as the file has them.</param>
internal sealed record PreviewLayout(string Display, int[] FileLineOfLine, int[] ColumnBaseOfLine, int[] BreakOffsets, int FileLineCount);

/// <summary>
/// The pure parts of the file preview: which part of a file is read, how its long lines are cut for the display, what the display maps back to,
/// and the copy of a selection. Pure apart from the file read in <see cref="ReadFile"/>.
/// </summary>
internal static class PreviewText
{
    /// <summary>The most a preview reads of a file, in bytes. A larger file is shown up to its last complete line inside this many bytes.</summary>
    internal const int LimitBytes = 1024 * 1024;

    /// <summary>The longest line piece the display shows. A line over this many characters is cut into pieces of at most this many.</summary>
    internal const int PieceLength = 4_000;

    /// <summary>
    /// Lays out a text for the display. A line of at most <see cref="PieceLength"/> characters is one display line. A longer line is cut into
    /// pieces, each the longest run of text elements that fits, so that no piece splits a surrogate pair or a grapheme; a single element longer
    /// than a piece is cut before its surrogate pair when it has one.
    /// </summary>
    /// <param name="text">The text, with line breaks of <c>\n</c>, <c>\r\n</c>. A <c>\r</c> at a line's end is part of the line.</param>
    internal static PreviewLayout Layout(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var display = new StringBuilder(text.Length + 16);
        var fileLines = new List<int>();
        var columns = new List<int>();
        var breaks = new List<int>();
        int line = 1;
        int start = 0;
        while (true)
        {
            int end = text.IndexOf('\n', start);
            if (end < 0)
            {
                end = text.Length;
            }

            AppendLine(text, start, end, line, display, fileLines, columns, breaks);
            if (end == text.Length)
            {
                break;
            }

            display.Append('\n');
            start = end + 1;
            line++;
        }

        // The empty line after a final line break counts, as it does in the editors, since the cursor can stand on it.
        return new PreviewLayout(display.ToString(), fileLines.ToArray(), columns.ToArray(), breaks.ToArray(), line);
    }

    // The pieces of one file line, each a display line. A break between two pieces is an inserted one, and is recorded.
    private static void AppendLine(
        string text, int start, int end, int line, StringBuilder display, List<int> fileLines, List<int> columns, List<int> breaks)
    {
        int piece = start;
        while (true)
        {
            int pieceEnd = PieceEnd(text, piece, end, PieceLength);
            fileLines.Add(line);
            columns.Add(piece - start);
            display.Append(text, piece, pieceEnd - piece);
            if (pieceEnd >= end)
            {
                return;
            }

            breaks.Add(display.Length);
            display.Append('\n');
            piece = pieceEnd;
        }
    }

    /// <summary>
    /// The end of the piece that starts at a position: the longest run of text elements from the start that is at most
    /// <paramref name="maxLength"/> characters, and ends no later than the line. A piece never ends inside a surrogate pair or a grapheme cluster.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="start">The position where the piece starts.</param>
    /// <param name="lineEnd">The end of the line the piece is in.</param>
    /// <param name="maxLength">The most characters a piece has.</param>
    internal static int PieceEnd(string text, int start, int lineEnd, int maxLength)
    {
        int limit = start + maxLength;
        if (limit >= lineEnd)
        {
            return lineEnd;
        }

        int end = start;
        while (end < limit)
        {
            int length = StringInfo.GetNextTextElementLength(text.AsSpan(end, lineEnd - end));
            if (end + length > limit)
            {
                break;
            }

            end += length;
        }

        if (end > start)
        {
            return end;
        }

        // A single text element is longer than the piece: the piece ends before a surrogate pair that the limit would split.
        return limit - 1 > start && char.IsHighSurrogate(text[limit - 1]) && char.IsLowSurrogate(text[limit]) ? limit - 1 : limit;
    }

    /// <summary>
    /// The text of a selection of the display, without the breaks that were inserted into it, so that a copy holds the file's own text.
    /// </summary>
    /// <param name="display">The display text.</param>
    /// <param name="start">The first offset of the selection.</param>
    /// <param name="end">The offset after the selection.</param>
    /// <param name="breaks">The offsets of the inserted breaks, in order.</param>
    internal static string Copy(string display, int start, int end, IReadOnlyList<int> breaks)
    {
        var copy = new StringBuilder(Math.Max(0, end - start));
        int next = 0;
        for (int offset = start; offset < end; offset++)
        {
            while (next < breaks.Count && breaks[next] < offset)
            {
                next++;
            }

            if (next < breaks.Count && breaks[next] == offset)
            {
                continue;
            }

            copy.Append(display[offset]);
        }

        return copy.ToString();
    }

    /// <summary>
    /// The display line and the column in it of a file's line and column, the piece of a long line that holds the column. False when the line is not
    /// in the layout, which is so when the file is cut before it. A column past the end of the line's last piece is kept in that piece.
    /// </summary>
    /// <param name="layout">The layout of the text.</param>
    /// <param name="line">The file's line, counted from 1.</param>
    /// <param name="column">The column in the file's line, counted from 0 in UTF-16 units.</param>
    /// <param name="displayLine">The index of the display line, counted from 0.</param>
    /// <param name="displayColumn">The column in that display line.</param>
    internal static bool TryDisplayLine(PreviewLayout layout, int line, int column, out int displayLine, out int displayColumn)
    {
        int found = -1;
        int wanted = Math.Max(0, column);
        for (int i = 0; i < layout.FileLineOfLine.Length; i++)
        {
            if (layout.FileLineOfLine[i] < line)
            {
                continue;
            }

            if (layout.FileLineOfLine[i] > line || layout.ColumnBaseOfLine[i] > wanted)
            {
                break;
            }

            found = i;
        }

        displayLine = found;
        displayColumn = found < 0 ? 0 : wanted - layout.ColumnBaseOfLine[found];
        return found >= 0;
    }

    /// <summary>
    /// The number of bytes of a file's bytes that form the part shown. A file that was read to its end is all of them. A file that is larger
    /// is cut after its last line break, not counting the break and a carriage return before it, and when it has no line break, at the limit,
    /// before a character that the limit would split. A UTF-16 file is cut on a unit, and never before a surrogate pair's low half.
    /// </summary>
    /// <param name="bytes">The bytes read, which start with the byte order mark, if any.</param>
    /// <param name="truncated">Whether the file is larger than the bytes read.</param>
    internal static int PartLength(ReadOnlySpan<byte> bytes, bool truncated)
    {
        if (!truncated)
        {
            return bytes.Length;
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return CutUtf16(bytes, 2, bigEndian: false);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return CutUtf16(bytes, 2, bigEndian: true);
        }

        int bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        return CutUtf8(bytes, bom);
    }

    private static int CutUtf8(ReadOnlySpan<byte> bytes, int bom)
    {
        if (bytes.Length <= bom)
        {
            return bytes.Length;
        }

        int newline = bytes.LastIndexOf((byte)'\n');
        if (newline >= bom)
        {
            return newline > bom && bytes[newline - 1] == '\r' ? newline - 1 : newline;
        }

        // The last character may be cut by the limit: it is dropped when its lead byte says it has more bytes than were read.
        int lead = bytes.Length - 1;
        while (lead > bom && (bytes[lead] & 0xC0) == 0x80)
        {
            lead--;
        }

        return lead + SequenceLength(bytes[lead]) > bytes.Length ? lead : bytes.Length;
    }

    private static int CutUtf16(ReadOnlySpan<byte> bytes, int bom, bool bigEndian)
    {
        int units = (bytes.Length - bom) / 2;
        for (int unit = units - 1; unit >= 0; unit--)
        {
            int at = bom + (2 * unit);
            if (Unit(bytes, at, bigEndian) == '\n')
            {
                return at > bom && Unit(bytes, at - 2, bigEndian) == '\r' ? at - 2 : at;
            }
        }

        int end = bom + (2 * units);
        if (end - 2 >= bom && Unit(bytes, end - 2, bigEndian) is >= 0xD800 and <= 0xDBFF)
        {
            end -= 2;
        }

        return end;
    }

    private static int Unit(ReadOnlySpan<byte> bytes, int at, bool bigEndian) =>
        bigEndian ? (bytes[at] << 8) | bytes[at + 1] : (bytes[at + 1] << 8) | bytes[at];

    // The number of bytes of the UTF-8 sequence that a lead byte starts. A byte that is not a lead byte counts as one.
    private static int SequenceLength(byte lead) => lead switch
    {
        < 0xC0 => 1,
        < 0xE0 => 2,
        < 0xF0 => 3,
        _ => 4,
    };

    /// <summary>
    /// Whether a path names a regular file: it exists, and is not known to be a FIFO, socket or device (see <see cref="SpecialFile"/>).
    /// </summary>
    /// <param name="path">The full path.</param>
    internal static bool IsRegularFile(string path) => File.Exists(path) && !SpecialFile.IsKnownNotRegular(path);

    /// <summary>The message of a link whose links form a loop.</summary>
    /// <param name="path">The full path of the link.</param>
    internal static string LoopMessage(string path) => $"{Path.GetFileName(path)} is a broken link: its links form a loop.";

    /// <summary>
    /// The length and last write time of what a path names, which are those of the target for a link, so that a preview can tell whether it changed.
    /// Null when nothing is at the path. A link whose target is not a file that can be looked at has a state that no file has.
    /// </summary>
    /// <param name="path">The full path.</param>
    internal static (long Length, DateTime Modified)? DiskState(string path)
    {
        if (SymbolicLinks.TargetOf(path) is { } target)
        {
            return StateOf(target) ?? (-1, default);
        }

        return StateOf(path);
    }

    private static (long Length, DateTime Modified)? StateOf(string path)
    {
        var info = new FileInfo(path);
        try
        {
            return info.Exists ? (info.Length, info.LastWriteTimeUtc) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads the part of a file that a preview shows, and decodes it as the text editor does. The file is checked to be regular before it is
    /// opened, since opening a FIFO would block. Nothing is read beyond the limit. A symbolic link is read by its own path and keeps its target; when
    /// it cannot be previewed, for whatever reason, what is read is a message that says why (see <see cref="PreviewFile.IsMessage"/>).
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="cancellation">Stops the read.</param>
    internal static PreviewRead ReadFile(string path, CancellationToken cancellation)
    {
        EntryLink link = SymbolicLinks.KindOf(path);
        return link != EntryLink.None && SymbolicLinks.TargetOf(path) is { } target
            ? ReadLink(path, target, link, cancellation)
            : ReadPath(path, cancellation);
    }

    private static PreviewRead ReadLink(string path, string target, EntryLink link, CancellationToken cancellation)
    {
        string name = Path.GetFileName(path);
        if (link == EntryLink.Broken)
        {
            return Message(path, target, SymbolicLinks.IsLoop(path) ? LoopMessage(path) : $"{name} is a broken link: {target} does not exist.");
        }

        try
        {
            if (Directory.Exists(path) || SpecialFile.IsKnownNotRegular(path))
            {
                return Message(path, target, $"{name} is a link to {target}, which is not a regular file, so it cannot be previewed.");
            }

            // Taken before the read, so that a change while reading is seen by the next check.
            (long Length, DateTime Modified) state = DiskState(path) ?? (-1, default);
            PreviewRead read = ReadPath(path, cancellation);
            return read.File is { } file
                ? new PreviewRead(file with { LinkTarget = target, Length = state.Length, Modified = state.Modified }, null)
                : Message(path, target, read.Refusal ?? $"{name} cannot be previewed.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Message(path, target, $"{name} cannot be read: {ex.Message}");
        }
    }

    // The message holds file names, so it is cleaned as a path that is shown is.
    private static PreviewRead Message(string path, string target, string message)
    {
        string shown = TextWidth.Clean(message);
        return new PreviewRead(new PreviewFile(path, shown, false, 0, default, Layout(shown)) { LinkTarget = target, IsMessage = true }, null);
    }

    private static PreviewRead ReadPath(string path, CancellationToken cancellation)
    {
        string name = Path.GetFileName(path);
        if (!File.Exists(path))
        {
            return new PreviewRead(null, $"{name} does not exist.");
        }

        if (!IsRegularFile(path))
        {
            return new PreviewRead(null, $"{name} is not a regular file, so it cannot be previewed.");
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return ReadStream(stream, path, stream.Length, File.GetLastWriteTimeUtc(path), cancellation);
    }

    /// <summary>
    /// Reads the part of a stream that a preview shows, and decodes it as the text editor does. This is the read of <see cref="ReadFile"/>, for a
    /// content that is not a file on the disk, such as an entry of an archive. Nothing is read beyond the limit.
    /// </summary>
    /// <param name="stream">The content, read from its start.</param>
    /// <param name="path">The path the preview shows the content under. Its name decides the encoding, as for a file.</param>
    /// <param name="length">The length of the content in bytes.</param>
    /// <param name="modified">The time the content was last changed, in UTC.</param>
    /// <param name="cancellation">Stops the read.</param>
    internal static PreviewRead ReadStream(Stream stream, string path, long length, DateTime modified, CancellationToken cancellation)
    {
        bool truncated = length > LimitBytes;
        int wanted = (int)Math.Min(length, LimitBytes);
        var bytes = new byte[wanted];
        int filled = 0;
        while (filled < wanted)
        {
            cancellation.ThrowIfCancellationRequested();
            int read = stream.Read(bytes, filled, wanted - filled);
            if (read == 0)
            {
                break;
            }

            filled += read;
        }

        int part = PartLength(bytes.AsSpan(0, filled), truncated);
        try
        {
            string text = TextEditorFactory.Decode(bytes[..part], path).Text;
            return new PreviewRead(new PreviewFile(path, text, truncated, length, modified, Layout(text)), null);
        }
        catch (TextFileException ex)
        {
            return new PreviewRead(null, ex.Message);
        }
    }
}

/// <summary>
/// The preview of a file in the browser's pane: its text in place of the listing, read-only and word-wrapped to the pane's width. Without the
/// cursor the keys scroll it and the view itself has the focus; with the cursor (Space) the text has the focus, its caret and selection. The
/// file is read on the thread pool; a read that is superseded, cancelled or late is dropped.
/// </summary>
/// <remarks>
/// The text area is focusable only while the cursor shows, so that its caret is drawn only then: the editor sets its caret on every draw, so
/// the caret cannot be hidden while the area has the focus. The area wraps only while the preview is shown, and the text is set with the wrap off,
/// so that the editor computes the wrap once per load. The line-number gutter at the left shows the file's line numbers, on the first row of each
/// file line only (see <see cref="FileLineOfRow"/>).
/// </remarks>
internal sealed class FilePreview : View
{
    /// <summary>Ctrl+F: finds in the previewed text, with the find bar's field focused.</summary>
    internal static readonly Key FindKey = Key.F.WithCtrl;

    /// <summary>Ctrl+G: goes to a file line.</summary>
    internal static readonly Key GoToLineKey = Key.G.WithCtrl;

    /// <summary>Ctrl+C: copies the selection.</summary>
    internal static readonly Key CopyKey = Key.C.WithCtrl;

    /// <summary>Space: shows the cursor, or hides it when it is shown.</summary>
    internal static readonly Key CursorKey = Key.Space;

    /// <summary>Alt+Shift+F: shows XML and JSON formatted, or the text as it is again.</summary>
    internal static readonly Key FormatKey = Key.F.WithAlt.WithShift;

    /// <summary>The rows the wheel moves the text by, per notch.</summary>
    private const int WheelRows = 3;

    // The colour of the line numbers: the muted grey of the browser's text, drawn faint.
    private static readonly Color NumberColor = new(0x8A, 0x91, 0x9E);

    private readonly IApplication _app;
    private readonly LineNumberGutter _gutter;
    private readonly PreviewArea _area;
    private readonly TextAreaSearch _find;
    private readonly SyntaxChoices _syntax;

    // The language chosen for the file shown, or null for the detected one, as the text is coloured.
    private string? _language;

    // The kind found for the shown file and its language (see ShownKind).
    private (PreviewFile File, string? Language, StructureKind? Kind)? _shownKind;
    private Func<string, CancellationToken, PreviewRead> _read = PreviewText.ReadFile;

    // The state of a path as the check of a shown file sees it, or null when there is none. The disk is the default; an entry of an archive is not on the disk.
    private Func<string, (long Length, DateTime Modified)?> _stat = PreviewText.DiskState;
    private PreviewFile? _shown;
    private string? _loading;
    private bool _reloading;
    private int _seq;
    private CancellationTokenSource? _cancellation;
    private bool _showCaret;
    private bool _disposed;
    private FilePlace? _target;

    // What is displayed of the shown file: its text, or the formatted one. Null when nothing is shown.
    private PreviewContent? _content;

    // Whether XML and JSON are to be shown formatted. It holds for the next files of this preview until it is turned off.
    private bool _formatWanted;

    // The reason last reported for a file that could not be formatted, so that reading the file again does not repeat it.
    private (string Path, string Error)? _reported;

    // The top row after the last change between the two texts, and the offset of the file's text it stands for, so that changing back
    // returns to the same rows: the top row's first character can be an earlier one than that offset.
    private (PreviewContent Content, int Row, int Offset)? _anchor;

    /// <summary>Creates a preview with nothing shown. It is hidden until a file is shown.</summary>
    /// <param name="app">The application, which runs the results of the reads on the UI thread.</param>
    public FilePreview(IApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        _app = app;
        CanFocus = true;
        Visible = false;
        _gutter = new LineNumberGutter(
            FileLineOfRow,
            normal => new Attribute(NumberColor, normal.Background, TextStyle.Faint),
            HandleMouse,
            CaretRowOfGutter)
        {
            X = 0,
            Y = 0,
            Height = Dim.Fill(),
        };
        _area = new PreviewArea(this)
        {
            X = Pos.Right(_gutter),
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
            WordWrap = false,
            TabInserts = false,
            CanFocus = false,
        };
        _area.CaretChanged += (_, _) =>
        {
            _gutter.Refresh();
            Changed?.Invoke();
        };
        _area.ViewportChanged += (_, _) => _gutter.Refresh();
        _find = new TextAreaSearch(() => _area, SetFindOpen);
        _find.Bar.PassThroughKeys.Add(GoToLineKey);
        _find.Bar.PassThroughKeys.Add(FormatKey);
        _find.Bar.KeyDown += (_, key) =>
        {
            if (key == GoToLineKey && IsShown)
            {
                GoToLine();
                key.Handled = true;
            }
            else if (key == FormatKey && IsShown)
            {
                ToggleFormatted();
                key.Handled = true;
            }
        };
        _find.Bar.X = 0;
        _find.Bar.Y = Pos.Top(this);
        _find.Bar.Width = Dim.Fill();
        _find.Bar.Height = 1;
        _find.Bar.Visible = false;

        // The bar gives the focus to the text. Without the cursor the text cannot take it, so the preview takes it, and so does the bar when it closes.
        _find.Bar.FocusPaneRequested += () => FocusWithoutCursor();
        _find.Bar.Closed += () => FocusWithoutCursor();
        // The bar is added by the owner, beside the preview and not inside it: while the field has the focus the preview counts as focused, and
        // SetFocus would then do nothing, so the focus could not go back to the text.
        Add(_gutter, _area);
        ReadingPreferences.For(app).WrapChanged += ApplyWrap;
        _syntax = SyntaxChoices.For(app);
        _syntax.Changed += ApplyLanguage;
        ShowChoices = commands => CommandPalette.Show(app, commands);
    }

    /// <summary>Whether the paths shown are files of the disk. The archive tab says no for the entries of its archive.</summary>
    internal bool OnDisk { get; set; } = true;

    /// <summary>Shows the list of languages. A test replaces it, since the list is modal.</summary>
    internal Action<IReadOnlyList<PaletteCommand>> ShowChoices { get; set; }

    /// <summary>Asks for the language of the file shown, which the preview's menu does. A message about a link has none.</summary>
    internal void ChooseLanguage()
    {
        if (_shown is { IsMessage: false } file)
        {
            ShowChoices(_syntax.Commands(file.FilePath, OnDisk, _content!.Text, (message, _) => Notice?.Invoke(message)));
        }
    }

    // Colours the text again when the choice for the file changed, and formats it or not by the new language.
    private void ApplyLanguage()
    {
        if (_shown is not { IsMessage: false } file) return;
        string? language = _syntax.ChoiceFor(file.FilePath, OnDisk);
        if (language == _language) return;
        _language = language;
        _area.HighlightingDefinition = SyntaxChoices.Definition(file.FilePath, _content!.Text, language);
        _area.SetNeedsDraw();
        UpdateContent();
        Changed?.Invoke();
    }

    /// <summary>The name of the command that formats or unformats the file shown, or null when it is neither XML nor JSON.</summary>
    internal string? FormatCommandName =>
        _shown is { IsMessage: false } file && ShownKind(file) is not null ? _formatWanted ? "Original text" : "Formatted" : null;

    // The kind of the shown file for its command's name, which the hints ask for at every change of the preview, such as a move of the caret. It goes
    // by the language the text is coloured with, so that no folder is searched for the repository's choice, and is kept, since detection reads the
    // first line of the file.
    private StructureKind? ShownKind(PreviewFile file)
    {
        if (_shownKind is not { } kept || !ReferenceEquals(kept.File, file) || kept.Language != _language)
        {
            _shownKind = kept = (file, _language, StructureFormatter.KindOf(file.FilePath, file.Text, _language));
        }

        return kept.Kind;
    }

    private StructureKind? KindOf(PreviewFile file) =>
        StructureFormatter.KindOf(file.FilePath, file.Text, _syntax.ChoiceFor(file.FilePath, OnDisk));

    // The kind the file is to be formatted as now, or null for the text as it is.
    private StructureKind? WantedKind(PreviewFile file) => _formatWanted && !file.IsMessage ? KindOf(file) : null;

    private void ToggleFormatted()
    {
        if (_shown is not { IsMessage: false } file) return;
        if (KindOf(file) is null)
        {
            Notice?.Invoke("Formatted is for XML and JSON.");
            return;
        }

        _formatWanted = !_formatWanted;
        _reported = null;
        UpdateContent();
        Changed?.Invoke();
    }

    // Brings the display of the shown file to what is wanted now, from the text already read. Formatting runs on the thread pool, and its
    // result is dropped when the file or the wish has changed meanwhile.
    private void UpdateContent()
    {
        if (_shown is not { IsMessage: false } file) return;
        StructureKind? kind = WantedKind(file);
        if (kind == _content!.Kind) return;
        if (kind is null)
        {
            SwitchContent(PreviewContent.Original(file));
            return;
        }

        Task.Run(() =>
        {
            PreviewContent content = PreviewContent.Of(file, kind);
            _app.Invoke(() =>
            {
                if (!_disposed && ReferenceEquals(_shown, file) && WantedKind(file) == content.Kind && _content!.Kind != content.Kind)
                {
                    SwitchContent(content);
                }
            });
        });
    }

    // Changes between two displays of the shown file, keeping the text at the top row, the caret, the selection and an open find.
    private void SwitchContent(PreviewContent next)
    {
        PreviewContent current = _content!;
        if (ReferenceEquals(current.Text, next.Text))
        {
            _content = next;
            Report();
            Changed?.Invoke();
            return;
        }

        int rows = _area.Viewport.Y;
        int top = rows == 0 ? 0
            : _anchor is { } anchor && ReferenceEquals(anchor.Content, current) && anchor.Row == rows ? anchor.Offset
            : current.SourceOffset(_area.OffsetOfRow(0));
        int caret = current.SourceOffset(_area.CaretOffset);
        (int Start, int Last)? selection = _area.HasSelection
            ? (current.SourceOffset(_area.SelectionStart), current.SourceOffset(_area.SelectionEnd - 1))
            : null;
        bool match = FindOpen && selection is not null
            && _find.Matches.Any(found => found.Start == _area.SelectionStart && found.Length == _area.SelectionLength);

        SetContent(_shown!, next);

        // The top row is found with the caret, before the caret goes to its own place.
        int row = 0;
        if (rows > 0)
        {
            _area.CaretOffset = next.DisplayOffset(top);
            row = _area.CaretVisibleRow;
        }

        if (selection is { } selected)
        {
            int start = next.DisplayOffset(selected.Start);
            if (match) _find.FindAt(_find.Bar.Query, start);
            else _area.SelectRange(start, next.DisplayOffset(selected.Last) + 1 - start);
        }
        else
        {
            _area.CaretOffset = next.DisplayOffset(caret);
        }

        // The place in the matches counted the matches of the other text.
        if (FindOpen && !match) _find.Bar.SetStatus(string.Empty);
        ScrollTo(row);
        _anchor = (next, _area.Viewport.Y, top);
        Report();
        Changed?.Invoke();
    }

    // Says why the file is shown as it is although it was to be formatted, once for each reason.
    private void Report()
    {
        if (_content?.Error is not { } error)
        {
            _reported = null;
            return;
        }

        if (_reported == (_shown!.FilePath, error)) return;
        _reported = (_shown.FilePath, error);
        Notice?.Invoke($"Not formatted: {error}.");
    }

    private void ApplyWrap()
    {
        if (!IsShown) return;
        _area.WordWrap = Wraps(_shown!);
        _area.Viewport = _area.Viewport with { X = 0 };
        _gutter.Refresh();
        Changed?.Invoke();
    }

    /// <summary>Raised when the state shown changed: the file, its position, the cursor, the find bar or the read. Raised on the UI thread.</summary>
    public event Action? Changed;

    /// <summary>Raised when a file is shown for the first time, after the listing is set aside. Raised on the UI thread.</summary>
    public event Action? Shown;

    /// <summary>Raised when the shown file is closed. Raised on the UI thread.</summary>
    public event Action? Closed;

    /// <summary>Raised with the reason when a file cannot be previewed, or when the shown file is gone. Raised on the UI thread.</summary>
    public event Action<string>? Notice;

    /// <summary>
    /// Raised with the path of the shown file when Enter is pressed, and with the place of the selected match when the find bar is open with a match
    /// selected (otherwise null). The owner closes the preview and opens the file, at the match when there is one. Raised on the UI thread.
    /// </summary>
    public event Action<string, FilePlace?>? OpenRequested;

    /// <summary>
    /// Raised when F10 is pressed: the owner shows the preview's menu. While it has no handler, F10 is left to the other parts.
    /// </summary>
    internal event Action<System.Drawing.Point?>? MenuRequested;

    /// <summary>Raised when Left is pressed without the cursor. The owner closes the preview.</summary>
    public event Action? CloseRequested;

    /// <summary>Whether a file is shown.</summary>
    public bool IsShown => _shown is not null;

    /// <summary>Whether a file is being read for the first time, with nothing shown yet.</summary>
    public bool IsPending => _loading is not null && !_reloading;

    /// <summary>The full path of the file shown, or null when none is shown.</summary>
    public string? FilePath => _shown?.FilePath;

    /// <summary>The full path of the target when the file shown is a symbolic link, else null.</summary>
    public string? LinkTarget => _shown?.LinkTarget;

    /// <summary>Whether a message that a link cannot be previewed is shown in place of a text.</summary>
    public bool ShowsMessage => _shown is { IsMessage: true };

    /// <summary>Whether the cursor is shown.</summary>
    public bool ShowsCursor => _showCaret;

    /// <summary>Whether the find bar is open.</summary>
    public bool FindOpen => _find.IsOpen;

    /// <summary>The writer of the terminal sequences for a copy, or null for the application's driver. A test sets it.</summary>
    public Action<string>? WriteRaw
    {
        get => _area.WriteRaw;
        set => _area.WriteRaw = value;
    }

    /// <summary>The function that reads a file. A test replaces it.</summary>
    internal Func<string, CancellationToken, PreviewRead> Read
    {
        get => _read;
        set => _read = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>The text area that shows the text, for the tests.</summary>
    internal TextArea Area => _area;

    /// <summary>
    /// The find bar. The owner adds it beside this view, and not inside it: while the field has the focus the preview counts as focused, so
    /// <c>SetFocus</c> would do nothing and the focus could not go back to the text.
    /// </summary>
    internal SearchBar FindBar => _find.Bar;

    /// <summary>The view that has the focus among the preview's parts: the text area while the cursor shows, else the preview.</summary>
    internal View FocusedPart => _area.HasFocus ? _area : this;

    /// <summary>The left part of the browser's hints while a file is shown, with or without the cursor.</summary>
    /// <param name="cursor">Whether the cursor is shown.</param>
    /// <param name="format">The name of the command that formats or unformats the file, or null when there is none (see <see cref="FormatCommandName"/>).</param>
    internal static Hint Hints(bool cursor, string? format = null) => KeyHints.Join(HintItems(cursor, includeOpen: true, format));

    internal static Hint[] HintItems(bool cursor, bool includeOpen = false, string? format = null) =>
    [
        cursor ? KeyHints.Bound(Key.CursorDown, "↑↓←→ Move") : KeyHints.Bound(Key.CursorDown, "↑↓ Scroll"),
        KeyHints.Bound(CursorKey, cursor ? "Space Hide cursor" : "Space Cursor"),
        KeyHints.Bound(FindKey, "^F Find"),
        .. FormatHints(format),
        KeyHints.Bound(GoToLineKey, "^G Go to line"),
        KeyHints.Bound(Key.W.WithAlt, "Alt+W Wrap"),
        .. cursor ? new[] { KeyHints.Bound(CopyKey, "^C Copy") } : Array.Empty<Hint>(),
        .. includeOpen ? new[] { KeyHints.Bound(Key.Enter, "Enter Open") } : Array.Empty<Hint>(),
        cursor ? KeyHints.Bound(Key.Esc, "Esc Back") : KeyHints.Bound(Key.CursorLeft, "← Back")
    ];

    /// <summary>The left part of the hints of a preview in a pane of the browser or the archive tab: its actions, without Esc, Enter or arrows.</summary>
    /// <param name="cursor">Whether the cursor is shown.</param>
    /// <param name="message">Whether a message about a link is shown, which has no lines to go to and always wraps.</param>
    /// <param name="format">The name of the command that formats or unformats the file, or null when there is none (see <see cref="FormatCommandName"/>).</param>
    internal static Hint[] PaneHintItems(bool cursor, bool message = false, string? format = null) =>
    [
        KeyHints.Bound(CursorKey, cursor ? "Space Hide cursor" : "Space Cursor"),
        KeyHints.Bound(FindKey, "^F Find"),
        .. FormatHints(format),
        .. message ? Array.Empty<Hint>() : new[] { KeyHints.Bound(GoToLineKey, "^G Go to line"), KeyHints.Bound(Key.W.WithAlt, "Alt+W Wrap") },
        .. cursor ? new[] { KeyHints.Bound(CopyKey, "^C Copy") } : Array.Empty<Hint>()
    ];

    // The hint of Formatted, named as its command is, when the file has one.
    private static Hint[] FormatHints(string? name) => name is null ? [] : [KeyHints.Bound(FormatKey, "Alt+⇧F " + name)];

    /// <summary>
    /// Starts reading a file for the first time. The listing stays until the read is applied, and <see cref="IsPending"/> is true meanwhile. A
    /// read that is still running is superseded.
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    public void Begin(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        Load(path, reload: false);
    }

    /// <summary>
    /// Starts reading a file for the first time, as <see cref="Begin"/> does, and then shows it at a match: the query goes into the find bar, and
    /// the first match at or after the line and column is selected, and its row is shown in the middle. The cursor stays hidden and the find bar
    /// does not take the focus. A line beyond the part of the file shown shows the end of the part, and the owner is told why (see <see cref="Notice"/>).
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="query">The query of the find, which is searched in the file as the lines were.</param>
    /// <param name="line">The file's line of the match, counted from 1.</param>
    /// <param name="column">The column of the match in the file's line, counted from 0 in UTF-16 units.</param>
    public void BeginAt(string path, SearchQuery query, int line, int column)
    {
        ArgumentNullException.ThrowIfNull(path);
        Load(path, reload: false);
        _target = new FilePlace(query, line, column);
    }

    /// <summary>Drops the read of a file that is not shown yet. Nothing changes when none is pending.</summary>
    public void CancelPending()
    {
        if (!IsPending)
        {
            return;
        }

        CancelLoad();
        Changed?.Invoke();
    }

    /// <summary>
    /// Reads the shown file again and keeps its scroll position and cursor, if there is a file shown. The F5 key does this.
    /// </summary>
    public void Reload()
    {
        if (_shown is { } shown)
        {
            Load(shown.FilePath, reload: true);
        }
    }

    /// <summary>
    /// Reads the shown file again when it changed on disk (its length or its last write time), and closes the preview when the file is gone. A link is
    /// also read again when it points elsewhere, and a message about a link at every check, since what it says may no longer hold. Does nothing while
    /// a read is running, or when no file is shown.
    /// </summary>
    public void CheckDisk()
    {
        if (_shown is not { } shown || _loading is not null)
        {
            return;
        }

        if (_stat(shown.FilePath) is not { } state)
        {
            Close();
            Notice?.Invoke($"{Path.GetFileName(shown.FilePath)} does not exist. The preview is closed.");
            return;
        }

        if (shown.IsMessage || state.Length != shown.Length || state.Modified != shown.Modified
            || (shown.LinkTarget is { } target && !PathComparison.Comparer.Equals(SymbolicLinks.TargetOf(shown.FilePath), target)))
        {
            Load(shown.FilePath, reload: true);
        }
    }

    /// <summary>
    /// The state of a path for <see cref="CheckDisk"/>: its length and last write time, or null when the path is gone. The archive tab answers it for
    /// the entries of its archive.
    /// </summary>
    internal Func<string, (long Length, DateTime Modified)?> Stat
    {
        get => _stat;
        set => _stat = value ?? PreviewText.DiskState;
    }

    /// <summary>Closes the shown file, or cancels the read that is pending. The find bar closes with it.</summary>
    public void Close()
    {
        bool wasShown = IsShown;
        CancelLoad();
        if (_find.IsOpen)
        {
            _find.Close();
        }

        _showCaret = false;
        _shown = null;
        _shownKind = null;
        _content = null;
        _reported = null;
        _anchor = null;
        _area.WordWrap = false;
        _area.LoadText(string.Empty);
        _area.CanFocus = false;
        _gutter.Hide();
        Visible = false;
        if (wasShown)
        {
            Closed?.Invoke();
        }

        Changed?.Invoke();
    }

    /// <summary>Opens the find bar with its field focused, or takes the focus to it when it is open. Ctrl+F does this.</summary>
    public void OpenFind() => _find.Open(focusBar: true);

    /// <summary>Closes the find bar and gives the focus back to the text.</summary>
    public void CloseFind()
    {
        _find.Close();
        FocusWithoutCursor();
    }

    /// <summary>Asks for a file line and shows its first column.</summary>
    internal void GoToLine()
    {
        if (_shown is not { IsMessage: false } file) return;
        TextInputDialog.Ask(_app, this, "Go to line", string.Empty, input =>
        {
            if (!ReferenceEquals(_shown, file) || !int.TryParse(input, out int requested)) return;
            requested = Math.Max(1, requested);
            PreviewLayout layout = _content!.Layout;
            if (!PreviewText.TryDisplayLine(layout, requested, 0, out int displayLine, out _))
            {
                if (file.Cut)
                {
                    string number = requested.ToString("N0", CultureInfo.InvariantCulture);
                    Notice?.Invoke($"Line {number} is beyond the first {PreviewText.LimitBytes / (1024 * 1024)} MB shown.");
                    return;
                }
                PreviewText.TryDisplayLine(layout, layout.FileLineCount, 0, out displayLine, out _);
            }

            ShowCursor();
            _area.CaretOffset = _area.Document!.GetLineByNumber(displayLine + 1).Offset;
            _area.CenterCaretRow();
            Changed?.Invoke();
        });
    }

    /// <summary>The status of the preview: the position, with the file's lines, or the read in progress.</summary>
    public string StatusText()
    {
        if (IsPending)
        {
            return "Reading…";
        }

        if (_shown is not { } shown)
        {
            return string.Empty;
        }

        if (shown.IsMessage)
        {
            return "preview";
        }

        PreviewContent content = _content!;
        string formatted = content.IsFormatted ? "formatted  " : string.Empty;
        string cut = shown.Cut ? $"first {PreviewText.LimitBytes / (1024 * 1024)} MB  " : string.Empty;
        string position = _showCaret ? CaretLocation(content.Layout) : ScrollPosition(_area.Viewport.Y, _area.VisualRows, _area.Viewport.Height);
        int lines = content.Layout.FileLineCount;
        string count = lines == 1 ? "1 line" : $"{lines.ToString("N0", CultureInfo.InvariantCulture)} lines";
        return $"preview  {formatted}{cut}{position}  {count}";
    }

    /// <summary>The caret's place in the text displayed: its line, and its column, without the inserted breaks of long lines.</summary>
    private string CaretLocation(PreviewLayout layout)
    {
        TextLocation caret = _area.Document!.GetLocation(_area.CaretOffset);
        int index = Math.Clamp(caret.Line - 1, 0, layout.FileLineOfLine.Length - 1);
        return $"{layout.FileLineOfLine[index]}:{layout.ColumnBaseOfLine[index] + caret.Column}";
    }

    // The scroll position, in the words of mdedit's status: All when every row fits, Top and Bot at the ends, else the percentage of the way down.
    // Mdedit keeps its own copy of these words, which Termex cannot reference.
    private static string ScrollPosition(int top, int rows, int pageRows)
    {
        int max = rows - pageRows;
        if (max <= 0)
        {
            return "All";
        }

        if (top <= 0)
        {
            return "Top";
        }

        return top >= max ? "Bot" : $"{top * 100 / max}%";
    }

    /// <summary>The keys of the preview. The text area passes its keys here first, and so does the preview itself when it has the focus.</summary>
    /// <param name="key">The key.</param>
    /// <returns>True when the key is handled. A key that is not, goes on to the browser and the workspace.</returns>
    internal bool HandleKey(Key key)
    {
        if (!IsShown)
        {
            return false;
        }

        if (key == GoToLineKey)
        {
            GoToLine();
            return true;
        }

        if (key == FormatKey)
        {
            ToggleFormatted();
            return true;
        }

        if (key == Key.W.WithAlt)
        {
            // A message always wraps, so the key would only change the preference, with nothing to see.
            if (!ShowsMessage) ReadingPreferences.For(_app).ToggleWrap();
            return true;
        }

        if (key == FindKey)
        {
            OpenFind();
            return true;
        }

        if (key == Key.F3 || key == Key.F3.WithShift)
        {
            _find.Find(next: key == Key.F3);
            return true;
        }

        if (key == Key.F10 && MenuRequested is { } menu)
        {
            menu(null);
            return true;
        }

        if (key == Key.F5)
        {
            Reload();
            return true;
        }

        if (key == Key.Enter)
        {
            OpenRequested?.Invoke(FilePath!, SelectedPlace());
            return true;
        }

        return _showCaret ? HandleCursorKey(key) : HandleScrollKey(key);
    }

    // The keys without the cursor: scroll, close with Left, and show the cursor with Space. Editing keys do nothing, and the rest go on.
    private bool HandleScrollKey(Key key)
    {
        if (key.IsAlt) return false;
        if (!_area.WordWrap && (key == Key.CursorLeft.WithShift || key == Key.CursorRight.WithShift))
        {
            int delta = key == Key.CursorRight.WithShift ? 8 : -8;
            int max = Math.Max(0, _area.GetContentWidth() - _area.Viewport.Width);
            _area.Viewport = _area.Viewport with { X = Math.Clamp(_area.Viewport.X + delta, 0, max) };
            _area.SetNeedsDraw();
            _gutter.Refresh();
            return true;
        }

        Key bare = key.NoShift.NoCtrl;
        int page = Math.Max(1, _area.Viewport.Height);
        if (bare == Key.CursorUp)
        {
            ScrollBy(-1);
            return true;
        }

        if (bare == Key.CursorDown)
        {
            ScrollBy(1);
            return true;
        }

        if (bare == Key.PageUp)
        {
            ScrollBy(-page);
            return true;
        }

        if (bare == Key.PageDown)
        {
            ScrollBy(page);
            return true;
        }

        if (bare == Key.Home)
        {
            ScrollTo(0);
            return true;
        }

        if (bare == Key.End)
        {
            ScrollTo(int.MaxValue);
            return true;
        }

        if (bare == Key.CursorLeft)
        {
            CloseRequested?.Invoke();
            return true;
        }

        if (bare == Key.CursorRight)
        {
            return true;
        }

        if (key == CursorKey)
        {
            ShowCursor();
            return true;
        }

        if (key == Key.Delete || key == Key.Delete.WithShift || key == Key.Backspace || key == Key.InsertChar || key == CopyKey
            || key == Key.X.WithCtrl || key == Key.V.WithCtrl || key == Key.Z.WithCtrl || key == Key.Y.WithCtrl)
        {
            return true;
        }

        Rune rune = key.AsRune;
        return rune != default && !Rune.IsControl(rune);
    }

    // The keys with the cursor: Space hides it, and Ctrl+C copies the selection. The movement keys and the selection are the editor's.
    private bool HandleCursorKey(Key key)
    {
        if (key == CursorKey)
        {
            HideCursor();
            return true;
        }

        if (key == CopyKey)
        {
            CopySelection();
            return true;
        }

        return false;
    }

    /// <summary>The mouse: the wheel scrolls the text. Without the cursor a click takes the focus and does nothing else.</summary>
    /// <param name="mouse">The mouse event.</param>
    /// <returns>True when the event is handled.</returns>
    internal bool HandleMouse(Mouse mouse)
    {
        if (!IsShown)
        {
            return false;
        }

        if (mouse.Flags.HasFlag(MouseFlags.WheeledDown))
        {
            ScrollBy(WheelRows);
            return true;
        }

        if (mouse.Flags.HasFlag(MouseFlags.WheeledUp))
        {
            ScrollBy(-WheelRows);
            return true;
        }

        // Where there is a preview menu, a right-click opens it. The text gets no event of the right button, so that it keeps its selection and shows no
        // menu of its own.
        if (MenuRequested is { } menu && (mouse.Flags & RightButton) != 0)
        {
            if (mouse.Flags.HasFlag(MouseFlags.RightButtonClicked))
            {
                if (_showCaret) _area.SetFocus();
                else SetFocus();
                menu(mouse.ScreenPosition);
            }

            return true;
        }

        if (_showCaret)
        {
            return false;
        }

        FocusWithoutCursor();
        return true;
    }

    private const MouseFlags RightButton = MouseFlags.RightButtonPressed | MouseFlags.RightButtonReleased | MouseFlags.RightButtonClicked
        | MouseFlags.RightButtonDoubleClicked | MouseFlags.RightButtonTripleClicked;

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key) => HandleKey(key) || base.OnKeyDown(key);

    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse) => HandleMouse(mouse) || base.OnMouseEvent(mouse);

    // Shows the cursor, without scrolling, and gives the text the focus. On the selected match when it is on the screen, which keeps the selection as
    // the find leaves it (the caret at its end); otherwise on the first visible row.
    private void ShowCursor()
    {
        _showCaret = true;
        _area.CanFocus = true;
        _gutter.Refresh();
        if (_area.HasSelection && OnScreen(_area.SelectionStart))
        {
            _area.SelectRange(_area.SelectionStart, _area.SelectionLength);
        }
        else
        {
            _area.CaretOffset = _area.OffsetOfRow(0);
        }

        _area.SetFocus();
        Changed?.Invoke();
    }

    // Whether an offset of the text is in the rows the text area shows now: from the start of the top row to the end of the bottom row's line.
    private bool OnScreen(int offset)
    {
        if (_area.Viewport.Height <= 0)
        {
            return false;
        }

        int bottom = _area.OffsetOfRow(_area.Viewport.Height - 1);
        return offset >= _area.OffsetOfRow(0) && offset <= _area.Document!.GetLineByOffset(bottom).EndOffset;
    }

    // The place of the selected match in the file's terms, when the find bar is open with a match selected; null otherwise. The offset is mapped
    // back through the display, so that a piece of a long line or a formatted line gives the file's line and the column in it.
    private FilePlace? SelectedPlace()
    {
        if (!FindOpen || !_area.HasSelection || _shown is not { IsMessage: false } shown)
        {
            return null;
        }

        (int line, int column) = TextPlaces.PlaceOf(shown.Text, _content!.SourceOffset(_area.SelectionStart));
        return new FilePlace(_find.Bar.Query, line, column);
    }

    // The file's line that a row of the text shows, for the line-number gutter. A row shows a number only when it is the first visual row of a file line
    // (a wrapped row or a later piece of a long line is blank), so the row's offset must be the start of its display line and that line's first piece.
    // Negative rows are above the view, and a row past the text has no line. The cost is that of the editor's mapping of one row and a line lookup.
    private int? FileLineOfRow(int row)
    {
        if (row < 0 || _content is not { } content || _area.Viewport.Y + row >= _area.VisualRows)
        {
            return null;
        }

        int offset = _area.OffsetOfRow(row);
        DocumentLine line = _area.Document!.GetLineByOffset(offset);
        int index = line.LineNumber - 1;
        return (!_area.WordWrap || offset == line.Offset) && content.Layout.ColumnBaseOfLine[index] == 0 ? content.Layout.FileLineOfLine[index] : null;
    }

    // The row of the caret that the line-number gutter marks. The mark shows only while the caret is shown: without the cursor the text
    // has no caret to mark.
    private int? CaretRowOfGutter() => _showCaret ? _area.CaretVisibleRow - _area.Viewport.Y : null;

    // Hides the cursor and drops the selection, without scrolling, and gives the preview the focus.
    private void HideCursor()
    {
        _showCaret = false;
        _area.ClearSelection();
        FocusWithoutCursor();
        _area.CanFocus = false;
        _gutter.Refresh();
        Changed?.Invoke();
    }

    // Without the cursor the preview has the focus, since its text cannot take it.
    private void FocusWithoutCursor()
    {
        if (!_showCaret)
        {
            SetFocus();
        }
    }

    // Copies the selection to the clipboard and to the terminal, without the breaks that were inserted for the display.
    private void CopySelection()
    {
        if (!_area.HasSelection || _content is not { } content)
        {
            return;
        }

        string text = PreviewText.Copy(content.Layout.Display, _area.SelectionStart, _area.SelectionEnd, content.Layout.BreakOffsets);
        _app.Clipboard?.TrySetClipboardData(text);
        if (Osc52.Fits(text))
        {
            Action<string> write = _area.WriteRaw ?? (sequence => _app.Driver?.WriteRaw(sequence));
            write(Osc52.Build(text));
        }
    }

    private void ScrollBy(int rows) => ScrollTo(_area.Viewport.Y + rows);

    // Scrolls to a row, clamped to the rows of the text. The caret and the selection stay where they are.
    private void ScrollTo(int top)
    {
        int max = Math.Max(0, _area.VisualRows - Math.Max(0, _area.Viewport.Height));
        int y = Math.Clamp(top, 0, max);
        if (y == _area.Viewport.Y)
        {
            return;
        }

        _area.Viewport = _area.Viewport with { Y = y };
        Changed?.Invoke();
    }

    // Shows the find bar's row at the top of the preview, and takes it from the text.
    private void SetFindOpen(bool open)
    {
        _find.Bar.Visible = open;
        _area.Y = open ? 1 : 0;
        _gutter.Y = open ? 1 : 0;
    }

    // Starts a read of a file on the thread pool. The read is applied on the UI thread, when it is still the latest one.
    private void Load(string path, bool reload)
    {
        CancelLoad();
        int seq = _seq;
        var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        _loading = path;
        _reloading = reload;
        Changed?.Invoke();
        Func<string, CancellationToken, PreviewRead> read = _read;

        // The file is formatted with the read, so that its text as it is does not show first. The choices are read here, on the UI thread.
        bool format = _formatWanted;
        string? choice = format ? _syntax.ChoiceFor(path, OnDisk) : null;
        Task.Run(() => ReadOnThreadPool(read, path, format, choice, seq, cancellation));
    }

    private void ReadOnThreadPool(
        Func<string, CancellationToken, PreviewRead> read, string path, bool format, string? choice, int seq, CancellationTokenSource cancellation)
    {
        PreviewRead result;
        PreviewContent? content = null;
        try
        {
            result = read(path, cancellation.Token);
            if (result.File is { } file)
            {
                content = PreviewContent.Of(file, format && !file.IsMessage ? StructureFormatter.KindOf(path, file.Text, choice) : null);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            // Any failure of the read is a refusal: a read that throws must not leave the preview waiting for it.
            result = new PreviewRead(null, $"{Path.GetFileName(path)} cannot be read: {ex.Message}");
        }

        if (cancellation.IsCancellationRequested)
        {
            return;
        }

        _app.Invoke(() => Apply(seq, result, content));
    }

    // Shows a read file, or reports why it cannot be shown. A result of a read that is no longer the latest is dropped.
    private void Apply(int seq, PreviewRead result, PreviewContent? content)
    {
        if (_disposed || seq != _seq)
        {
            return;
        }

        _loading = null;
        _reloading = false;
        _cancellation = null;
        if (result.File is not { } file)
        {
            if (IsShown)
            {
                Close();
            }

            Notice?.Invoke(result.Refusal ?? "The file cannot be previewed.");
            Changed?.Invoke();
            return;
        }

        bool first = !IsShown;
        FilePlace? target = _target;
        _target = null;
        Visible = true;

        // The wish can have changed while the file was read: then the text is shown as it is, and formatted afterwards.
        ShowFile(file, content!.Kind == WantedKind(file) ? content : PreviewContent.Original(file), keepPosition: !first);
        if (first)
        {
            SetFocus();
            Shown?.Invoke();
        }

        Report();
        if (target is not null && !file.IsMessage)
        {
            ShowAt(file, target);
        }

        UpdateContent();
        Changed?.Invoke();
    }

    // Shows the match of a file that was read for it: the query is in the find bar, the first match at or after the place is selected, and its row is
    // shown in the middle. The cursor stays hidden. A line beyond the part shown leaves the end of the part on the screen, and the owner is told why
    // when the file was cut.
    private void ShowAt(PreviewFile file, FilePlace place)
    {
        // The file's own layout says whether the part read has the line.
        if (!PreviewText.TryDisplayLine(file.Layout, place.Line, place.Column, out _, out _))
        {
            ScrollTo(int.MaxValue);
            if (file.Cut)
            {
                string number = place.Line.ToString("N0", CultureInfo.InvariantCulture);
                Notice?.Invoke($"Line {number} is beyond the first {PreviewText.LimitBytes / (1024 * 1024)} MB shown.");
            }

            return;
        }

        _find.FindAt(place.Query, _content!.DisplayOffset(TextPlaces.OffsetOf(file.Text, place.Line, place.Column)));
        _area.CenterCaretRow();
    }

    // Shows a file that was read. A reload keeps the scroll position and the caret, clamped to the new text.
    private void ShowFile(PreviewFile file, PreviewContent content, bool keepPosition)
    {
        int top = _area.Viewport.Y;
        int caret = _area.CaretOffset;
        _language = file.IsMessage ? null : _syntax.ChoiceFor(file.FilePath, OnDisk);
        SetContent(file, content);
        if (keepPosition)
        {
            _area.CaretOffset = Math.Min(caret, _area.Document!.TextLength);
            ScrollTo(top);
        }
    }

    // Sets the text displayed of a file, once per content, with the wrap off so that the editor does not wrap the text before the
    // highlighting is set. The wrap goes on afterwards, while the preview is shown.
    private void SetContent(PreviewFile file, PreviewContent content)
    {
        _area.WordWrap = false;
        _content = content;
        _area.LoadText(content.Layout.Display);
        _area.HighlightingDefinition = file.IsMessage ? null : SyntaxChoices.Definition(file.FilePath, content.Text, _language);
        _shown = file;
        _area.WordWrap = Wraps(file);
        if (file.IsMessage)
        {
            _gutter.Hide();
        }
        else
        {
            _gutter.Show(content.Layout.FileLineCount);
        }

        _gutter.Refresh();
    }

    private bool Wraps(PreviewFile file) => file.IsMessage || ReadingPreferences.For(_app).Wrap;

    private void CancelLoad()
    {
        _seq++;
        _cancellation?.Cancel();
        _cancellation = null;
        _loading = null;
        _reloading = false;
        _target = null;
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            ReadingPreferences.For(_app).WrapChanged -= ApplyWrap;
            _syntax.Changed -= ApplyLanguage;
            CancelLoad();
            _area.WordWrap = false;
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// The text of the preview. Its keys are the preview's: a key that is not handled there goes on to the editor, which has no edits, as the
    /// editor is read-only, and its selection and movement keys with the cursor.
    /// </summary>
    private sealed class PreviewArea : TextArea
    {
        // The name of the editor's method that maps a point of the viewport to a document offset.
        private const string MousePositionMethodName = "MousePositionToOffset";

        private readonly FilePreview _owner;

        public PreviewArea(FilePreview owner)
        {
            _owner = owner;
            ReadOnly = true;
        }

        /// <summary>The number of rows the text takes when wrapped to the width.</summary>
        internal int VisualRows => GetContentHeight();

        /// <summary>
        /// The offset of the first character of a row of the viewport, counted from the top row, which is row 0. The editor's method that maps a point
        /// of the viewport to an offset is not public, so it is called by reflection, as the source editor calls its caret's row (see <c>SourceEditor</c>).
        /// </summary>
        /// <param name="row">The row within the viewport.</param>
        internal int OffsetOfRow(int row)
        {
            MethodInfo method = typeof(Editor).GetMethod(MousePositionMethodName, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)
                ?? throw new InvalidOperationException($"Terminal.Gui.Editor no longer has the method '{MousePositionMethodName}'.");
            return method.Invoke(this, [new System.Drawing.Point(0, row)]) is int offset
                ? offset
                : throw new InvalidOperationException($"The method '{MousePositionMethodName}' of the editor does not return an integer.");
        }

        protected override bool OnKeyDown(Key key) => _owner.HandleKey(key) || base.OnKeyDown(key);

        protected override bool OnMouseEvent(Mouse mouse) => _owner.HandleMouse(mouse) || base.OnMouseEvent(mouse);
    }
}
