using Cfgedit.Core.Schema;
using Cfgedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Cfgedit.Tests;

/// <summary>
/// The list dialog (<see cref="ListRowsDialog"/>) as drawn and as driven: its layout at 80 by 24 (side by side) and at 40 by 12 (stacked), the
/// detail pane following the highlighted row, scrolling in a list of 60 rows, the filter line (typing, Backspace, Enter returns the original
/// index), Esc, a plain list with no pane, and a wide name. Each dialog runs under a <see cref="DialogWatch"/>, which closes a dialog left open.
/// This is a partial of <see cref="EditingWindowTests"/> so that the watch and the screen helpers are the same ones the other dialog tests use.
/// </summary>
public sealed partial class EditingWindowTests
{
    private const string ListTitle = "$.servers[0]";

    [Fact]
    public void At_80_by_24_the_names_sit_left_a_rule_separates_the_pane_which_shows_the_highlighted_description_and_down_moves_it()
    {
        IReadOnlyList<ListRow> rows = SuggestionRows.Properties(PropertySuggestions());
        TerminalScreen? first = null;
        TerminalScreen? second = null;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        using (var watch = new DialogWatch(app, "the property list", view => view is ListRowsDialog, view =>
               {
                   first = TerminalHarness.Snapshot(app, view, 80, 24);
                   view.NewKeyDownEvent(Key.CursorDown);
                   second = TerminalHarness.Snapshot(app, view, 80, 24);
                   view.NewKeyDownEvent(Key.Esc);
               }, null))
        {
            ListRowsDialog.Ask(app, ListTitle, rows);
            watch.Finish();
        }

        Assert.NotNull(first);
        Assert.NotNull(second);

        // The dialog is 80 wide and 12 tall, so its top border is row 6. The filter line is row 7, the body rows 8 to 15.
        Assert.Equal(6, first.RowOf(ListTitle));
        Assert.Equal("Type to filter", Cells(first, 7, 1, 14));

        // The names are in columns 1 to 12, the rule is column 13 and the pane is columns 14 to 78.
        Assert.Equal("name", Cells(first, 8, 1, 12).TrimEnd());
        Assert.Equal("port  *", Cells(first, 9, 1, 12).TrimEnd());
        Assert.Equal("old", Cells(first, 10, 1, 12).TrimEnd());
        Assert.Equal("Other key…", Cells(first, 11, 1, 12).TrimEnd());
        for (int row = 8; row <= 15; row++)
        {
            Assert.Equal("│", Cells(first, row, 13, 1));
        }

        Assert.Equal("The name.", Cells(first, 8, 14, 64).TrimEnd());
        Assert.Equal("Type: any", Cells(first, 10, 14, 64).TrimEnd());

        // Down selects port: the pane now shows its description and its required mark.
        Assert.Equal("Port of the server.", Cells(second, 8, 14, 64).TrimEnd());
        Assert.Equal("Required.", Cells(second, 11, 14, 64).TrimEnd());
    }

    [Fact]
    public void At_40_by_12_the_pane_is_stacked_under_the_list_after_a_rule_and_the_last_row_is_not_hidden_under_the_border()
    {
        IReadOnlyList<ListRow> rows = SuggestionRows.Properties(PropertySuggestions());
        TerminalScreen? shown = null;
        TerminalScreen? last = null;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(40, 12);
        using (var watch = new DialogWatch(app, "the property list", view => view is ListRowsDialog, view =>
               {
                   shown = TerminalHarness.Snapshot(app, view, 40, 12);
                   view.NewKeyDownEvent(Key.End);
                   last = TerminalHarness.Snapshot(app, view, 40, 12);
                   view.NewKeyDownEvent(Key.Esc);
               }, null))
        {
            ListRowsDialog.Ask(app, ListTitle, rows);
            watch.Finish();
        }

        Assert.NotNull(shown);
        Assert.NotNull(last);

        // The frame is 40 by 12 and the border is drawn one column and one row short of it (the shadow): the title is row 0, the filter row 1, the
        // list rows 2 to 4, the rule row 5, the pane rows 6 to 9, the bottom border row 10, and row 11 is the shadow.
        Assert.Equal(0, shown.RowOf(ListTitle));
        Assert.Equal("Type to filter", Cells(shown, 1, 1, 14));

        // Four rows in three list rows: the scroll bar takes the list's last column (37), so the names have 36 columns.
        Assert.Equal("name", Cells(shown, 2, 1, 36).TrimEnd());
        Assert.Equal("old", Cells(shown, 4, 1, 36).TrimEnd());
        Assert.Equal(new string('─', 37), Cells(shown, 5, 1, 37));
        Assert.Equal("The name.", Cells(shown, 6, 1, 37).TrimEnd());
        Assert.Equal("Type: any", Cells(shown, 8, 1, 37).TrimEnd());
        Assert.StartsWith("┗", Cells(shown, 10, 0, 40), StringComparison.Ordinal);

        // End selects the fourth row, which scrolls into the list: it is drawn on the last list row, just above the rule, and the bottom border
        // stays on its own row.
        Assert.Equal("Other key…", Cells(last, 4, 1, 36).TrimEnd());
        Assert.StartsWith("┗", Cells(last, 10, 0, 40), StringComparison.Ordinal);
    }

