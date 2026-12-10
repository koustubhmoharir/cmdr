using System.Collections;
using System.Collections.Specialized;
using Terminal.Gui.Drawing;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// The rows of a <see cref="ChoicePicker"/>'s popup of values. Each value is drawn in the row's attribute (Active for the highlighted row,
/// Normal for the others), and the parts that match the field's text are drawn bold and underlined on top of it. The matching is the
/// one of <see cref="Matching"/>: a case-insensitive substring, every occurrence marked. An empty text marks nothing. Values
/// wider than the popup are cut at the last grapheme that fits. UI thread only.
/// </summary>
public sealed class ChoiceListSource : IListDataSource
{
    private readonly IReadOnlyList<string> _values;
    private readonly string _text;

    /// <param name="values">The values shown, in order.</param>
    /// <param name="text">The field's text, whose matches are marked. Empty marks nothing.</param>
    public ChoiceListSource(IReadOnlyList<string> values, string text)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(text);
        _values = values;
        _text = text;
    }

    public int Count => _values.Count;

    public int MaxItemLength => _values.Count == 0 ? 0 : _values.Max(TextWidth.Columns);

    public bool SuspendCollectionChangedEvent { get; set; }

    // The values never change after construction; the popup replaces the whole source instead.
    public event NotifyCollectionChangedEventHandler? CollectionChanged
    {
        add { }
        remove { }
    }

    // Nothing is marked: the popup shows the highlight, not check marks.
    public bool IsMarked(int item) => false;

    public void SetMark(int item, bool value)
    {
    }

    public bool RenderMark(ListView listView, int item, int row, bool isMarked, bool markMultiple) => false;

    public IList ToList() => _values.ToList();

    /// <summary>
    /// Draws the value of a row over <paramref name="width"/> columns from <paramref name="col"/>, padded with spaces. The attribute the
    /// list set before this call is restored at the end, as <see cref="CommandListSource"/> does.
    /// </summary>
    public void Render(ListView listView, bool selected, int item, int col, int row, int width, int viewportX)
    {
        if (item < 0 || item >= _values.Count)
        {
            return;
        }

        Attribute entryAttr = listView.GetCurrentAttribute();
        try
        {
            RenderValue(listView, selected, _values[item], col, row, width);
        }
        finally
        {
            listView.SetAttribute(entryAttr);
        }
    }

    public void Dispose()
    {
    }

    /// <summary>
    /// The values that match the text: those that contain it, ignoring case, in the order given. Empty text matches all of them. Pure.
    /// </summary>
    /// <param name="values">The values to match, in order.</param>
    /// <param name="text">The text to look for.</param>
    public static IReadOnlyList<string> Matching(IReadOnlyList<string> values, string text)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(text);

        return MatchingPositions(values, text).Select(position => values[position]).ToList();
    }

    /// <summary>The positions in <paramref name="values"/> of the values that match <paramref name="text"/>, in order. Pure.</summary>
    internal static IReadOnlyList<int> MatchingPositions(IReadOnlyList<string> values, string text)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(text);

        var positions = new List<int>();
        for (int position = 0; position < values.Count; position++)
        {
            if (values[position].Contains(text, StringComparison.OrdinalIgnoreCase))
            {
                positions.Add(position);
            }
        }

        return positions;
    }

    /// <summary>The character ranges of <paramref name="value"/> that match <paramref name="text"/>, left to right, without overlap. Pure.</summary>
    internal static IReadOnlyList<(int Start, int Length)> MatchRanges(string value, string text)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(text);

        var ranges = new List<(int Start, int Length)>();
        if (text.Length == 0)
        {
            return ranges;
        }

        int from = 0;
        while (from <= value.Length - text.Length)
        {
            int at = value.IndexOf(text, from, StringComparison.OrdinalIgnoreCase);
            if (at < 0)
            {
                break;
            }

            ranges.Add((at, text.Length));
            from = at + text.Length;
        }

        return ranges;
    }

    private void RenderValue(ListView listView, bool selected, string raw, int col, int row, int width)
    {
        string value = TextWidth.Clean(raw);
        Attribute plain = listView.GetAttributeForRole(selected ? VisualRole.Active : VisualRole.Normal);
        Attribute marked = new Attribute(plain.Foreground, plain.Background, plain.Style | TextStyle.Bold | TextStyle.Underline);
        IReadOnlyList<(int Start, int Length)> ranges = MatchRanges(value, _text);

        listView.Move(col, row);
        Attribute current = plain;
        listView.SetAttribute(current);
        int used = 0;
        foreach ((int offset, int length, int cellWidth) in TextWidth.Graphemes(value))
        {
            if (used + cellWidth > width)
            {
                break;
            }

            Attribute wanted = ranges.Any(range => offset >= range.Start && offset < range.Start + range.Length) ? marked : plain;
            if (wanted != current)
            {
                listView.SetAttribute(wanted);
                current = wanted;
            }

            listView.AddStr(value.Substring(offset, length));
            used += cellWidth;
        }

        if (used < width)
        {
            if (current != plain)
            {
                listView.SetAttribute(plain);
            }

            listView.AddStr(new string(' ', width - used));
        }
    }
}
