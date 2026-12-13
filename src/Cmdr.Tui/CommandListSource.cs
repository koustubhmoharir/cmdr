using System.Collections;
using System.Collections.Specialized;
using System.Text;
using Cmdr.Core.Config;
using Cmdr.Core.Processes;
using Cmdr.Core.Session;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Cmdr.Tui;

/// <summary>
/// Renders the command list. Items of the ListView are display lines (see <see cref="DisplayLines"/>): a group header is one
/// line, a command is a main line and a detail line. Marks come from <see cref="Selection"/>, not from ListView, which never
/// draws marks. Status comes from <see cref="StatusFormatter"/> at draw time. UI thread only.
/// </summary>
internal sealed class CommandListSource : IListDataSource
{
    /// <summary>Columns from the indent of a group or file header to its name: the "▾ " or "▸ " before it.</summary>
    private const int HeaderNameOffset = 2;

    private readonly IReadOnlySet<object> _collapsed;
    private readonly Func<CommandEntry, bool> _isPreparing;
    private readonly Func<CommandEntry, bool> _isCommandBlocked;
    private readonly Func<GroupEntry, bool> _isGroupBlocked;
    private IReadOnlyList<ListRow> _rows = Array.Empty<ListRow>();
    private DisplayLines _lines = DisplayLines.Build(Array.Empty<ListRow>());

    /// <param name="selection">The marks shown on command rows.</param>
    /// <param name="collapsed">The collapsed files and groups (their keys, see <see cref="TreeRows.KeyOf"/>). Owned by the caller; read at draw time.</param>
    /// <param name="isPreparing">
    /// True for a command whose environment scripts are running before its start: its detail line reads "preparing env…". Read at draw
    /// time. Null means none is preparing.
    /// </param>
    /// <param name="isCommandBlocked">
    /// True for a command that cannot start now because something else is running: its name, glyph and detail are dimmed. Read at draw
    /// time. Null means none is blocked.
    /// </param>
    /// <param name="isGroupBlocked">
    /// True for a group whose start is refused now: its name and its ▾/▸ are dimmed. Read at draw time. Null means none is blocked.
    /// </param>
    public CommandListSource(
        Selection selection,
        IReadOnlySet<object> collapsed,
        Func<CommandEntry, bool>? isPreparing = null,
        Func<CommandEntry, bool>? isCommandBlocked = null,
        Func<GroupEntry, bool>? isGroupBlocked = null)
    {
        Selection = selection;
        _collapsed = collapsed;
        _isPreparing = isPreparing ?? (_ => false);
        _isCommandBlocked = isCommandBlocked ?? (_ => false);
        _isGroupBlocked = isGroupBlocked ?? (_ => false);
    }

    /// <summary>The marks shown on command rows.</summary>
    public Selection Selection { get; }

    /// <summary>The search whose matches are highlighted in group and command names. Null when there is no search.</summary>
    public SearchPattern? Search { get; set; }

    /// <summary>
    /// The active match, drawn in its own color: the key of its row (see <see cref="TreeRows.KeyOf"/>, compared by reference), and its
    /// range in the row's search text. Null when there is none.
    /// </summary>
    public (object Key, int Start, int Length)? ActiveMatch { get; set; }

    /// <summary>The display lines of the rows shown. Changes with <see cref="Rows"/>.</summary>
    public DisplayLines Lines => _lines;

