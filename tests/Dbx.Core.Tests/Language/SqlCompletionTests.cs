using Dbx.Core.Language;

namespace Dbx.Core.Tests.Language;

/// <summary>
/// The completion at a caret: the placeholder contexts for each sigil, where placeholders are not (escaped, closed, nested in a
/// line), the code context (words, case, the automatic opening, the lexical states where nothing is offered), and the null cases.
/// The caret is the <c>|</c> in the test text.
/// </summary>
public sealed class SqlCompletionTests
{
    /// <summary>The connection variables that most tests use.</summary>
    private static readonly string[] Variables = ["schema", "Owner", "alpha"];

    /// <summary>Runs the completion with the caret marked by <c>|</c> in <paramref name="marked"/>.</summary>
    /// <param name="vocabulary">The vocabulary.</param>
    /// <param name="marked">The text with the caret marker.</param>
    /// <param name="variables">The connection variables.</param>
    /// <returns>The completion, or null.</returns>
    private static CompletionResult? Run(SqlVocabulary vocabulary, string marked, string[] variables)
    {
        int caret = marked.IndexOf('|', StringComparison.Ordinal);
        Assert.True(caret >= 0 && marked.IndexOf('|', caret + 1) < 0, "The test text needs exactly one caret marker.");
        return SqlCompletion.Complete(marked.Remove(caret, 1), caret, vocabulary, variables);
    }

    /// <summary>Runs the completion with the SQL Server vocabulary.</summary>
    /// <param name="marked">The text with the caret marker.</param>
    /// <param name="variables">The connection variables.</param>
    /// <returns>The completion, or null.</returns>
    private static CompletionResult? Sql(string marked, params string[] variables) => Run(SqlVocabulary.SqlServer, marked, variables);

    /// <summary>Runs the completion with the PostgreSQL vocabulary.</summary>
    /// <param name="marked">The text with the caret marker.</param>
    /// <param name="variables">The connection variables.</param>
    /// <returns>The completion, or null.</returns>
    private static CompletionResult? Pg(string marked, params string[] variables) => Run(SqlVocabulary.PostgreSql, marked, variables);

    /// <summary>Asserts a result's range, flags and items exactly.</summary>
    /// <param name="result">The result.</param>
    /// <param name="start">The expected start.</param>
    /// <param name="length">The expected length.</param>
    /// <param name="opensAutomatically">The expected automatic opening.</param>
    /// <param name="items">The expected items, in order.</param>
    private static void AssertOffer(CompletionResult? result, int start, int length, bool opensAutomatically, params string[] items)
    {
        Assert.NotNull(result);
        Assert.Equal(start, result.Start);
        Assert.Equal(length, result.Length);
        Assert.Equal(opensAutomatically, result.OpensAutomatically);
        Assert.Equal(items, Texts(result));
    }

    /// <summary>The texts of a result's items, in order.</summary>
    /// <param name="result">The result.</param>
    /// <returns>The texts.</returns>
    private static IReadOnlyList<string> Texts(CompletionResult result) => result.Items.Select(item => item.Text).ToList();

    /// <summary>The offset just after the last occurrence of a marker in a text (the one at the caret, in these tests).</summary>
    /// <param name="text">The text, with the caret marker.</param>
    /// <param name="marker">The marker.</param>
    /// <returns>The offset after the marker.</returns>
    private static int AfterMarker(string text, string marker) => text.LastIndexOf(marker, StringComparison.Ordinal) + marker.Length;

    [Fact]
    public void A_bare_sigil_offers_every_variable_sorted_ignoring_case()
    {
        // "select {{." : the placeholder's "{{" is at 7, so the name starts after the dot at 9, at 10.
        AssertOffer(Sql("select {{.|", Variables), 10, 0, true, "alpha", "Owner", "schema");
    }

    [Fact]
    public void A_dot_with_a_name_filters_the_variables_by_prefix()
    {
        AssertOffer(Sql("{{.a|", Variables), 3, 1, true, "alpha");
    }

    [Fact]
    public void The_dot_hash_and_dot_caret_sigils_offer_the_variables()
    {
        AssertOffer(Sql("{{.#s|", Variables), 4, 1, true, "schema");
        AssertOffer(Sql("{{.^|", Variables), 4, 0, true, "alpha", "Owner", "schema");
    }

