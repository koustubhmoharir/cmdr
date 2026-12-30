using Shared.Tui;
using Terminal.Gui.Input;

namespace Shared.Tui.Tests;

/// <summary>
/// The palette's rows without a user interface: the matching of a filter (every word, ignoring case, in the name and the key text), the order of the
/// commands, and the label at a width (the name at the left, the key right-aligned, cut when the width is too narrow).
/// </summary>
public sealed class CommandPaletteRowsTests
{
    private static readonly PaletteCommand Next = new("Find next", Key.F3, "F3");
    private static readonly PaletteCommand Save = new("Save", Key.S.WithCtrl, "^S");
    private static readonly PaletteCommand Previous = new("Find previous", Key.F3.WithShift, "⇧F3");
    private static readonly PaletteCommand Zoom = new("Zoom", Key.Z.WithAlt, "Alt+Z");
    private static readonly PaletteCommand[] Commands = [Next, Save, Previous, Zoom];

    [Fact]
    public void Each_section_with_a_match_has_one_heading_before_its_commands()
    {
        PaletteCommand[] sectioned =
        [
            Next with { Section = "Item" }, Save with { Section = "Item" }, Previous with { Section = "View" }, Zoom with { Section = "View" },
        ];

        IReadOnlyList<FilterRow> all = CommandPaletteRows.Rows(sectioned, string.Empty, 30);
        IReadOnlyList<FilterRow> some = CommandPaletteRows.Rows(sectioned, "find prev", 30);
        IReadOnlyList<FilterRow> none = CommandPaletteRows.Rows(sectioned, "item", 30);

        Assert.Equal([-1, 0, 1, -1, 2, 3], all.Select(row => row.Item));
        Assert.Equal(["Item", "View"], all.Where(row => row.IsHeading).Select(row => row.Label));
        Assert.Equal([-1, 2], some.Select(row => row.Item));
        Assert.Equal("View", some[0].Label);
        Assert.Empty(none);
    }

    [Fact]
    public void Only_a_faint_command_has_a_colour_of_its_own()
    {
        IReadOnlyList<FilterRow> rows = CommandPaletteRows.Rows([Next, Save with { Faint = true }], string.Empty, 30);

        Assert.Equal([null, PickerColors.Directory], rows.Select(row => row.Foreground));
    }

    [Fact]
    public void An_empty_filter_gives_every_command_in_order()
    {
        IReadOnlyList<FilterRow> rows = CommandPaletteRows.Rows(Commands, string.Empty, 30);

        Assert.Equal([0, 1, 2, 3], rows.Select(row => row.Item));
    }

    [Fact]
    public void A_blank_filter_gives_every_command()
    {
        IReadOnlyList<FilterRow> rows = CommandPaletteRows.Rows(Commands, "   ", 30);

        Assert.Equal([0, 1, 2, 3], rows.Select(row => row.Item));
    }

    [Fact]
    public void Every_word_of_the_filter_must_occur_in_the_command()
    {
        IReadOnlyList<FilterRow> rows = CommandPaletteRows.Rows(Commands, "find prev", 30);

        Assert.Equal([2], rows.Select(row => row.Item));
    }

    [Fact]
    public void The_filter_matches_the_key_text()
    {
        // "F3" is the key text of "Find next" and "⇧F3" of "Find previous"; no other command has it.
        IReadOnlyList<FilterRow> rows = CommandPaletteRows.Rows(Commands, "f3", 30);

        Assert.Equal([0, 2], rows.Select(row => row.Item));
    }

    [Fact]
    public void The_filter_matches_ignoring_case()
    {
        IReadOnlyList<FilterRow> rows = CommandPaletteRows.Rows(Commands, "SAVE", 30);

        Assert.Equal([1], rows.Select(row => row.Item));
    }

    [Fact]
    public void A_filter_with_no_match_gives_no_rows()
    {
        Assert.Empty(CommandPaletteRows.Rows(Commands, "zzz", 30));
    }

    [Fact]
    public void Matching_rows_keep_the_order_of_the_commands()
    {
        // "Find next" sorts before "Find previous" by name, but "Find previous" is listed first, so the rows keep the commands' order.
        IReadOnlyList<FilterRow> rows = CommandPaletteRows.Rows([Previous, Save, Next], "find", 30);

        Assert.Equal([0, 2], rows.Select(row => row.Item));
        Assert.StartsWith("Find previous", rows[0].Label, StringComparison.Ordinal);
        Assert.StartsWith("Find next", rows[1].Label, StringComparison.Ordinal);
    }

    [Fact]
    public void The_label_is_the_name_then_the_key_right_aligned_to_exactly_the_width()
    {
        string label = CommandPaletteRows.Label(Next, 20);

        Assert.Equal("Find next" + new string(' ', 9) + "F3", label);
        Assert.Equal(20, TextWidth.Columns(label));
    }

    [Fact]
    public void A_wide_key_text_is_measured_in_columns_to_right_align_the_label()
    {
        int keyColumns = TextWidth.Columns(Previous.KeyText);

        string label = CommandPaletteRows.Label(Previous, 24);

        Assert.Equal(24, TextWidth.Columns(label));
        Assert.EndsWith(Previous.KeyText, label, StringComparison.Ordinal);
        Assert.Equal("Find previous" + new string(' ', 24 - "Find previous".Length - keyColumns) + Previous.KeyText, label);
    }

    [Fact]
    public void A_narrow_width_cuts_the_name_and_keeps_the_gap_and_the_key()
    {
        // The key "F3" takes 2 columns and the gap 2, so the name gets 4 of 8: "Find next" cut to "Fin…".
        string label = CommandPaletteRows.Label(Next, 8);

        Assert.Equal("Fin…  F3", label);
        Assert.Equal(8, TextWidth.Columns(label));
    }

    [Fact]
    public void A_name_that_fits_keeps_the_gap_of_at_least_two_columns()
    {
        // "Save" (4), the gap (2) and "^S" (2) make exactly 8 columns.
        string label = CommandPaletteRows.Label(Save, 8);

        Assert.Equal("Save  ^S", label);
    }

    [Fact]
    public void A_key_too_wide_for_the_width_is_cut_and_shown_alone()
    {
        var command = new PaletteCommand("Fold all", Key.F1, "Ctrl+Shift+F12");

        string label = CommandPaletteRows.Label(command, 5);

        Assert.Equal("Ctrl…", label);
        Assert.Equal(5, TextWidth.Columns(label));
    }

    [Fact]
    public void A_width_that_leaves_no_room_for_the_name_shows_only_the_key()
    {
        string label = CommandPaletteRows.Label(Next, 3);

        Assert.Equal(" F3", label);
        Assert.Equal(3, TextWidth.Columns(label));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void A_width_that_is_not_positive_gives_the_empty_label(int width)
    {
        Assert.Equal(string.Empty, CommandPaletteRows.Label(Next, width));
    }

    [Fact]
    public void Rows_carry_the_labels_at_the_width()
    {
        IReadOnlyList<FilterRow> rows = CommandPaletteRows.Rows(Commands, "zoom", 12);

        FilterRow row = Assert.Single(rows);
        Assert.Equal(3, row.Item);
        Assert.Equal(CommandPaletteRows.Label(Zoom, 12), row.Label);
    }
}
