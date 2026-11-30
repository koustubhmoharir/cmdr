using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Tui;
using Shared.Tui;

namespace Cfgedit.Tests;

/// <summary>
/// The pure parts of the value helps: the rows of the value choice list and of the Ctrl+Space suggestions (their values, descriptions, the default
/// marker, deduplication by JSON text), the index of the current value and its description, the F1 text (its groups, wrapping and the empty test),
/// the help of one value, and the detail pane of a row. No terminal.
/// </summary>
public sealed class ValueHelpUnitTests
{
    private static AllowedValue Allowed(string json, string? description = null) => new(json, description);

    [Fact]
    public void The_choices_are_the_allowed_scalars_in_order_with_their_descriptions_and_containers_left_out()
    {
        var help = new SchemaHelp
        {
            Allowed =
            [
                Allowed("\"fast\"", "Quick.\n  Really quick."),
                Allowed("{\"a\":1}", "not a scalar"),
                Allowed("8080"),
                Allowed("null"),
            ],
        };

        IReadOnlyList<ValueChoice> choices = ValueRows.Scalars(help);

        Assert.Equal(3, choices.Count);
        Assert.Equal(JsonValueKind.String, choices[0].Kind);
        Assert.Equal("fast", choices[0].FieldText);
        Assert.Equal("Quick. Really quick.", choices[0].Description);
        Assert.Equal(JsonValueKind.Number, choices[1].Kind);
        Assert.Equal("8080", choices[1].Display);
        Assert.Null(choices[1].Description);
        Assert.Equal(JsonValueKind.Null, choices[2].Kind);
        Assert.Equal("null", choices[2].Display);
    }

    [Fact]
    public void An_empty_string_shows_as_two_quotes_and_its_field_text_is_empty()
    {
        IReadOnlyList<ValueChoice> choices = ValueRows.Scalars(new SchemaHelp { Allowed = [Allowed("\"\"")] });

        Assert.Equal("\"\"", choices[0].Display);
        Assert.Equal(string.Empty, choices[0].FieldText);
    }

    [Fact]
    public void The_suggestions_are_the_allowed_then_the_examples_then_the_default_and_a_value_is_listed_once()
    {
        var help = new SchemaHelp
        {
            Allowed = [Allowed("\"web\"", "The web."), Allowed("\"api\"")],
            Examples = ["\"api\"", "\"cli\""],
            Default = "\"web\"",
        };

        IReadOnlyList<ValueChoice> rows = ValueRows.Suggestions(help);

        Assert.Equal(new[] { "web", "api", "cli" }, rows.Select(row => row.FieldText).ToArray());
        Assert.Equal("The web.", rows[0].Description);
        Assert.Equal(new[] { true, false, false }, rows.Select(row => row.IsDefault).ToArray());
    }

    [Fact]
    public void A_default_that_no_list_has_is_added_last_and_marked()
    {
        var help = new SchemaHelp { Examples = ["80", "443"], Default = "8080" };

        IReadOnlyList<ValueChoice> rows = ValueRows.Suggestions(help);

        Assert.Equal(new[] { "80", "443", "8080" }, rows.Select(row => row.FieldText).ToArray());
        Assert.Equal(new[] { false, false, true }, rows.Select(row => row.IsDefault).ToArray());
    }

    [Fact]
    public void A_row_shows_the_value_and_the_default_marker_and_its_description_is_for_the_pane()
    {
        var choice = new ValueChoice(JsonValueKind.Number, "8080", "8080", "8080", "The port number.", IsDefault: true);

        ListRow row = ValueRows.Row(choice);

        Assert.Equal("8080 (default)", row.Text);
        Assert.Equal("The port number.", row.Description);
        Assert.Null(row.Help);
        Assert.False(row.Extra);
    }

    [Fact]
    public void A_value_without_a_description_has_no_description_for_the_pane()
    {
        var choice = new ValueChoice(JsonValueKind.String, "\"web\"", "web", "web", null, IsDefault: false);

        ListRow row = ValueRows.Row(choice);

        Assert.Equal("web", row.Text);
        Assert.Null(row.Description);
    }