    /// <summary>The rows shown. Setting them rebuilds the display lines and redraws the whole list.</summary>
    public IReadOnlyList<ListRow> Rows
    {
        get => _rows;
        set
        {
            _rows = value;
            _lines = DisplayLines.Build(value);
            CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }

    public int Count => _lines.Count;

    public int MaxItemLength => 80;

    public bool SuspendCollectionChangedEvent { get; set; }

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    // Marks are drawn by Render; ListView's own marking stays unused.
    public bool IsMarked(int item) => false;

    public void SetMark(int item, bool value)
    {
    }

    public bool RenderMark(ListView listView, int item, int row, bool isMarked, bool markMultiple) => false;

    public IList ToList() => _lines.Lines.Select(line => (object)_rows[line.RowIndex]).ToList();

    public void Render(ListView listView, bool selected, int item, int col, int row, int width, int viewportX)
    {
        if (item < 0 || item >= _lines.Count)
        {
            return;
        }

        // ListView remembers the attribute it last set and fills the rows below the last item with it without setting it
        // again, so the attribute it set before this call is restored at the end. Otherwise the last attribute set here would
        // leak into the empty rows below.
        Attribute entryAttr = listView.GetCurrentAttribute();
        try
        {
            RenderLine(listView, selected, item, col, row, width);
        }
        finally
        {
            listView.SetAttribute(entryAttr);
        }
    }

    private void RenderLine(ListView listView, bool selected, int item, int col, int row, int width)
    {
        DisplayLine line = _lines.Lines[item];

        // Every cell is drawn in the normal colors. The name of the focused row is drawn on its own color (a file row's path in the
        // focus colors, as it has none).
        bool focused = selected || line.RowIndex == _lines.LineToRow(listView.SelectedItem ?? -1);
        Attribute normal = listView.GetAttributeForRole(VisualRole.Normal);
        var paint = new RowPaint(normal, listView.GetAttributeForRole(VisualRole.Focus), focused);
        listView.Move(col, row);
        listView.SetAttribute(normal);

        switch (_rows[line.RowIndex])
        {
            case FileRow file:
                RenderFile(listView, paint, file.Source, col, row, width);
                break;

            case GroupRow group:
                RenderGroup(listView, paint, group.Group, col, row, width);
                break;

            case CommandRow command when line.IsDetail:
                RenderDetail(listView, paint, command.Entry, col, row, width);
                break;

            case CommandRow command:
                RenderMain(listView, paint, command.Entry, col, row, width);
                break;
        }
    }

    public void Dispose()
    {
    }

    /// <summary>
    /// Draws the main line of a command: the mark, the indent, the status glyph in its status color and the name. The name is in the
    /// command name color, or on that color (see <see cref="SelectionColors.OnOwnColor"/>) when the row is focused. A blocked command's glyph
    /// and name are dimmed.
    /// </summary>
    private void RenderMain(ListView listView, RowPaint paint, CommandEntry entry, int col, int row, int width)
    {
        StatusText status = StatusFormatter.Format(entry.Process.Snapshot, entry.IsQueued, DateTimeOffset.Now);
        bool blocked = _isCommandBlocked(entry);
        CommandMainText text = RowLayout.FormatCommandMain(width, Selection.IsMarked(entry), status.Glyph, entry.Spec.Name, TreeRows.ListDepth(entry.Group));

        listView.AddStr(text.Text);
        if (text.GlyphColumn >= 0)
        {
            Color glyphColor = StatusColors.For(status.Kind, paint.Normal.Background, paint.Normal.Foreground);
            Attribute glyphAttr = new Attribute(glyphColor, paint.Normal.Background, TextStyle.None);
            listView.Move(col + text.GlyphColumn, row);
            listView.SetAttribute(blocked ? ListColors.Dim(glyphAttr) : glyphAttr);
            listView.AddStr(status.Glyph);
        }

        if (text.NameColumn >= 0)
        {
            Color nameColor = ListColors.CommandName(paint.Normal.Background);
            Attribute nameAttr = NameAttribute(paint, nameColor, TextStyle.None, blocked);
            DrawName(listView, nameAttr, CellsOf(text.Text, text.NameColumn, width), col + text.NameColumn, row);

            // The name is cut to the width after its column, so that is the room the matches are drawn in.
            DrawMatches(listView, nameAttr, entry, entry.Name, col + text.NameColumn, row, width - text.NameColumn);
        }
    }

    /// <summary>
    /// Draws the detail line of a command: its text in the faint normal color, then each span of <see cref="RowLayout.CommandDetailSpans"/>
    /// over it in its own color. A blocked command's detail is dimmed.
    /// </summary>
    private void RenderDetail(ListView listView, RowPaint paint, CommandEntry entry, int col, int row, int width)
    {
        // One instant for the text and the parts, so that they agree.
        DateTimeOffset now = DateTimeOffset.Now;
        ProcessSnapshot snapshot = entry.Process.Snapshot;
        StatusText status = StatusFormatter.Format(snapshot, entry.IsQueued, now);
        IReadOnlyList<DetailPart> parts = StatusFormatter.DetailParts(snapshot, entry.IsQueued, now);
        bool preparing = _isPreparing(entry);
        bool blocked = _isCommandBlocked(entry);
        int indent = RowLayout.CommandDetailIndent(TreeRows.ListDepth(entry.Group));

        Attribute faint = new Attribute(paint.Normal.Foreground, paint.Normal.Background, TextStyle.Faint);
        listView.SetAttribute(blocked ? ListColors.Dim(faint) : faint);
        listView.AddStr(RowLayout.FormatCommandDetail(width, indent, status, preparing));

        foreach (DetailSpan span in RowLayout.CommandDetailSpans(width, indent, status, parts, preparing))
        {
            listView.Move(col + span.Column, row);
            Attribute spanAttr = SpanAttribute(span.Kind, status.Kind, paint.Normal, blocked);
            listView.SetAttribute(spanAttr);
            listView.AddStr(span.Text);
        }
    }

    /// <summary>
    /// Draws a group header: the "▾ " or "▸ ", the name and the sequence marker and the summary bold, and the "[mode]" label faint and not
    /// bold, after the name. The name is in the group's color (see <see cref="ListColors"/>), on that color when focused. A
    /// blocked group's ▾/▸ and name are dimmed. The matches are drawn over the name.
    /// </summary>
    private void RenderGroup(ListView listView, RowPaint paint, GroupEntry group, int col, int row, int width)
    {
        bool collapsed = _collapsed.Contains(group);
        // A collapsed header summarises every command below it, not only the direct ones.
        string summary = collapsed
            ? GroupSummary.Compose(group.AllCommands.Select(command => StatusFormatter.Format(command.Process.Snapshot, command.IsQueued, DateTimeOffset.Now).Kind))
            : string.Empty;

        int depth = TreeRows.ListDepth(group);
        var headerAttr = new Attribute(paint.Normal.Foreground, paint.Normal.Background, TextStyle.Bold);
        listView.SetAttribute(headerAttr);
        GroupHeaderText header = RowLayout.FormatGroupRow(width, group.Name, group.Mode, group.IsSequenceRunning, collapsed, summary, depth);
        listView.AddStr(header.Text);
        if (header.ModeColumn >= 0)
        {
            // The "[mode]" label is faint and not bold, like the " (base)" marker of a file row.
            listView.Move(col + header.ModeColumn, row);
            listView.SetAttribute(new Attribute(paint.Normal.Foreground, paint.Normal.Background, TextStyle.Faint));
            listView.AddStr(header.ModeText);
        }

        bool blocked = _isGroupBlocked(group);
        Color nameColor = group.Mode == GroupMode.Exclusive
            ? ListColors.ExclusiveGroupName(paint.Normal.Background)
            : ListColors.GroupName(paint.Normal.Background);
        Attribute nameAttr = NameAttribute(paint, nameColor, TextStyle.Bold, blocked);

        // The name follows the "▾ " or "▸ " after the indent, and is cut to the width after that.
        int shift = RowLayout.IndentOf(depth);
        int nameColumn = shift + HeaderNameOffset;
        int nameEnd = Math.Min(nameColumn + TextWidth.Columns(group.Name), width);
        DrawName(listView, nameAttr, CellsOf(header.Text, nameColumn, nameEnd), col + nameColumn, row);
        DrawMatches(listView, nameAttr, group, group.Name, col + nameColumn, row, width - nameColumn);

        if (blocked && width > shift && header.Text.Length > shift)
        {
            listView.Move(col + shift, row);
            listView.SetAttribute(ListColors.Dim(headerAttr));
            listView.AddStr(header.Text.Substring(shift, 1));
        }
    }

    /// <summary>
    /// Draws a file row like a group header: the "▾ " or "▸ " and the display path, bold, and the faint " (base)" marker after the
    /// path when the file is a base file. The path is in the focus colors when focused, as a file has no color of its own. The matches
    /// are cut before the marker.
    /// </summary>
    private void RenderFile(ListView listView, RowPaint paint, ConfigSource source, int col, int row, int width)
    {
        bool collapsed = _collapsed.Contains(source);
        FileHeaderText header = RowLayout.FormatFileRow(width, source.DisplayPath, collapsed, source.IsBase);

        var headerAttr = new Attribute(paint.Normal.Foreground, paint.Normal.Background, TextStyle.Bold);
        listView.SetAttribute(headerAttr);
        listView.AddStr(header.Text);
        if (header.BaseColumn >= 0)
        {
            listView.Move(col + header.BaseColumn, row);
            listView.SetAttribute(new Attribute(paint.Normal.Foreground, paint.Normal.Background, TextStyle.Faint));
            listView.AddStr(header.BaseText);
        }

        int end = header.BaseColumn >= 0 ? header.BaseColumn : width;
        Attribute nameAttr = paint.Focused
            ? new Attribute(paint.Focus.Foreground, paint.Focus.Background, TextStyle.Bold)
            : new Attribute(paint.Normal.Foreground, paint.Normal.Background, TextStyle.Bold);
        int nameEnd = Math.Min(HeaderNameOffset + TextWidth.Columns(source.DisplayPath), end);
        DrawName(listView, nameAttr, CellsOf(header.Text, HeaderNameOffset, nameEnd), col + HeaderNameOffset, row);
        DrawMatches(listView, nameAttr, source, source.DisplayPath, col + HeaderNameOffset, row, end - HeaderNameOffset);
    }

    /// <summary>
    /// Draws the matches of <see cref="Search"/> in a name over the text already drawn there, in the match color, or in the active
    /// color for <see cref="ActiveMatch"/>. Only the part of a match within the <paramref name="visible"/> columns from
    /// <paramref name="column"/> is drawn, the rest of the name being cut. The matched text keeps the style of <paramref name="attr"/>.
    /// <paramref name="key"/> identifies the row (see <see cref="TreeRows.KeyOf"/>) for the active match.
    /// </summary>
    private void DrawMatches(ListView listView, Attribute attr, object key, string name, int column, int row, int visible)
    {
        if (Search is not { } pattern || visible <= 0)
        {
            return;
        }

        foreach (SearchMatch match in pattern.Matches(name))
        {
            int offset = TextWidth.Columns(name[..match.Start]);
            int room = visible - offset;
            if (room <= 0)
            {
                continue;
            }

            bool active = ActiveMatch is { } current
                && ReferenceEquals(current.Key, key)
                && current.Start == match.Start
                && current.Length == match.Length;
            listView.Move(column + offset, row);
            listView.SetAttribute(active ? SearchColors.Active(attr) : SearchColors.Match(attr));
            listView.AddStr(TextWidth.Truncate(name.Substring(match.Start, match.Length), room));
        }
    }

    /// <summary>Draws the visible text of a name at a column, in its attribute. Nothing is drawn for empty text.</summary>
    private static void DrawName(ListView listView, Attribute attr, string visible, int column, int row)
    {
        if (visible.Length == 0)
        {
            return;
        }

        listView.Move(column, row);
        listView.SetAttribute(attr);
        listView.AddStr(visible);
    }

    /// <summary>
    /// The attribute of a group or command name: on <paramref name="color"/> when the row is focused (see <see cref="SelectionColors.OnOwnColor"/>,
    /// which dims a blocked name itself), otherwise <paramref name="color"/> on the normal background, dimmed when
    /// <paramref name="blocked"/>. The style is <paramref name="style"/> in both cases.
    /// </summary>
    private static Attribute NameAttribute(RowPaint paint, Color color, TextStyle style, bool blocked)
    {
        if (paint.Focused)
        {
            return SelectionColors.OnOwnColor(color, style, blocked);
        }

        var attr = new Attribute(color, paint.Normal.Background, style);
        return blocked ? ListColors.Dim(attr) : attr;
    }

    /// <summary>
    /// The attribute of a span of a detail line: the time in its color, a state in its status color, a duration in its color, a count in
    /// the warning color, and plain text in the faint normal color. Colored spans are not faint. Dimmed when <paramref name="blocked"/>.
    /// </summary>
    private static Attribute SpanAttribute(DetailSpanKind kind, StatusKind status, Attribute normal, bool blocked)
    {
        Color background = normal.Background;
        Attribute attr = kind switch
        {
            DetailSpanKind.Time => new Attribute(ListColors.Time(background), background, TextStyle.None),
            DetailSpanKind.State => new Attribute(StatusColors.For(status, background, normal.Foreground), background, TextStyle.None),
            DetailSpanKind.Duration => new Attribute(ListColors.Duration(background), background, TextStyle.None),
            DetailSpanKind.Count => new Attribute(StatusColors.For(StatusKind.Warning, background, normal.Foreground), background, TextStyle.None),
            _ => new Attribute(normal.Foreground, background, TextStyle.Faint),
        };
        return blocked ? ListColors.Dim(attr) : attr;
    }

    /// <summary>
    /// The text of a line from column <paramref name="from"/> up to column <paramref name="to"/> (exclusive), without the trailing
    /// spaces, which are the padding of the line. A grapheme that is cut by either end is left out.
    /// </summary>
    private static string CellsOf(string line, int from, int to)
    {
        var sb = new StringBuilder();
        int column = 0;
        foreach ((int offset, int length, int width) in TextWidth.Graphemes(line))
        {
            if (column >= from && column + width <= to)
            {
                sb.Append(line, offset, length);
            }

            column += width;
        }

        return sb.ToString().TrimEnd(' ');
    }

    /// <summary>The normal attribute of a row, the focus attribute, and whether the row is focused (its name is drawn on its own color, see <see cref="SelectionColors.OnOwnColor"/>).</summary>
    private readonly record struct RowPaint(Attribute Normal, Attribute Focus, bool Focused);
}
