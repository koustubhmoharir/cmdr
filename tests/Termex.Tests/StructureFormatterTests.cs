using System.Text;
using Termex;

namespace Termex.Tests;

/// <summary>The indentation of JSON and XML: what changes, what stays, the offsets of both texts, cut texts and the refusals.</summary>
public sealed class StructureFormatterTests
{
    // An Office-like part on one line: a declaration, preserved and mixed content, references and attributes that hold '>'.
    private const string Office =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n"
        + "<w:document xmlns:w=\"urn:w\"><w:body><w:p w:id=\"a>b\"><w:r><w:t xml:space=\"preserve\"> two  spaces </w:t></w:r></w:p>"
        + "<w:p>mixed <b>bold</b> text</w:p><w:empty> </w:empty><w:sectPr/></w:body></w:document>";

    private const string Json =
        "{\"a\":\"q\\\"\\u00e9 {[,:\",\"big\":123456789012345678901234567890.5e+10,\"l\":[1,true,null,{},[]],/* c */\"s\":'x',unquoted:w,}";

    // The kinds are passed as objects, since a public method cannot take an internal type.
    public static TheoryData<object, string> Samples => new()
    {
        { StructureKind.Json, Json },
        { StructureKind.Json, "// head\r\n[\r\n  1, // one\r\n  /* two */\r\n  2 /* after */, 3\r\n]\r\n" },
        { StructureKind.Json, "{\"a\":1}\n{\"b\":[2]}\n\"c\" 4\n" },
        { StructureKind.Json, "[1 // c\n,2 // d\n]" },
        { StructureKind.Json, "{ /* nothing */ }" },
        { StructureKind.Json, "[/*a*/ 1, {\"b\": /*c*/ 2}]" },
        { StructureKind.Json, "{\"a\": /*x*/\n1}" },
        { StructureKind.Json, "\"a\\\nb\"" },
        { StructureKind.Json, "" },
        { StructureKind.Json, "[\"multi\",\n /* a\n b */ 1]" },
        { StructureKind.Xml, Office },
        { StructureKind.Xml, "<!DOCTYPE r [ <!ELEMENT r (a)> <!-- ] > --> <!ENTITY e \">\"> ]><!--top--><r><?pi x?><a\n  k='1'\n  j=\"2\"></a><b><!--c--></b></r>\n" },
        { StructureKind.Xml, "<a><b>&amp;</b><c><![CDATA[<x>]]></c><d xml:space='preserve'>  <e/>  </d></a>" },
        { StructureKind.Xml, "<a>\r\n  <b>\r\n    <c/>\r\n  </b>\r\n</a>\r\n" },
    };

    private static FormatResult Format(string source, StructureKind kind, bool cut = false) => StructureFormatter.Format(source, kind, cut);

    private static string Text(string source, StructureKind kind, bool cut = false)
    {
        FormatResult result = Format(source, kind, cut);
        Assert.Null(result.Error);
        return result.Text!;
    }

