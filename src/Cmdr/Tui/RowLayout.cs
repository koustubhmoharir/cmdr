using Cmdr.Core.Config;
using Cmdr.Core.Session;
using Shared.Tui;

namespace Cmdr.Tui;

/// <summary>
/// The text of the main line of a command: the full line (exactly the requested width, or empty for width 0), the column of
/// the status glyph and the column of the name (-1 when that part is not visible).
/// </summary>
internal readonly record struct CommandMainText(string Text, int GlyphColumn, int NameColumn);

/// <summary>The kind of a span of a command's detail line (see <see cref="RowLayout.CommandDetailSpans"/>), for its color.</summary>
internal enum DetailSpanKind
{
    /// <summary>Text drawn in the normal faint color: "not started", "preparing env…", the gaps and the ellipsis.</summary>
    Plain,

    /// <summary>The start time.</summary>
    Time,

    /// <summary>A state word of the detail, such as <c>ready</c> or <c>exit 1</c>.</summary>
    State,

    /// <summary>An elapsed time of the detail.</summary>
    Duration,

    /// <summary>A count of the detail, such as <c>2 left</c>.</summary>
    Count,
}

/// <summary>
/// A span of a command's detail line: its column relative to the start of the line (the indent included), its text, and its kind.
/// </summary>
internal readonly record struct DetailSpan(int Column, string Text, DetailSpanKind Kind);

/// <summary>
/// The text of a file row: the full line (exactly the requested width, or empty for width 0), and the column and text of its
/// " (base)" marker (<c>BaseColumn</c> is -1 and <c>BaseText</c> empty when no marker is shown).
/// </summary>
internal readonly record struct FileHeaderText(string Text, int BaseColumn, string BaseText);

/// <summary>
/// The text of a group header: the full line (exactly the requested width, or the indent alone, or empty for width 0), and the column
/// and text of its "[mode]" label (<c>ModeColumn</c> is the column of the "[" relative to the start of the line, and <c>ModeText</c>
/// the label as it is visible: cut when the width cuts it. <c>ModeColumn</c> is -1 and <c>ModeText</c> empty when it is not visible).
/// </summary>
internal readonly record struct GroupHeaderText(string Text, int ModeColumn, string ModeText);

/// <summary>Pure text layout of the command list. Every result is exactly the requested width (or empty for width 0).</summary>
internal static class RowLayout
{
    /// <summary>
    /// Column of the selection mark in a command's main line. It is always the extreme left column, whatever the depth of the
    /// command's group.
    /// </summary>
    public const int MarkColumn = 0;

    /// <summary>
    /// Column of the status glyph in a command's main line, relative to the indent of the command's group: mark + spaces + glyph,
    /// with the mark at <see cref="MarkColumn"/>. It is the same column as the ▾/▸ of a group header one depth deeper (a sibling
    /// of the command).
    /// </summary>
    public const int GlyphColumn = 2;

    /// <summary>
    /// Column of the name in a command's main line, relative to the indent of the command's group, and the offset of its detail
    /// line. It is the same column as the name of a group header one depth deeper.
    /// </summary>
    public const int NameColumn = 4;

    private const string Marked = "→";
    private const string Unmarked = " ";
    private const string NoValue = "—";
    private const string NotStartedText = "not started";

    /// <summary>The detail of a command whose environment scripts are running before its start (see <see cref="FormatCommandDetail"/>).</summary>
    public const string PreparingText = "preparing env…";
    private const string BaseMarker = " (base)";

    /// <summary>Columns of indentation per nesting depth. Depth 0 (a file row) has none; a top-level group is at depth 1 (see <see cref="TreeRows.ListDepth"/>).</summary>
    public const int IndentPerDepth = 2;

    /// <summary>The indentation in columns of an item at the given depth.</summary>
    public static int IndentOf(int depth) => IndentPerDepth * Math.Max(0, depth);

    /// <summary>
    /// Column of the ▾ or ▸ in a group header at the given depth. The header has no mark column: the glyph follows its indent,
    /// so it is the same column as the glyph of a command one depth shallower (see <see cref="GlyphColumn"/>).
    /// </summary>
    public static int GroupGlyphColumn(int depth) => IndentOf(depth);

