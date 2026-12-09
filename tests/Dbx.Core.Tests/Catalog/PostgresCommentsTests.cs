using Dbx.Core.Catalog;

namespace Dbx.Core.Tests.Catalog;

/// <summary>
/// The metadata of a PostgreSQL comment. Each expected value is written out by hand from the rule (one JSON object gives its members,
/// anything else is one <c>comment</c> entry), not computed by the code under test.
/// </summary>
public sealed class PostgresCommentsTests
{
    [Fact]
    public void A_null_or_empty_comment_has_no_entries()
    {
        Expect(null);
        Expect(string.Empty);
    }

    [Fact]
    public void An_empty_JSON_object_has_no_entries()
    {
        Expect("{}");
        Expect(" { } \n");
    }

    [Fact]
    public void A_JSON_object_gives_one_entry_per_member_in_document_order()
    {
        Expect(
            "{\"owner\":\"billing\",\"rank\":2,\"a\":\"first\"}",
            ("owner", "billing"),
            ("rank", "2"),
            ("a", "first"));
    }

    [Fact]
    public void Duplicate_members_are_all_kept_in_order()
    {
        Expect(
            "{\"a\":\"1\",\"b\":\"x\",\"a\":\"2\"}",
            ("a", "1"),
            ("b", "x"),
            ("a", "2"));
    }

    [Fact]
    public void Numbers_are_kept_as_written()
    {
        Expect(
            "{\"weight\":1.50,\"big\":12345678901234567890,\"neg\":-0.0,\"exp\":1e3}",
            ("weight", "1.50"),
            ("big", "12345678901234567890"),
            ("neg", "-0.0"),
            ("exp", "1e3"));
    }

    [Fact]
    public void Booleans_and_null_are_compact_JSON_text()
    {
        Expect(
            "{\"t\":true,\"f\":false,\"n\":null}",
            ("t", "true"),
            ("f", "false"),
            ("n", "null"));
    }

    [Fact]
    public void Nested_objects_and_arrays_are_compact_JSON_text_whatever_the_spacing_of_the_comment()
    {
        Expect(
            "{\"opts\": { \"a\" : [1, 2,  {\"b\":null}] }, \"t\": true}",
            ("opts", "{\"a\":[1,2,{\"b\":null}]}"),
            ("t", "true"));
    }

    [Fact]
    public void A_string_value_is_its_unescaped_text()
    {
        Expect(
            "{\"label\":\"Note \\\"quoted\\\" \\u00e9 é\"}",
            ("label", "Note \"quoted\" é é"));
    }

    [Fact]
    public void Non_ASCII_text_inside_a_nested_value_is_not_escaped()
    {
        Expect(
            "{\"o\":{\"s\":\"é<>&\"}}",
            ("o", "{\"s\":\"é<>&\"}"));
    }

    [Fact]
    public void Keys_are_unescaped_and_may_be_non_ASCII()
    {
        Expect(
            "{\"a\\\"b\":\"c\",\"ключ\":\"значение\"}",
            ("a\"b", "c"),
            ("ключ", "значение"));
    }

    [Fact]
    public void Surrounding_white_space_is_allowed_around_one_JSON_object()
    {
        Expect(" \n\t{\"a\":\"x\"}  \r\n", ("a", "x"));
    }

    [Fact]
    public void A_plain_comment_is_one_comment_entry_as_written()
    {
        Expect("Parent table", ("comment", "Parent table"));
    }

    [Fact]
    public void A_plain_comment_keeps_its_white_space()
    {
        Expect("  note  ", ("comment", "  note  "));
        Expect("   ", ("comment", "   "));
    }

    [Fact]
    public void A_JSON_array_is_one_comment_entry_as_written()
    {
        Expect("[1,2]", ("comment", "[1,2]"));
    }

    [Fact]
    public void A_JSON_string_is_one_comment_entry_with_its_quotes()
    {
        Expect("\"hello\"", ("comment", "\"hello\""));
    }

    [Fact]
    public void A_JSON_scalar_is_one_comment_entry_as_written()
    {
        Expect("42", ("comment", "42"));
        Expect("null", ("comment", "null"));
    }

    [Fact]
    public void Two_JSON_objects_are_not_one_object_and_are_one_comment_entry()
    {
        Expect("{\"a\":\"1\"} {\"b\":\"2\"}", ("comment", "{\"a\":\"1\"} {\"b\":\"2\"}"));
    }

    [Fact]
    public void An_object_followed_by_text_is_one_comment_entry()
    {
        Expect("{\"a\":\"1\"} trailing", ("comment", "{\"a\":\"1\"} trailing"));
    }

    [Theory]
    [InlineData("{\"a\":1,}")]
    [InlineData("{a:1}")]
    [InlineData("{\"a\":1")]
    [InlineData("/* note */ {\"a\":\"1\"}")]
    [InlineData("{\"a\":1} // note")]
    [InlineData("{'a':'1'}")]
    public void Text_that_is_not_strict_JSON_is_one_comment_entry_as_written(string comment)
    {
        Expect(comment, ("comment", comment));
    }

    [Fact]
    public void An_object_nested_too_deeply_for_the_parser_is_one_comment_entry_as_written()
    {
        string comment = "{\"deep\":" + new string('[', 70) + new string(']', 70) + "}";

        Expect(comment, ("comment", comment));
    }

    [Fact]
    public void A_very_long_value_is_kept_whole()
    {
        string value = new('x', 200_000);

        Expect("{\"big\":\"" + value + "\"}", ("big", value));
    }

    [Fact]
    public void A_very_long_plain_comment_is_one_comment_entry_whole()
    {
        string value = new('y', 200_000);

        Expect(value, ("comment", value));
    }

    // The entries of a comment, as key and value pairs, against the expected pairs in order.
    private static void Expect(string? comment, params (string Key, string Value)[] expected)
    {
        IReadOnlyList<MetadataEntry> entries = PostgresComments.Parse(comment);
        Assert.Equal(expected, entries.Select(entry => (entry.Key, entry.Value)).ToArray());
    }
}