    [Fact]
    public void With_60_rows_End_selects_the_last_and_draws_it_and_PageDown_scrolls_the_list()
    {
        IReadOnlyList<ListRow> rows = Enumerable.Range(0, 60)
            .Select(index => new ListRow($"item{index:00}", Dim: false, Help: new SchemaHelp { Description = $"Item {index}." }))
            .ToList();
        TerminalScreen? atEnd = null;
        TerminalScreen? afterPageDown = null;
        int? selectedAfterPageDown = null;
        int? selectedAtEnd = null;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        using (var watch = new DialogWatch(app, "the long list", view => view is ListRowsDialog, view =>
               {
                   view.NewKeyDownEvent(Key.End);
                   selectedAtEnd = ((ListRowsDialog)view).List.SelectedItem;
                   atEnd = TerminalHarness.Snapshot(app, view, 80, 24);
                   view.NewKeyDownEvent(Key.Home);
                   view.NewKeyDownEvent(Key.PageDown);
                   selectedAfterPageDown = ((ListRowsDialog)view).List.SelectedItem;
                   afterPageDown = TerminalHarness.Snapshot(app, view, 80, 24);
                   view.NewKeyDownEvent(Key.Esc);
               }, null))
        {
            ListRowsDialog.Ask(app, ListTitle, rows);
            watch.Finish();
        }

        Assert.Equal(59, selectedAtEnd);
        Assert.NotNull(atEnd);
        // The list is 12 columns: the name in 11 and the scroll bar in the last, which shows the list is at its end.
        Assert.Equal("item59".PadRight(11) + "▼", Cells(atEnd, atEnd.RowOf("item59"), 1, 12));
        // The pane describes the highlighted row from its top line (row 2: the filter is row 1), wherever the row is in the list.
        Assert.Equal("Item 59.", Cells(atEnd, 2, 14, 64).TrimEnd());
        Assert.DoesNotContain("item00", Drawn(atEnd), StringComparison.Ordinal);

        Assert.NotNull(afterPageDown);
        // A page is the list's twenty visible rows: from the first row, Page Down selects the twenty-first, and it is drawn.
        Assert.Equal(20, selectedAfterPageDown);
        Assert.Equal("item20", Cells(afterPageDown, afterPageDown.RowOf("item20"), 1, 11).TrimEnd());
        Assert.Equal("Item 20.", Cells(afterPageDown, 2, 14, 64).TrimEnd());
    }

    [Fact]
    public void Typing_po_filters_to_the_matching_rows_and_the_extra_row_and_Enter_returns_the_original_index()
    {
        IReadOnlyList<ListRow> rows = SuggestionRows.Properties(PropertySuggestions());
        var visible = new List<string[]>();
        TerminalScreen? typed = null;
        int? chosen;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        using (var watch = new DialogWatch(app, "the property list", view => view is ListRowsDialog, view =>
               {
                   visible.Add(((ListRowsDialog)view).VisibleTexts.ToArray());
                   foreach (char letter in "po")
                   {
                       view.NewKeyDownEvent(new Key(letter));
                   }

                   visible.Add(((ListRowsDialog)view).VisibleTexts.ToArray());
                   typed = TerminalHarness.Snapshot(app, view, 80, 24);
                   view.NewKeyDownEvent(Key.Enter);
               }, null))
        {
            chosen = ListRowsDialog.Ask(app, ListTitle, rows);
            watch.Finish();
        }

        // Before typing every row is shown; "po" keeps "port  *" (the match, in the list's order) and the extra "Other key…" (which has no "po").
        Assert.Equal(new[] { "name", "port  *", "old", "Other key…" }, visible[0]);
        Assert.Equal(new[] { "port  *", "Other key…" }, visible[1]);
        Assert.NotNull(typed);
        Assert.Equal("po", Cells(typed, 7, 1, 14).TrimEnd());

        // The row is the second of the four rows: the index returned is its original index, 1.
        Assert.Equal(1, chosen);
    }