    /// <summary>Column of the name in a command's detail line, for a command whose group is at <paramref name="depth"/>.</summary>
    public static int CommandDetailIndent(int depth) => NameColumn + IndentOf(depth);

    /// <summary>
    /// Formats the main line of a command: <c>"&lt;mark&gt;&lt;indent&gt; &lt;glyph&gt; &lt;name…&gt;"</c>, where the mark is "→" when marked
    /// and " " otherwise, always at <see cref="MarkColumn"/> (column 0), and the indent is <see cref="IndentOf"/> the depth of the
    /// command's group. The name uses all remaining width and is truncated with an ellipsis only when it does not fit. Narrow
    /// widths drop the name first, then the glyph; a width that does not pass the indent gives a blank line. The returned columns
    /// are relative to the start of the line.
    /// </summary>
    public static CommandMainText FormatCommandMain(int width, bool marked, string glyph, string name, int depth = 0)
    {
        ArgumentNullException.ThrowIfNull(glyph);
        ArgumentNullException.ThrowIfNull(name);

        if (width <= 0)
        {
            return new CommandMainText(string.Empty, -1, -1);
        }

        int shift = IndentOf(depth);
        int glyphColumn = GlyphColumn + shift;
        int nameColumn = NameColumn + shift;
        string prefix = (marked ? Marked : Unmarked) + new string(' ', shift + 1) + glyph + " ";
        if (width <= nameColumn)
        {
            // Name hidden. When even the indent does not fit, the line is blank; otherwise it is the prefix (mark included), cut to the width.
            string head = width <= shift ? new string(' ', width) : TextWidth.Fit(prefix, width);
            return new CommandMainText(head, width > glyphColumn ? glyphColumn : -1, -1);
        }

        string body = prefix + TextWidth.Fit(name, width - nameColumn);
        return new CommandMainText(body, glyphColumn, nameColumn);
    }

    /// <summary>
    /// Formats the detail line of a command: the start time and the detail text, separated by two spaces, indented by
    /// <paramref name="indent"/> columns. A command that was never started reads "not started". While its environment scripts
    /// run (<paramref name="preparing"/>), the detail text reads "preparing env…" in place of the status's detail, and the
    /// "not started" text does not apply. Exactly <paramref name="width"/> wide.
    /// </summary>
    public static string FormatCommandDetail(int width, int indent, StatusText status, bool preparing = false)
    {
        if (width <= 0)
        {
            return string.Empty;
        }

        int shift = Math.Clamp(indent, 0, width);
        int room = width - shift;
        string body = room > 0 ? TextWidth.Fit(DetailBody(status, preparing), room) : string.Empty;
        return new string(' ', shift) + body;
    }

