using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Tui;
using Shared.Tui;

namespace Cfgedit.Tests;

/// <summary>
/// The pure parts of the value helps: the rows of the value choice list and of the Ctrl+Space suggestions (their values, descriptions, the default
/// marker, deduplication by JSON text), the index of the current value, the F1 text (its groups, wrapping and the empty test), and the first
/// sentence of a description for the detail line. No terminal.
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
    public void A_row_shows_the_default_marker_then_the_description_cut_to_the_width()
    {
        var choice = new ValueChoice(JsonValueKind.Number, "8080", "8080", "8080", "The port number.", IsDefault: true);

        Assert.Equal("8080 (default)  The port number.", ValueRows.Row(choice, 80).Text);
        // Eight columns: seven characters and the ellipsis.
        Assert.Equal("8080 (d…", ValueRows.Row(choice, 8).Text);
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

    [Theory]
    [InlineData("The port. It is listed.", "The port.")]
    [InlineData("Only one sentence", "Only one sentence")]
    [InlineData("Ends with a period.", "Ends with a period.")]
    [InlineData("First line\nsecond. Third", "First line second.")]
    [InlineData("No space.after", "No space.after")]
    public void The_first_sentence_ends_at_the_first_period_and_space(string description, string expected)
    {
        Assert.Equal(expected, HelpContent.FirstSentence(description));
    }

    [Fact]
    public void A_description_with_no_text_has_no_first_sentence()
    {
        Assert.Null(HelpContent.FirstSentence(null));
        Assert.Null(HelpContent.FirstSentence("  \n "));
    }
}