    [Fact]
    public void The_index_of_the_current_value_is_found_by_kind_and_for_strings_and_numbers_by_text()
    {
        IReadOnlyList<ValueChoice> choices = ValueRows.Scalars(new SchemaHelp
        {
            Allowed = [Allowed("1"), Allowed("\"a\""), Allowed("null")],
        });

        Assert.Equal(1, ValueRows.IndexOf(choices, JsonValueKind.String, "a"));
        Assert.Equal(0, ValueRows.IndexOf(choices, JsonValueKind.Number, "1"));
        Assert.Equal(2, ValueRows.IndexOf(choices, JsonValueKind.Null, string.Empty));
        Assert.Equal(-1, ValueRows.IndexOf(choices, JsonValueKind.String, "b"));
        Assert.Equal(-1, ValueRows.IndexOf(choices, JsonValueKind.True, string.Empty));
    }

    [Fact]
    public void A_help_with_no_content_is_empty_and_a_title_makes_it_not_empty()
    {
        Assert.True(HelpContent.IsEmpty(new SchemaHelp()));
        Assert.False(HelpContent.IsEmpty(new SchemaHelp { Title = "Port" }));
        Assert.False(HelpContent.IsEmpty(new SchemaHelp { Required = true }));
        Assert.False(HelpContent.IsEmpty(new SchemaHelp { Types = ["integer"] }));
    }

    [Fact]
    public void The_help_lines_group_the_topics_with_blank_lines_and_wrap_by_width()
    {
        var help = new SchemaHelp
        {
            Title = "Port",
            Description = "The port the server listens on, for every client that connects to it.",
            Types = ["integer"],
            Default = "8080",
            Examples = ["80", "443"],
            Constraints = ["1–65535"],
            Required = true,
            Deprecated = "deprecated",
            SchemaUri = "file:///schemas/cfg.schema.json#/properties/port",
        };

        // Wrapped at 32: "The port the server listens on," is 31 columns and "for" does not fit after it.
        IReadOnlyList<string> lines = HelpContent.Lines(help, 32);

        Assert.Equal("Port", lines[0]);
        Assert.Equal("The port the server listens on,", lines[1]);
        Assert.Equal("for every client that connects", lines[2]);
        Assert.Equal("to it.", lines[3]);
        Assert.Equal(string.Empty, lines[4]);
        Assert.Equal("Type: integer", lines[5]);
        Assert.Contains("Default: 8080", lines);
        Assert.Contains("Examples: 80, 443", lines);
        Assert.Contains("Constraints: 1–65535", lines);
        Assert.Contains("Required.", lines);
        Assert.Contains("Deprecated.", lines);
        Assert.Contains(lines, line => line.StartsWith("Schema:", StringComparison.Ordinal));
        Assert.All(lines, line => Assert.True(TextWidth.Columns(line) <= 32, line));
    }

    [Fact]
    public void An_unrestricted_type_reads_any_and_a_deprecation_message_is_shown()
    {
        IReadOnlyList<string> any = HelpContent.Lines(new SchemaHelp { Title = "Thing" }, 80);
        IReadOnlyList<string> message = HelpContent.Lines(new SchemaHelp { Title = "Thing", Deprecated = "use b" }, 80);

        Assert.Contains("Type: any", any);
        Assert.Contains("Deprecated: use b.", message);
    }