    /// <summary>
    /// The spans of the detail line of a command, for coloring it over the text <see cref="FormatCommandDetail"/> draws. The spans
    /// hold the same visible text: concatenated at their columns, they give the line after its indent, and the columns left between
    /// them are spaces. A column is relative to the start of the line, so the indent is included. The start time is
    /// <see cref="DetailSpanKind.Time"/>, the two-space gap and each part's <see cref="DetailPart.Before"/> are
    /// <see cref="DetailSpanKind.Plain"/>, and each part is its kind. "not started" and "preparing env…" are plain. A span cut by
    /// the width is cut to the columns that <see cref="FormatCommandDetail"/> keeps, and the ellipsis it adds at the end is a
    /// plain span. Spans past the width are dropped. Empty for width 0.
    /// </summary>
    /// <param name="width">The width of the line.</param>
    /// <param name="indent">The indent of the line, as for <see cref="FormatCommandDetail"/>.</param>
    /// <param name="status">The status of the command, for its start time and the "not started" text.</param>
    /// <param name="parts">The parts of the detail, as <see cref="StatusFormatter.DetailParts"/> gives them for the same status.</param>
    /// <param name="preparing">As for <see cref="FormatCommandDetail"/>: the parts are replaced by <see cref="PreparingText"/>.</param>
    public static IReadOnlyList<DetailSpan> CommandDetailSpans(int width, int indent, StatusText status, IReadOnlyList<DetailPart> parts, bool preparing = false)
    {
        ArgumentNullException.ThrowIfNull(parts);

        if (width <= 0)
        {
            return Array.Empty<DetailSpan>();
        }

        int shift = Math.Clamp(indent, 0, width);
        int room = width - shift;
        if (room <= 0)
        {
            return Array.Empty<DetailSpan>();
        }

        // The untruncated body, with the columns relative to its start.
        var body = new List<DetailSpan>();
        int column = 0;
        void Add(string text, DetailSpanKind kind)
        {
            if (text.Length == 0)
            {
                return;
            }

            body.Add(new DetailSpan(column, text, kind));
            column += TextWidth.Columns(text);
        }

        string detail = string.Concat(parts.Select(part => part.Before + part.Text));
        bool started = !string.IsNullOrEmpty(status.Started) && status.Started != NoValue;
        if (!preparing && status.Kind == StatusKind.Idle)
        {
            Add(NotStartedText, DetailSpanKind.Plain);
        }
        else if (preparing)
        {
            if (started)
            {
                Add(status.Started, DetailSpanKind.Time);
                Add("  ", DetailSpanKind.Plain);
            }

            Add(PreparingText, DetailSpanKind.Plain);
        }
        else
        {
            if (started)
            {
                Add(status.Started, DetailSpanKind.Time);
            }

            if (detail.Length > 0)
            {
                if (started)
                {
                    Add("  ", DetailSpanKind.Plain);
                }

                foreach (DetailPart part in parts)
                {
                    Add(part.Before, DetailSpanKind.Plain);
                    Add(part.Text, SpanKindOf(part.Kind));
                }
            }
        }

        string bodyText = string.Concat(body.Select(span => span.Text));
        var spans = new List<DetailSpan>(body.Count + 1);
        if (TextWidth.Columns(bodyText) <= room)
        {
            spans.AddRange(body.Select(span => span with { Column = span.Column + shift }));
            return spans;
        }

        // The cut is the one Fit makes: the kept text is the longest prefix that leaves a column for the ellipsis.
        int keep = TextWidth.Columns(Prefix(bodyText, room - 1));
        foreach (DetailSpan span in body)
        {
            if (span.Column >= keep)
            {
                continue;
            }

            string kept = Prefix(span.Text, keep - span.Column);
            if (kept.Length > 0)
            {
                spans.Add(new DetailSpan(span.Column + shift, kept, span.Kind));
            }
        }

        spans.Add(new DetailSpan(keep + shift, "…", DetailSpanKind.Plain));
        return spans;
    }

    /// <summary>The longest prefix of <paramref name="text"/> whose graphemes fit in <paramref name="width"/> columns.</summary>
    private static string Prefix(string text, int width)
    {
        var sb = new System.Text.StringBuilder();
        int used = 0;
        foreach ((int offset, int length, int w) in TextWidth.Graphemes(text))
        {
            if (used + w > width)
            {
                break;
            }

            sb.Append(text, offset, length);
            used += w;
        }

        return sb.ToString();
    }

    private static DetailSpanKind SpanKindOf(DetailPartKind kind) => kind switch
    {
        DetailPartKind.State => DetailSpanKind.State,
        DetailPartKind.Duration => DetailSpanKind.Duration,
        DetailPartKind.Count => DetailSpanKind.Count,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown detail part kind."),
    };

    /// <summary>The mode as the UI names it: "parallel", "sequential" or "exclusive".</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="mode"/> is not a known mode.</exception>
    internal static string ModeText(GroupMode mode) => mode switch
    {
        GroupMode.Parallel => "parallel",
        GroupMode.Sequential => "sequential",
        GroupMode.Exclusive => "exclusive",
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown group mode."),
    };

