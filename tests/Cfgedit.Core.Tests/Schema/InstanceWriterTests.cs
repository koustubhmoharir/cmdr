using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>The compact JSON writer: escapes, numbers in their source form and in the JSON5 forms, duplicates, and the refusal of non-finite numbers.</summary>
public sealed class InstanceWriterTests
{
    private static readonly IConfigFormat StrictJson = Formats.FromName("json")!;
    private static readonly IConfigFormat Json5 = Formats.FromName("json5")!;

    private static Instance Parse(string text, IConfigFormat format) =>
        InstanceView.FromDocument(ModelTestSupport.Parse(text, format))!;

    [Fact]
    public void Strings_escape_quotes_backslashes_and_control_characters_and_nothing_else()
    {
        Instance value = Parse("{\"s\":\"a\\\"b\\\\c\\n\\u0001\\u001f\\b\\f\\r\\t\\u2028\\u00e9\\ud83d\\ude00\"}", StrictJson);

        string json = InstanceWriter.ToJson(value);

        // The control characters are \b \f \n \r \t and \u00XX (uppercase hex). U+2028, é and the surrogate pair are written as they are.
        // (char)0x2028 is written as a char, not an escape: the C# lexer reads U+2028 as a line break.
        string expected = "{\"s\":\"a\\\"b\\\\c\\n\\u0001\\u001F\\b\\f\\r\\t" + (char)0x2028 + "é😀\"}";
        Assert.Equal(expected, json);
    }

    [Fact]
    public void A_lone_slash_is_not_escaped()
    {
        Assert.Equal("[\"a/b\"]", InstanceWriter.ToJson(Parse("[\"a\\/b\"]", StrictJson)));
    }

    [Fact]
    public void Strict_numbers_are_written_as_their_source_text()
    {
        Instance value = Parse("[1.0,1e2,-0,0.5E-3,12345678901234567890123]", StrictJson);

        Assert.Equal("[1.0,1e2,-0,0.5E-3,12345678901234567890123]", InstanceWriter.ToJson(value));
    }

    [Fact]
    public void Json5_forms_are_written_in_strict_json()
    {
        // +1 has a leading plus, .5 and -.5 have no leading digit, 0x10 is hex, and 2. has no digit after its point.
        Instance value = Parse("[+1,.5,-.5,0x10,2.,1.0]", Json5);

        Assert.Equal("[1,0.5,-0.5,16,2,1.0]", InstanceWriter.ToJson(value));
    }

    [Theory]
    [InlineData("[Infinity]")]
    [InlineData("[-Infinity]")]
    [InlineData("[NaN]")]
    public void Non_finite_numbers_are_refused(string text)
    {
        // JSON has no form for Infinity or NaN, so writing one is an error rather than an invented value.
        Assert.Throws<InvalidOperationException>(() => InstanceWriter.ToJson(Parse(text, Json5)));
    }

    [Fact]
    public void Objects_keep_every_member_including_duplicates_in_document_order()
    {
        Instance value = Parse("{\"a\":1,\"b\":{\"x\":true},\"a\":null}", StrictJson);

        Assert.Equal("{\"a\":1,\"b\":{\"x\":true},\"a\":null}", InstanceWriter.ToJson(value));
    }

    [Fact]
    public void Booleans_null_and_empty_containers_are_written_plainly()
    {
        Assert.Equal("[true,false,null,{},[]]", InstanceWriter.ToJson(Parse("[true,false,null,{},[]]", StrictJson)));
    }

    [Fact]
    public void The_output_parses_back_to_an_equal_instance()
    {
        const string text = "{\"n\":[1.0,\"\\u0000\\t\\\"\",{\"k\":false}],\"n\":2}";
        Instance original = Parse(text, StrictJson);

        Instance again = Parse(InstanceWriter.ToJson(original), StrictJson);

        Assert.True(Instance.JsonEquals(original, again));
    }
}