    [Fact]
    public void A_variable_name_is_matched_ignoring_case_and_the_items_are_as_declared()
    {
        AssertOffer(Sql("{{.SCH|", Variables), 3, 3, true, "schema");
    }

    [Fact]
    public void A_placeholder_that_is_exactly_one_variable_offers_nothing()
    {
        Assert.Null(Sql("{{.schema|", Variables));
    }

    [Fact]
    public void Variables_are_distinct_and_sorted_ordinal_ignoring_case_with_ordinal_ties()
    {
        AssertOffer(Sql("{{.|", ["b", "a", "B", "a"]), 3, 0, true, "a", "B", "b");
    }

    [Fact]
    public void Parameter_names_are_offered_from_the_other_placeholders_of_the_text()
    {
        const string text = "select {{@q}} and {{@rowType}} and {{@q}} {{@|";
        AssertOffer(Sql(text), AfterMarker(text, "{{@"), 0, true, "q", "rowType");
    }

    [Fact]
    public void The_parameter_at_the_caret_is_not_counted_but_other_uses_of_its_name_are()
    {
        // "{{@x}} {{@xy}} {{@x": the caret's name starts at 18.
        AssertOffer(Sql("{{@x}} {{@xy}} {{@x|"), 18, 1, true, "x", "xy");
    }

    [Fact]
    public void A_parameter_used_only_at_the_caret_offers_nothing()
    {
        Assert.Null(Sql("{{@x}} {{@x|"));
    }

    [Fact]
    public void A_parameter_name_is_collected_only_from_unescaped_placeholders()
    {
        Assert.Null(Sql("\\{{@zz}} {{@|"));
    }

    [Fact]
    public void Parameter_names_are_distinct_and_sorted_ignoring_case()
    {
        AssertOffer(Sql("{{@b}}{{@A}}{{@|"), 15, 0, true, "A", "b");
    }

    [Fact]
    public void The_caret_sigil_offers_now_true_and_false()
    {
        AssertOffer(Sql("{{^|"), 3, 0, true, "now", "true", "false");
    }

    [Fact]
    public void The_caret_sigil_with_a_name_filters_its_keywords()
    {
        AssertOffer(Sql("{{^t|"), 3, 1, true, "true");
    }

    [Fact]
    public void A_placeholder_context_inside_a_string_is_offered()
    {
        AssertOffer(Pg("select '{{.|", ["schema"]), 11, 0, true, "schema");
    }

    [Fact]
    public void A_placeholder_context_inside_a_comment_offers_the_parameters()
    {
        const string text = "{{@p}}\n-- {{@|";
        AssertOffer(Sql(text), AfterMarker(text, "{{@"), 0, true, "p");
    }

    [Fact]
    public void A_placeholder_inside_a_quoted_name_is_offered()
    {
        AssertOffer(Sql("select [{{.|", ["schema"]), 11, 0, true, "schema");
    }

    [Theory]
    [InlineData("{{#|")]
    [InlineData("{{|")]
    [InlineData("{{.a b|")]
    [InlineData("{{.a-|")]
    public void A_bare_brace_a_hash_sigil_and_a_bad_name_offer_nothing(string marked)
    {
        Assert.Null(Sql(marked, "schema"));
    }

    [Fact]
    public void An_escaped_brace_is_not_a_placeholder()
    {
        Assert.Null(Sql("\\{{.|", "schema"));
    }

    [Fact]
    public void A_closed_placeholder_is_not_a_placeholder_context()
    {
        // The variables are not offered: the word "x" is completed as code, from its own start at 7.
        var result = Sql("{{.a}} x|", "schema");
        Assert.NotNull(result);
        Assert.Equal(7, result.Start);
        Assert.Equal(1, result.Length);
        Assert.All(result.Items, item => Assert.StartsWith("x", item.Text, StringComparison.Ordinal));
    }

    [Fact]
    public void A_placeholder_closed_before_the_caret_on_its_line_is_not_a_context()
    {
        AssertOffer(Sql("{{.a}} sel|", "schema"), 7, 3, true, "select");
    }

    [Fact]
    public void A_placeholder_on_the_previous_line_does_not_reach_the_caret()
    {
        Assert.Null(Sql("{{.a\n|", "schema"));
        AssertOffer(Sql("{{.a\nsel|", "schema"), 5, 3, true, "select");
    }