    /// <summary>
    /// Formats a group header: <c>"▾ &lt;name&gt;  [parallel|sequential|exclusive]"</c>, followed by <c>"  ▶ sequence running"</c> while a
    /// sequence runs. A collapsed header shows <c>"▸"</c> and <paramref name="summary"/> after the mode. The header is indented by
    /// <see cref="IndentOf"/> <paramref name="depth"/>. Truncated and padded to <paramref name="width"/>. The "[mode]" label is
    /// reported with its column and visible text (see <see cref="GroupHeaderText"/>), so that it can be drawn faint.
    /// </summary>
    public static GroupHeaderText FormatGroupRow(int width, string name, GroupMode mode, bool sequenceRunning, bool collapsed, string summary, int depth = 0)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(summary);

        int shift = IndentOf(depth);
        if (width <= shift)
        {
            return new GroupHeaderText(new string(' ', Math.Max(width, 0)), -1, string.Empty);
        }

        // The label follows the head ("▾ name") and two spaces. The summary of a collapsed header comes before the sequence
        // marker, so that it is the part that stays visible when narrow.
        string head = (collapsed ? "▸ " : "▾ ") + name + "  ";
        string label = "[" + ModeText(mode) + "]";
        string text = head + label
            + (collapsed && summary.Length > 0 ? "  " + summary : string.Empty)
            + (sequenceRunning ? "  ▶ sequence running" : string.Empty);

        int room = width - shift;
        string fitted = TextWidth.Fit(text, room);
        int modeColumn = TextWidth.Columns(head);
        int labelStart = head.Length;

        // Fit only changes the text from its cut point on, so while the label's column is inside the room the head is unchanged and
        // the label starts at the same char index in the fitted text. A label whose "[" the cut replaces is not visible.
        if (modeColumn >= room || labelStart >= fitted.Length || fitted[labelStart] != '[')
        {
            return new GroupHeaderText(new string(' ', shift) + fitted, -1, string.Empty);
        }

        string shown = fitted.Substring(labelStart, Math.Min(label.Length, fitted.Length - labelStart));
        return new GroupHeaderText(new string(' ', shift) + fitted, shift + modeColumn, shown);
    }

    /// <summary>
    /// Formats a file row: <c>"▾ &lt;path&gt;"</c>, or <c>"▸ &lt;path&gt;"</c> when collapsed. A file of a base file ends with a
    /// <c>" (base)"</c> marker, which the path gives way to when the line is narrow. Exactly <paramref name="width"/> wide, or empty
    /// for width 0. The file row is at depth 0: it has no indent.
    /// </summary>
    public static FileHeaderText FormatFileRow(int width, string path, bool collapsed, bool isBase)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (width <= 0)
        {
            return new FileHeaderText(string.Empty, -1, string.Empty);
        }

        string head = (collapsed ? "▸ " : "▾ ") + path;
        int markerWidth = TextWidth.Columns(BaseMarker);
        if (!isBase || width <= markerWidth)
        {
            return new FileHeaderText(TextWidth.Fit(head, width), -1, string.Empty);
        }

        // The marker stays whole: the path is cut to the room before it.
        int room = width - markerWidth;
        string shown = TextWidth.Columns(head) <= room ? head : TextWidth.Fit(head, room);
        return new FileHeaderText(TextWidth.Fit(shown + BaseMarker, width), TextWidth.Columns(shown), BaseMarker);
    }

    /// <summary>
    /// The detail text without indent: the start time and detail when there are any, otherwise the kind's own text. While preparing,
    /// the detail is <see cref="PreparingText"/> and the kind's own text does not apply.
    /// </summary>
    private static string DetailBody(StatusText status, bool preparing)
    {
        if (!preparing && status.Kind == StatusKind.Idle)
        {
            return NotStartedText;
        }

        var parts = new List<string>(2);
        if (!string.IsNullOrEmpty(status.Started) && status.Started != NoValue)
        {
            parts.Add(status.Started);
        }

        string detail = preparing ? PreparingText : status.Detail;
        if (!string.IsNullOrEmpty(detail))
        {
            parts.Add(detail);
        }

        return string.Join("  ", parts);
    }
}