    [Fact]
    public void Backspace_restores_the_filter_and_the_placeholder_shows_while_it_is_empty()
    {
        IReadOnlyList<ListRow> rows = SuggestionRows.Properties(PropertySuggestions());
        var visible = new List<string[]>();
        TerminalScreen? empty = null;
        TerminalScreen? typed = null;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        using (var watch = new DialogWatch(app, "the property list", view => view is ListRowsDialog, view =>
               {
                   empty = TerminalHarness.Snapshot(app, view, 80, 24);
                   foreach (char letter in "po")
                   {
                       view.NewKeyDownEvent(new Key(letter));
                   }

                   typed = TerminalHarness.Snapshot(app, view, 80, 24);
                   view.NewKeyDownEvent(Key.Backspace);
                   view.NewKeyDownEvent(Key.Backspace);
                   visible.Add(((ListRowsDialog)view).VisibleTexts.ToArray());
                   view.NewKeyDownEvent(Key.Esc);
               }, null))
        {
            ListRowsDialog.Ask(app, ListTitle, rows);
            watch.Finish();
        }

        Assert.NotNull(empty);
        Assert.NotNull(typed);

        // The hint is dim while the filter is empty, and gone once something is typed.
        Assert.Equal("Type to filter", Cells(empty, 7, 1, 14));
        Assert.True(StyleOf(empty, "Type to filter").HasFlag(TextStyle.Faint));
        Assert.DoesNotContain("Type to filter", Drawn(typed), StringComparison.Ordinal);

        Assert.Equal(new[] { "name", "port  *", "old", "Other key…" }, visible[0]);
    }

    [Fact]
    public void Esc_closes_the_list_dialog_with_a_filter_typed_and_chooses_nothing()
    {
        IReadOnlyList<ListRow> rows = SuggestionRows.Properties(PropertySuggestions());
        int? chosen;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        using (var watch = new DialogWatch(app, "the property list", view => view is ListRowsDialog, view =>
               {
                   view.NewKeyDownEvent(new Key('p'));
                   view.NewKeyDownEvent(Key.Esc);
               }, null))
        {
            chosen = ListRowsDialog.Ask(app, ListTitle, rows);
            watch.Finish();
        }

        Assert.Null(chosen);
    }

    [Fact]
    public void A_list_with_no_help_has_no_pane_and_is_as_narrow_as_its_rows_and_its_title()
    {
        IReadOnlyList<ListRow> rows = [new ListRow("alpha", Dim: false), new ListRow("be", Dim: false)];
        TerminalScreen? shown = null;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        using (var watch = new DialogWatch(app, "the plain list", view => view is ListRowsDialog, view =>
               {
                   shown = TerminalHarness.Snapshot(app, view, 80, 24);
                   view.NewKeyDownEvent(Key.Esc);
               }, null))
        {
            ListRowsDialog.Ask(app, "Props", rows);
            watch.Finish();
        }

        Assert.NotNull(shown);

        // Eleven columns (the title with its brackets), centred: the border is columns 34 to 43, and column 44 is the shadow. The frame is six
        // rows, centred: its top border is row 9.
        Assert.Equal(9, shown.RowOf("Props"));

        // The dialog's border is the heavy one: ┏ ┓ for the corners, ┃ for the sides.
        Assert.Equal("┏", Cells(shown, 9, 34, 1));
        Assert.Equal("┓", Cells(shown, 9, 43, 1));
        Assert.Equal("┃", Cells(shown, 10, 34, 1));

        // The filter line is the list's eight columns, so the hint is cut to them.
        Assert.Equal("Type to…", Cells(shown, 10, 35, 8));
        Assert.Equal("┃alpha   ┃", Cells(shown, 11, 34, 10));
        Assert.Equal("┃be      ┃", Cells(shown, 12, 34, 10));
        Assert.DoesNotContain("Type:", Drawn(shown), StringComparison.Ordinal);
    }

    [Fact]
    public void A_wide_name_keeps_the_rule_in_its_column_and_its_pane_in_the_pane()
    {
        IReadOnlyList<ListRow> rows =
        [
            new ListRow("名前", Dim: false, Help: new SchemaHelp { Description = "Name in Japanese." }),
            new ListRow("port", Dim: false, Help: new SchemaHelp { Description = "Port." }),
        ];
        TerminalScreen? shown = null;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        using (var watch = new DialogWatch(app, "the wide list", view => view is ListRowsDialog, view =>
               {
                   shown = TerminalHarness.Snapshot(app, view, 80, 24);
                   view.NewKeyDownEvent(Key.Esc);
               }, null))
        {
            ListRowsDialog.Ask(app, ListTitle, rows);
            watch.Finish();
        }

        Assert.NotNull(shown);

        // The rule is in column 13 on every body row, wide names or not, and the pane's first line starts in column 14.
        for (int row = 8; row <= 15; row++)
        {
            Assert.Equal("│", Cells(shown, row, 13, 1));
        }

        Assert.Equal("Name in Japanese.", Cells(shown, 8, 14, 64).TrimEnd());

        // The driver keeps the second column of a wide character as a space cell, so the name is "名", a space, "前" and a space: four
        // columns, then the padding to the name column's twelve.
        Assert.Equal("名 前" + new string(' ', 9), Cells(shown, 8, 1, 12));
        Assert.Equal("port", Cells(shown, 9, 1, 12).TrimEnd());
    }

    // The graphemes of a screen row, from a column for a count of cells, as one string (untrimmed).
    private static string Cells(TerminalScreen screen, int row, int column, int count) =>
        string.Concat(screen.Cells[row].Skip(column).Take(count).Select(cell => cell.Grapheme));
}
