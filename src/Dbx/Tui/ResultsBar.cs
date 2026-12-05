using Shared.Tui;

namespace Dbx.Tui;

/// <summary>A part of the divider row: its text and whether it is the selected tab.</summary>
/// <param name="Text">The text.</param>
/// <param name="Selected">True for the selected tab's text.</param>
internal sealed record ResultsBarPart(string Text, bool Selected);

/// <summary>A tab's span on the divider row, in columns, with the index of the tab.</summary>
/// <param name="Tab">The index of the tab.</param>
/// <param name="Start">The first column of the tab's text.</param>
/// <param name="End">The column after the tab's text.</param>
internal readonly record struct ResultsBarTab(int Tab, int Start, int End);

/// <summary>The divider row as laid out: its parts, which together are the row, and the tabs' spans for the clicks.</summary>
/// <param name="Parts">The parts, left to right.</param>
/// <param name="Tabs">The tabs' spans, left to right; cut tabs have their ends at the width.</param>
internal sealed record ResultsBarRow(IReadOnlyList<ResultsBarPart> Parts, IReadOnlyList<ResultsBarTab> Tabs)
{
    /// <summary>The text of the row.</summary>
    public string Text => string.Concat(Parts.Select(part => part.Text));

    /// <summary>The index of the tab at a column, or -1 when the column is not on a tab.</summary>
    /// <param name="column">The column.</param>
    public int TabAt(int column)
    {
        foreach (ResultsBarTab tab in Tabs)
        {
            if (column >= tab.Start && column < tab.End)
            {
                return tab.Tab;
            }
        }

        return -1;
    }
}

/// <summary>
/// The divider row between the editor and the results: the tabs <c> Result 1 │ Result 2 │ Messages </c>, the selected one highlighted, a
/// rule filling the row, and the status at the right end with a space either side. With no labels it is <c> Results </c> and a rule, as
/// before the first run. Pure.
/// </summary>
internal static class ResultsBar
{
    private const string Divider = "│";

    /// <summary>Lays out the divider row.</summary>
    /// <param name="labels">The tab labels, in order; empty before the first run.</param>
    /// <param name="selected">The index of the selected tab, or -1.</param>
    /// <param name="status">The status text, or an empty string.</param>
    /// <param name="width">The width of the row in columns.</param>
    public static ResultsBarRow Layout(IReadOnlyList<string> labels, int selected, string status, int width)
    {
        ArgumentNullException.ThrowIfNull(labels);
        ArgumentNullException.ThrowIfNull(status);
        var parts = new List<ResultsBarPart>();
        var tabs = new List<ResultsBarTab>();
        if (width <= 0)
        {
            return new ResultsBarRow(parts, tabs);
        }

        int used = 0;
        if (labels.Count == 0)
        {
            used = AddCut(parts, " Results ", width, used);
        }
        else
        {
            for (int tab = 0; tab < labels.Count && used < width; tab++)
            {
                if (tab > 0)
                {
                    used = AddCut(parts, Divider, width, used);
                }

                string text = " " + labels[tab] + " ";
                int start = used;
                used = AddCut(parts, text, width, used, tab == selected);
                tabs.Add(new ResultsBarTab(tab, start, Math.Min(start + TextWidth.Columns(text), width)));
            }
        }

        // The rule fills the row up to the status, which keeps one rule column at least when it is cut.
        int rest = width - used;
        if (rest > 0)
        {
            string shown = status.Length == 0 ? string.Empty : " " + status + " ";
            if (TextWidth.Columns(shown) > rest - 1)
            {
                shown = rest - 1 > 0 ? TextWidth.Truncate(shown, rest - 1) : string.Empty;
            }

            used = AddCut(parts, new string('─', rest - TextWidth.Columns(shown)), width, used);
            if (shown.Length > 0)
            {
                parts.Add(new ResultsBarPart(shown, false));
            }
        }

        return new ResultsBarRow(parts, tabs);
    }

    // Appends text to the parts, cut to the width left after the used columns, and returns the columns used so far.
    private static int AddCut(List<ResultsBarPart> parts, string text, int width, int used, bool selected = false)
    {
        string shown = TextWidth.Columns(text) <= width - used ? text : TextWidth.Truncate(text, width - used);
        if (shown.Length > 0)
        {
            parts.Add(new ResultsBarPart(shown, selected));
        }

        return used + TextWidth.Columns(shown);
    }
}