    [Fact]
    public void Code_with_the_word_sel_offers_select_in_lower_case()
    {
        AssertOffer(Sql("sel|"), 0, 3, true, "select");
    }

    [Fact]
    public void An_upper_case_word_inserts_upper_case()
    {
        AssertOffer(Sql("SEL|"), 0, 3, true, "SELECT");
    }

    [Fact]
    public void A_mixed_case_word_inserts_lower_case()
    {
        AssertOffer(Sql("Sel|"), 0, 3, true, "select");
    }

    [Fact]
    public void A_single_letter_does_not_open_the_popup_by_itself()
    {
        var result = Sql("s|");
        Assert.NotNull(result);
        Assert.Equal(0, result.Start);
        Assert.Equal(1, result.Length);
        Assert.False(result.OpensAutomatically);
        Assert.Contains("select", Texts(result));
        Assert.All(result.Items, item => Assert.Equal(item.Text.ToLowerInvariant(), item.Text));
        Assert.Equal(Texts(result).OrderBy(item => item, StringComparer.Ordinal), Texts(result));
    }

    [Fact]
    public void The_items_are_the_dialect_words_and_no_others()
    {
        var result = Pg("tsqu|");
        AssertOffer(result, 0, 4, true, "tsquery");
    }

    [Fact]
    public void A_word_that_is_the_only_item_equal_to_it_offers_nothing()
    {
        Assert.Null(Pg("tsquery|"));
        Assert.Null(Pg("TSQUERY|"));
    }

    [Fact]
    public void A_word_after_leading_whitespace_is_the_word_before_the_caret()
    {
        AssertOffer(Sql("  sel|"), 2, 3, true, "select");
    }

    [Theory]
    [InlineData("select 'sel|'")]
    [InlineData("-- sel|")]
    [InlineData("/* sel|")]
    [InlineData("select [sel|]")]
    [InlineData("select 'a''sel|'")]
    public void Nothing_is_offered_in_a_string_comment_or_quoted_name(string marked)
    {
        Assert.Null(Sql(marked));
    }

    [Fact]
    public void Nothing_is_offered_in_a_double_quoted_name_on_PostgreSql_or_a_dollar_body()
    {
        Assert.Null(Pg("select \"sel|\""));
        Assert.Null(Pg("select $fn$ sel|"));
    }

    [Fact]
    public void Nothing_is_offered_when_the_word_continues_after_the_caret()
    {
        Assert.Null(Sql("sel|ect"));
        Assert.Null(Sql("select|x"));
    }

    [Theory]
    [InlineData("1a|")]
    [InlineData("select 1a|")]
    [InlineData("select |")]
    [InlineData("select [sel]|")]
    public void Nothing_is_offered_for_a_word_starting_with_a_digit_an_empty_word_or_after_a_closing_bracket(string marked)
    {
        Assert.Null(Sql(marked));
    }

    [Theory]
    [InlineData("select @sel|")]
    [InlineData("select @@ro|")]
    [InlineData("select * from #ta|")]
    [InlineData("select * from ##ta|")]
    [InlineData("select t.sel|")]
    [InlineData("select * from dbo.ta|")]
    public void Nothing_is_offered_for_a_variable_a_temporary_table_or_a_member(string marked)
    {
        Assert.Null(Sql(marked));
    }

    [Fact]
    public void Nothing_is_offered_after_a_PostgreSQL_dollar()
    {
        Assert.Null(Pg("select $se|"));
    }

    [Fact]
    public void A_word_after_a_cast_offers_the_types()
    {
        Assert.Contains("int", Texts(Pg("select x::in|")!));
    }

    [Fact]
    public void Nothing_is_offered_after_a_closing_placeholder_at_the_end_of_a_word()
    {
        Assert.Null(Sql("{{.a}}|"));
    }

    [Fact]
    public void A_text_before_a_caret_inside_a_word_gives_the_range_up_to_the_caret()
    {
        AssertOffer(Sql("select sel|"), 7, 3, true, "select");
    }

    [Fact]
    public void A_caret_in_a_line_comment_on_the_next_line_is_code()
    {
        AssertOffer(Sql("-- x\nsel|"), 5, 3, true, "select");
    }

    [Fact]
    public void A_caret_out_of_range_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SqlCompletion.Complete("abc", 4, SqlVocabulary.SqlServer, []));
    }
}