    [Fact]
    public void A_pattern_with_escapes_left_gets_a_group_after_the_constraints_naming_them_in_one_column()
    {
        var help = new SchemaHelp
        {
            Constraints = ["pattern [^\\t\\n\\v\\f\\r\\u0085\\u00a0]"],
            PatternEscapes = [(@"\v", "vertical tab"), ("\\u0085", "next line (NEL)"), ("\\u00a0", "no-break space")],
        };

        List<string> lines = HelpContent.Lines(help, 80).ToList();

        int heading = lines.IndexOf("In the pattern:");
        Assert.True(heading > 0);
        Assert.Equal(string.Empty, lines[heading - 1]);
        Assert.Equal("Constraints: pattern [^\\t\\n\\v\\f\\r\\u0085\\u00a0]", lines[heading - 2]);
        Assert.Equal(@"  \v      vertical tab", lines[heading + 1]);
        Assert.Equal("  \\u0085  next line (NEL)", lines[heading + 2]);
        Assert.Equal("  \\u00a0  no-break space", lines[heading + 3]);
    }

    [Fact]
    public void The_value_help_is_the_value_then_a_blank_line_then_its_description_wrapped()
    {
        Assert.Equal(["x", string.Empty, "one two", "three", "four"], HelpContent.ValueLines("x", "one two three four", 9));
    }