    private static string Bare(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    // The runs are equal in both texts, and everything outside them is whitespace in both.
    private static void AssertOnlyWhitespaceChanged(string source, FormatResult result)
    {
        string text = result.Text!;
        int sourceEnd = 0;
        int textEnd = 0;
        foreach (CopiedRun run in result.Map!.Runs)
        {
            Assert.True(string.IsNullOrWhiteSpace(source[sourceEnd..run.Source]), "Dropped characters are whitespace");
            Assert.True(string.IsNullOrWhiteSpace(text[textEnd..run.Formatted]), "Inserted characters are whitespace");
            Assert.Equal(source.Substring(run.Source, run.Length), text.Substring(run.Formatted, run.Length));
            sourceEnd = run.Source + run.Length;
            textEnd = run.Formatted + run.Length;
        }

        Assert.True(string.IsNullOrWhiteSpace(source[sourceEnd..]), "Dropped characters are whitespace");
        Assert.True(string.IsNullOrWhiteSpace(text[textEnd..]), "Inserted characters are whitespace");
    }

    [Theory]
    [InlineData("{\"a\":1,\"b\":[true,{}],\"c\":[]}", "{\n  \"a\": 1,\n  \"b\": [\n    true,\n    {}\n  ],\n  \"c\": []\n}")]
    [InlineData("  [ ]  \n", "[]\n")]
    [InlineData("[1,2,]", "[\n  1,\n  2,\n]")]
    [InlineData("{\"a\":1} {\"a\":2}", "{\n  \"a\": 1\n}\n{\n  \"a\": 2\n}")]
    [InlineData("[1, // one\n2]", "[\n  1, // one\n  2\n]")]
    [InlineData("[\n// own\n1]", "[\n  // own\n  1\n]")]
    [InlineData("{a:'x y',\"b\" : /* c */ 2}", "{\n  a: 'x y',\n  \"b\": /* c */ 2\n}")]
    public void Json_has_a_member_on_each_line(string source, string expected) => Assert.Equal(expected, Text(source, StructureKind.Json));

    [Theory]
    [InlineData("<a><b k=\"1\"/><c></c><d> </d></a>", "<a>\n  <b k=\"1\"/>\n  <c></c>\n  <d> </d>\n</a>")]
    [InlineData("<?xml version=\"1.0\"?><!--c--><a><b><c/></b></a>", "<?xml version=\"1.0\"?>\n<!--c-->\n<a>\n  <b>\n    <c/>\n  </b>\n</a>")]
    [InlineData("<a><p>x <i><u/></i> y</p></a>", "<a>\n  <p>x <i><u/></i> y</p>\n</a>")]
    [InlineData("<a><t> &#32; </t><u><![CDATA[ ]]></u></a>", "<a>\n  <t> &#32; </t>\n  <u><![CDATA[ ]]></u>\n</a>")]
    [InlineData("<a><p xml:space=\"preserve\"><r/> <r/></p></a>", "<a>\n  <p xml:space=\"preserve\"><r/> <r/></p>\n</a>")]
    [InlineData("<a t=\" xml:space='preserve'\"><r/></a>", "<a t=\" xml:space='preserve'\">\n  <r/>\n</a>")]
    [InlineData("<!DOCTYPE a [<!ENTITY x \"]>\">]>\r\n<a\r\n k=\">\"><b/></a >\r\n", "<!DOCTYPE a [<!ENTITY x \"]>\">]>\n<a\r\n k=\">\">\n  <b/>\n</a >\n")]
    public void Xml_has_each_element_on_its_own_line_where_whitespace_cannot_matter(string source, string expected) =>
        Assert.Equal(expected, Text(source, StructureKind.Xml));

    [Fact]
    public void An_office_part_on_one_line_keeps_its_preserved_and_mixed_content()
    {
        string expected = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n"
            + "<w:document xmlns:w=\"urn:w\">\n  <w:body>\n    <w:p w:id=\"a>b\">\n      <w:r>\n"
            + "        <w:t xml:space=\"preserve\"> two  spaces </w:t>\n      </w:r>\n    </w:p>\n"
            + "    <w:p>mixed <b>bold</b> text</w:p>\n    <w:empty> </w:empty>\n    <w:sectPr/>\n  </w:body>\n</w:document>";

        Assert.Equal(expected, Text(Office, StructureKind.Xml));
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Only_whitespace_changes_and_formatting_again_changes_nothing(object format, string source)
    {
        var kind = (StructureKind)format;
        FormatResult result = Format(source, kind);

        Assert.Null(result.Error);
        AssertOnlyWhitespaceChanged(source, result);
        Assert.Equal(result.Text, Text(result.Text!, kind));
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void A_text_cut_at_any_offset_is_formatted_with_every_character_kept(object format, string source)
    {
        var kind = (StructureKind)format;
        for (int length = 0; length <= source.Length; length++)
        {
            string cut = source[..length];
            FormatResult result = Format(cut, kind, cut: true);

            Assert.True(result.Error is null, $"Cut at {length}: {result.Error}");
            Assert.Equal(Bare(cut), Bare(result.Text!));
            AssertOnlyWhitespaceChanged(cut, result);
            Assert.Equal(result.Text, Text(result.Text!, kind, cut: true));
        }
    }

    [Theory]
    [InlineData(StructureKind.Json, "[{\"a\":\"unfin", "[\n  {\n    \"a\": \"unfin")]
    [InlineData(StructureKind.Json, "[1,/* c", "[\n  1, /* c")]
    [InlineData(StructureKind.Xml, "<a><b/><c k=\"", "<a>\n  <b/>\n  <c k=\"")]
    [InlineData(StructureKind.Xml, "<a><b><c/></b><d>te", "<a>\n  <b>\n    <c/>\n  </b>\n  <d>te")]
    [InlineData(StructureKind.Xml, "<a><b/></a", "<a>\n  <b/>\n</a")]
    public void The_start_of_a_longer_text_is_formatted_up_to_where_it_ends(object kind, string source, string expected) =>
        Assert.Equal(expected, Text(source, (StructureKind)kind, cut: true));

    [Theory]
    [InlineData(StructureKind.Json, "{\"a\":1]", "']' does not match '{' (line 1, column 7)")]
    [InlineData(StructureKind.Json, "1\n]", "']' has no '[' (line 2, column 1)")]
    [InlineData(StructureKind.Json, "[\n\"ab\n\"]", "the string is not closed (line 2, column 1)")]
    [InlineData(StructureKind.Json, "[1 /* x", "the comment is not closed (line 1, column 4)")]
    [InlineData(StructureKind.Json, "{\n  [1,", "'[' is not closed (line 2, column 3)")]
    [InlineData(StructureKind.Json, "[,1]", "a ',' is out of place (line 1, column 2)")]
    [InlineData(StructureKind.Json, "[1,,2]", "a ',' is out of place (line 1, column 4)")]
    [InlineData(StructureKind.Json, "1,2", "a ',' is out of place (line 1, column 2)")]
    [InlineData(StructureKind.Json, "[\"a\":1]", "a ':' is out of place (line 1, column 5)")]
    [InlineData(StructureKind.Json, "{\"a\":1:2}", "a ':' is out of place (line 1, column 7)")]
    [InlineData(StructureKind.Json, "{\"a\":}", "a value is missing after ':' (line 1, column 5)")]
    [InlineData(StructureKind.Xml, "<a>\n<b></a>", "the end tag </a> does not match <b> (line 2, column 4)")]
    [InlineData(StructureKind.Xml, "</a>", "the end tag </a> has no start tag (line 1, column 1)")]
    [InlineData(StructureKind.Xml, "<a>\n  <b/>", "<a> is not closed (line 1, column 1)")]
    [InlineData(StructureKind.Xml, "<a/>\n text", "there is text outside the root element (line 2, column 2)")]
    [InlineData(StructureKind.Xml, "<a><!-- x</a>", "the comment is not closed (line 1, column 4)")]
    [InlineData(StructureKind.Xml, "<a k=\">", "the tag is not closed (line 1, column 1)")]
    [InlineData(StructureKind.Xml, "<a><![CDATA[x</a>", "the CDATA section is not closed (line 1, column 4)")]
    [InlineData(StructureKind.Xml, "<?xml", "the processing instruction is not closed (line 1, column 1)")]
    [InlineData(StructureKind.Xml, "<!DOCTYPE a [", "the DOCTYPE is not closed (line 1, column 1)")]
    [InlineData(StructureKind.Xml, "<a> < b</a>", "a '<' starts no tag (line 1, column 5)")]
    public void A_text_that_cannot_be_formatted_says_why_and_where(object kind, string source, string reason)
    {
        FormatResult result = Format(source, (StructureKind)kind);

        Assert.Null(result.Text);
        Assert.Null(result.Map);
        Assert.Equal(reason, result.Error);
    }

    [Theory]
    [InlineData(StructureKind.Json, "[", "]")]
    [InlineData(StructureKind.Xml, "<a>", "</a>")]
    public void Very_deep_nesting_is_refused_without_a_stack_overflow(object kind, string open, string close)
    {
        string source = string.Concat(Enumerable.Repeat(open, 100_000)) + string.Concat(Enumerable.Repeat(close, 100_000));

        FormatResult result = Format(source, (StructureKind)kind);

        Assert.StartsWith("it is nested too deeply", result.Error);
    }

    [Fact]
    public void A_long_text_has_one_run_for_each_stretch_that_was_copied()
    {
        // A text that is formatted already has one run per line, however long the lines and the text are.
        var source = new StringBuilder("[\n");
        for (int i = 0; i < 40_000; i++) source.Append("  \"").Append('x', 20).Append("\",\n");
        source.Append("  0\n]");

        FormatResult result = Format(source.ToString(), StructureKind.Json);

        Assert.Equal(source.ToString(), result.Text);
        Assert.Equal(40_003, result.Map!.Runs.Count);
    }

    [Fact]
    public void Offsets_are_mapped_both_ways_and_whitespace_maps_to_the_next_character()
    {
        const string source = "{\"a\" :   [1]}";
        FormatResult result = Format(source, StructureKind.Json);
        string text = result.Text!;
        OffsetMap map = result.Map!;

        for (int i = 0; i < source.Length; i++)
        {
            if (char.IsWhiteSpace(source[i])) continue;
            int there = map.ToFormatted(i);
            Assert.Equal(source[i], text[there]);
            Assert.Equal(i, map.ToSource(there));
        }

        // The spaces before the bracket stand for the bracket, and the line break and indentation before the 1 for the 1.
        Assert.Equal(text.IndexOf('['), map.ToFormatted(source.IndexOf('[') - 2));
        Assert.Equal(source.IndexOf('1'), map.ToSource(text.IndexOf('1') - 3));
        Assert.Equal(text.Length, map.ToFormatted(source.Length));
        Assert.Equal(source.Length, map.ToSource(text.Length));
    }

    [Fact]
    public void A_display_offset_is_read_back_through_the_breaks_of_a_long_line()
    {
        string source = "[\"" + new string('a', PreviewText.PieceLength + 100) + "\",2]";
        var file = new PreviewFile("x.json", source, false, source.Length, default, PreviewText.Layout(source));

        PreviewContent content = PreviewContent.Of(file, StructureKind.Json);

        Assert.True(content.IsFormatted);
        Assert.NotEmpty(content.Layout.BreakOffsets);
        for (int offset = 0; offset < source.Length; offset++)
        {
            int shown = content.DisplayOffset(offset);
            Assert.Equal(source[offset], content.Layout.Display[shown]);
            Assert.Equal(offset, content.SourceOffset(shown));
        }
    }

    [Theory]
    [InlineData("a.json", "", null, StructureKind.Json)]
    [InlineData("a.csproj", "<a/>", null, StructureKind.Xml)]
    [InlineData("a.txt", "", null, null)]
    [InlineData("a.odd", "", "xml", StructureKind.Xml)]
    [InlineData("a.json", "", "text", null)]
    public void The_kind_of_a_file_is_that_of_the_language_it_is_coloured_with(string path, string text, string? choice, object? expected) =>
        Assert.Equal((StructureKind?)expected, StructureFormatter.KindOf(path, text, choice));
}