    [Fact]
    public void The_value_help_collapses_the_white_space_of_the_description_and_wraps_a_long_value_too()
    {
        Assert.Equal(["v", string.Empty, "A b c"], HelpContent.ValueLines("v", "A\n  b   c", 40));
        Assert.Equal(["alpha", "beta", string.Empty, "d"], HelpContent.ValueLines("alpha beta", "d", 5));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  \n ")]
    public void A_value_with_no_description_is_its_value_alone(string? description)
    {
        Assert.Equal(["8080"], HelpContent.ValueLines("8080", description, 40));
    }

    [Fact]
    public void A_value_description_is_the_one_of_the_allowed_value_the_current_value_is()
    {
        var choices = new List<ValueChoice>
        {
            new(JsonValueKind.String, "\"fast\"", "fast", "fast", "Quick.", IsDefault: false),
            new(JsonValueKind.String, "\"slow\"", "slow", "slow", null, IsDefault: false),
            new(JsonValueKind.Number, "1", "1", "1", "One.", IsDefault: false),
        };

        Assert.Equal("Quick.", ValueRows.Described(choices, JsonValueKind.String, "fast")?.Description);
        Assert.Null(ValueRows.Described(choices, JsonValueKind.String, "slow"));
        Assert.Null(ValueRows.Described(choices, JsonValueKind.String, "auto"));
        Assert.Null(ValueRows.Described(choices, JsonValueKind.Number, "fast"));
        Assert.Equal("One.", ValueRows.Described(choices, JsonValueKind.Number, "1")?.Description);
    }

    [Fact]
    public void The_detail_line_is_the_path_the_kind_and_the_description_with_no_value()
    {
        Assert.Equal("$.port  number — The port.", DetailLine.Line("$.port", "number", "The port.", 80));
        Assert.Equal("$.port  number", DetailLine.Line("$.port", "number", null, 80));
        Assert.Equal("$.port  number", DetailLine.Line("$.port", "number", "  \n ", 80));
    }

    [Fact]
    public void The_detail_line_collapses_the_white_space_of_the_description_onto_one_line()
    {
        Assert.Equal("$.a  string — A b c", DetailLine.Line("$.a", "string", "A\n  b   c", 80));
    }

    [Fact]
    public void The_detail_line_is_cut_with_an_ellipsis_at_the_width_so_the_description_is_cut_first()
    {
        // "$.port  number — " is 17 columns; the 19 columns kept are the path, the kind and "Th", and the last column is the ellipsis.
        Assert.Equal("$.port  number — Th…", DetailLine.Line("$.port", "number", "The port and more text here", 20));
    }

    [Fact]
    public void The_detail_line_cuts_by_display_columns_so_a_wide_character_is_never_split()
    {
        // The three wide characters of the path are two columns each. The kept text is 11 columns (the path, two spaces, x and the dash, where
        // the next space would make 12); the twelfth column is the ellipsis.
        string line = DetailLine.Line("日本語", "x", "説明です", 12);

        Assert.Equal("日本語  x —…", line);
        Assert.Equal(12, TextWidth.Columns(line));
    }

    [Fact]
    public void A_wide_path_cut_at_a_width_keeps_whole_characters_only()
    {
        string line = DetailLine.Line("名前", "string", "x", 9);

        Assert.Equal("名前  st…", line);
        Assert.Equal(9, TextWidth.Columns(line));
    }

    [Fact]
    public void The_pane_is_the_description_wrapped_then_a_blank_line_then_the_type_the_default_required_and_the_deprecation()
    {
        var help = new SchemaHelp
        {
            Description = "The port the server listens on, for every client that connects to it.",
            Types = ["integer"],
            Default = "8080",
            Required = true,
            Deprecated = "deprecated",
        };

        IReadOnlyList<string> lines = HelpContent.Pane(help, 32);

        Assert.Equal(
            new[] { "The port the server listens on,", "for every client that connects", "to it.", string.Empty, "Type: integer", "Default: 8080", "Required.", "Deprecated." },
            lines);
    }

    [Fact]
    public void The_pane_collapses_the_white_space_of_the_description_and_has_no_blank_line_without_one()
    {
        Assert.Equal(new[] { "First line", string.Empty, "Type: any" }, HelpContent.Pane(new SchemaHelp { Description = "First\n   line" }, 80));
        Assert.Equal(new[] { "Type: any" }, HelpContent.Pane(new SchemaHelp(), 80));
    }

    [Fact]
    public void The_pane_shows_a_deprecation_message_and_an_empty_string_default_as_two_quotes_and_wraps_every_line_to_the_width()
    {
        var help = new SchemaHelp { Types = ["string"], Default = "\"\"", Deprecated = "use b" };

        IReadOnlyList<string> lines = HelpContent.Pane(help, 12);

        Assert.Equal(new[] { "Type: string", "Default: \"\"", "Deprecated:", "use b." }, lines);
        Assert.All(lines, line => Assert.True(TextWidth.Columns(line) <= 12, line));
    }

    [Fact]
    public void The_detail_of_a_row_is_its_help_first_then_its_description_and_a_row_with_neither_has_none()
    {
        var both = new ListRow("x", Dim: false, Help: new SchemaHelp { Description = "Help text." }, Description: "Other text.");

        Assert.Equal("Help text.", ListRowsLayout.DetailLines(both, 40, 5)[0]);
        Assert.Equal(["Other text."], ListRowsLayout.DetailLines(new ListRow("x", Dim: false, Description: "Other text."), 40, 5));
        Assert.Empty(ListRowsLayout.DetailLines(new ListRow("x", Dim: false), 40, 5));
        Assert.Empty(ListRowsLayout.DetailLines(null, 40, 5));

        // An extra row, such as Other key…, has no detail even when it has help.
        Assert.Empty(ListRowsLayout.DetailLines(new ListRow("Other key…", Dim: false, Help: new SchemaHelp { Description = "x." }, Extra: true), 40, 5));
    }

    [Fact]
    public void A_detail_that_does_not_fit_is_cut_and_its_last_line_ends_with_an_ellipsis()
    {
        var row = new ListRow("x", Dim: false, Description: "one two three four five six seven");

        Assert.Equal(new[] { "one two", "three four…" }, ListRowsLayout.DetailLines(row, 12, 2));
        // The last line fills its width exactly: it is still cut so that the ellipsis shows.
        Assert.Equal(new[] { "one tw…" }, ListRowsLayout.DetailLines(row, 7, 1));
    }

    [Fact]
    public void A_detail_that_fits_is_shown_whole_without_an_ellipsis()
    {
        var row = new ListRow("x", Dim: false, Description: "one two");

        Assert.Equal(new[] { "one two" }, ListRowsLayout.DetailLines(row, 12, 2));
    }

    [Fact]
    public void At_80_by_24_a_list_of_six_is_side_by_side_with_a_rule_and_a_pane_of_the_rest()
    {
        IReadOnlyList<ListRow> rows = Named(6);

        ListRowsLayout layout = ListRowsLayout.Compute(80, 24, rows, hasPane: true, "$");

        Assert.True(layout.HasPane);
        Assert.True(layout.SideBySide);
        Assert.Equal(80, layout.DialogWidth);
        Assert.Equal(12, layout.DialogHeight);
        Assert.Equal(new LayoutRegion(0, 1, 12, 8), layout.List);
        Assert.Equal(new LayoutRegion(12, 1, 1, 8), layout.Separator);
        // The frame is 80 wide: 77 columns of content (the borders and the shadow column take three), the list 12, the rule 1, the pane 64.
        Assert.Equal(new LayoutRegion(13, 1, 64, 8), layout.Pane);
    }

    [Fact]
    public void At_50_by_20_the_pane_is_stacked_under_the_list_after_a_rule_and_is_four_rows()
    {
        ListRowsLayout layout = ListRowsLayout.Compute(50, 20, Named(6), hasPane: true, "$");

        Assert.True(layout.HasPane);
        Assert.False(layout.SideBySide);
        Assert.Equal(new LayoutRegion(0, 1, 47, 3), layout.List);
        Assert.Equal(new LayoutRegion(0, 4, 47, 1), layout.Separator);
        Assert.Equal(new LayoutRegion(0, 5, 47, 4), layout.Pane);
    }

    [Fact]
    public void A_stacked_pane_is_dropped_when_fewer_than_three_list_rows_would_remain()
    {
        // Ten rows tall: the body is six rows, a pane of four and a rule would leave one list row.
        ListRowsLayout layout = ListRowsLayout.Compute(40, 10, Named(6), hasPane: true, "");

        Assert.False(layout.HasPane);
        Assert.Equal(10, layout.DialogHeight);
        Assert.Equal(new LayoutRegion(0, 1, 6, 6), layout.List);
    }

    [Fact]
    public void A_plain_list_is_as_wide_as_its_widest_row_and_the_scroll_bar_and_at_least_the_title()
    {
        IReadOnlyList<ListRow> rows = [new ListRow("alpha", Dim: false), new ListRow("be", Dim: false)];

        ListRowsLayout layout = ListRowsLayout.Compute(80, 24, rows, hasPane: false, "Props");

        // Five columns of row, three of border and shadow and one of scroll bar: nine. The title "Props" needs eleven with its brackets.
        Assert.False(layout.HasPane);
        Assert.Equal(11, layout.DialogWidth);
        Assert.Equal(6, layout.DialogHeight);
        Assert.Equal(new LayoutRegion(0, 1, 8, 2), layout.List);
    }

    [Fact]
    public void Sixty_rows_at_80_by_24_are_capped_to_the_screen_and_the_list_scrolls_within_it()
    {
        ListRowsLayout withPane = ListRowsLayout.Compute(80, 24, Named(60), hasPane: true, "$");
        ListRowsLayout plain = ListRowsLayout.Compute(80, 24, Named(60), hasPane: false, "$");

        Assert.Equal(24, withPane.DialogHeight);
        Assert.Equal(20, withPane.List.Height);
        Assert.Equal(24, plain.DialogHeight);
        Assert.Equal(20, plain.List.Height);
    }

    [Fact]
    public void Widths_are_display_columns_so_twenty_wide_characters_make_a_wide_list_column()
    {
        // Twenty characters of two columns each: forty columns, so the side list is at its widest of 32 (21 would be the count of characters).
        var rows = new List<ListRow> { new(new string('名', 20), Dim: false, Help: new SchemaHelp()) };

        ListRowsLayout layout = ListRowsLayout.Compute(80, 24, rows, hasPane: true, "$");

        Assert.Equal(32, layout.List.Width);
        Assert.Equal(32, layout.Separator.X);
    }

    // Rows named name0, name1, ... that have help, so that they have a pane.
    private static IReadOnlyList<ListRow> Named(int count) =>
        Enumerable.Range(0, count).Select(index => new ListRow("name" + index, Dim: false, Help: new SchemaHelp())).ToList();
}
