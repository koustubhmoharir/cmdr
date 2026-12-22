using Terminal.Gui.Editor.Highlighting;

namespace Shared.Tui.Tests;

/// <summary>The AsciiDoc grammar, with the runs asserted per line.</summary>
public sealed class SyntaxHighlightingAsciidocTests
{
    private static readonly IHighlightingDefinition Asciidoc = SyntaxHighlighting.Asciidoc;

    [Fact]
    public void The_definition_without_a_text_is_the_one_of_the_files_and_the_language()
    {
        Assert.Same(SyntaxHighlighting.Asciidoc, SyntaxHighlighting.ForFile("a.adoc", "= T"));
        Assert.Same(SyntaxHighlighting.Asciidoc, SyntaxHighlighting.ForLanguage("asciidoc", "= T"));
    }

    [Theory]
    [InlineData("= Title")]
    [InlineData("== Title")]
    [InlineData("=== Title")]
    [InlineData("==== Title")]
    [InlineData("===== Title")]
    [InlineData("====== Title")]
    [InlineData("== A *bold* `title`")]
    public void A_section_title_is_a_heading_as_a_whole(string line) => Check(line, (line, "Heading"));

    [Theory]
    [InlineData("=Title")]
    [InlineData("======= Title")]
    [InlineData(" == Title")]
    [InlineData("a == b")]
    [InlineData("== ")]
    public void Other_equals_signs_are_no_heading(string line) => Check(line);

    [Theory]
    [InlineData(".Title of a block")]
    [InlineData("..hidden file")]
    public void A_block_title_is_coloured_as_a_whole(string line) => Check(line, (line, "BlockTitle"));

    [Theory]
    [InlineData("...etc")]
    [InlineData("see .NET")]
    public void Other_dots_are_no_block_title(string line) => Check(line);

    [Fact]
    public void An_attribute_entry_has_its_name_coloured_and_the_references_of_its_value()
    {
        Check(":toc:", (":toc:", "Attribute"));
        Check(":!sectids:", (":!sectids:", "Attribute"));
        Check(":source-highlighter: rouge_x *y*", (":source-highlighter:", "Attribute"));
        Check(
            ":url: http://a.org/ {v}",
            (":url:", "Attribute"), ("http://a.org/", "Link"), ("{v}", "Attribute"));
        Check(":no space");
        Check("a :b: c");
    }

    [Theory]
    [InlineData("[source,csharp]")]
    [InlineData("[cols=\"1,3\",options=\"header\"]")]
    [InlineData("[.role]")]
    [InlineData("[#id]")]
    [InlineData("[NOTE]")]
    [InlineData("[]")]
    [InlineData("[[anchor]]")]
    [InlineData("[[anchor,Reference text]]")]
    public void A_block_attribute_line_or_anchor_is_a_directive(string line) => Check(line, (line, "Directive"));

    [Theory]
    [InlineData("[1] and more")]
    [InlineData("an [x]")]
    public void Brackets_in_a_line_of_text_are_text(string line) => Check(line);

    [Fact]
    public void A_line_comment_is_a_comment_and_three_slashes_are_not()
    {
        Check("// a *b* c", ("// a *b* c", "Comment"));
        Check("//", ("//", "Comment"));
        Check("/// not");
        Check("a // not");
    }

    [Theory]
    [InlineData("////", "Comment", "Comment")]
    [InlineData("----", "Delimiter", "Block")]
    [InlineData("....", "Delimiter", "Block")]
    [InlineData("++++", "Delimiter", "Block")]
    public void A_verbatim_block_has_one_colour_and_no_markup(string delimiter, string delimiterColour, string colour)
    {
        const string content = "== x *a* _b_ {c} <<d>> // e";
        CheckLines(
            $"{delimiter}\n{content}\n\n* f\n{delimiter}\n*g*",
            [(delimiter, delimiterColour)],
            [(content, colour)],
            [],
            [("* f", colour)],
            [(delimiter, delimiterColour)],
            [("*g*", "StrongEmphasis")]);
    }

    [Theory]
    [InlineData('-', 4, 5)]
    [InlineData('.', 5, 4)]
    [InlineData('+', 6, 4)]
    [InlineData('-', 5, 6)]
    public void A_block_ends_at_a_delimiter_of_its_own_length(char character, int length, int other)
    {
        string delimiter = new(character, length);
        string inner = new(character, other);
        CheckLines(
            $"{delimiter}\n{inner}\nx\n{delimiter}\n*g*",
            [(delimiter, "Delimiter")],
            [(inner, "Block")],
            [("x", "Block")],
            [(delimiter, "Delimiter")],
            [("*g*", "StrongEmphasis")]);
    }

    [Fact]
    public void Delimiters_of_seven_or_more_close_at_any_of_them()
    {
        CheckLines(
            "-------\n----\n---------\n*g*",
            [("-------", "Delimiter")],
            [("----", "Block")],
            [("---------", "Delimiter")],
            [("*g*", "StrongEmphasis")]);
    }

    [Fact]
    public void A_comment_block_of_five_is_not_closed_by_four()
    {
        CheckLines(
            "/////\n////\n/////\nx",
            [("/////", "Comment")],
            [("////", "Comment")],
            [("/////", "Comment")],
            []);
    }

    [Fact]
    public void A_fenced_block_takes_a_language()
    {
        CheckLines(
            "```ruby\nputs *a*\n```\n`b`",
            [("```ruby", "Delimiter")],
            [("puts *a*", "Block")],
            [("```", "Delimiter")],
            [("`b`", "Code")]);
    }

    [Theory]
    [InlineData("----")]
    [InlineData("....")]
    [InlineData("```")]
    [InlineData("++++")]
    public void An_unclosed_block_runs_to_the_end(string delimiter)
    {
        CheckLines($"{delimiter}\n*a*\n== b", [(delimiter, "Delimiter")], [("*a*", "Block")], [("== b", "Block")]);
    }

    [Theory]
    [InlineData("====")]
    [InlineData("=====")]
    [InlineData("****")]
    [InlineData("____")]
    [InlineData("--")]
    public void Other_delimiters_colour_their_line_only(string delimiter)
    {
        CheckLines(
            $"{delimiter}\n*a*\n{delimiter}",
            [(delimiter, "Delimiter")],
            [("*a*", "StrongEmphasis")],
            [(delimiter, "Delimiter")]);
    }

    [Fact]
    public void Cell_bars_are_coloured_in_a_table_only_and_the_table_closes()
    {
        CheckLines(
            "a | b\n|===\n|*c* |d\\|e\n2+|f\n|===\ng | h\n|===\n|===\n|i",
            [],
            [("|===", "Delimiter")],
            [("|", "Delimiter"), ("*c*", "StrongEmphasis"), ("|", "Delimiter")],
            [("|", "Delimiter")],
            [("|===", "Delimiter")],
            [],
            [("|===", "Delimiter")],
            [("|===", "Delimiter")],
            []);
    }

    [Fact]
    public void A_block_in_a_table_is_verbatim()
    {
        CheckLines(
            "|===\na|\n----\n|x\n----\n|===\n|y",
            [("|===", "Delimiter")],
            [("|", "Delimiter")],
            [("----", "Delimiter")],
            [("|x", "Block")],
            [("----", "Delimiter")],
            [("|===", "Delimiter")],
            []);
    }

    [Theory]
    [InlineData("* item", "*")]
    [InlineData("*** item", "***")]
    [InlineData("- item", "-")]
    [InlineData(". item", ".")]
    [InlineData(".. item", "..")]
    [InlineData("12. item", "12.")]
    [InlineData("<1> item", "<1>")]
    [InlineData("<.> item", "<.>")]
    public void A_list_marker_is_coloured_alone(string line, string marker) => Check(line, (marker, "ListMarker"));

    [Fact]
    public void An_indented_marker_and_the_markup_of_an_item()
    {
        Check("  ** *a*", ("  **", "ListMarker"), ("*a*", "StrongEmphasis"));
        Check("* a * b", ("*", "ListMarker"));
    }

    [Theory]
    [InlineData("term:: text", "term::")]
    [InlineData("A longer term:::", "A longer term:::")]
    [InlineData("t;; text", "t;;")]
    public void A_description_term_is_a_marker(string line, string term) => Check(line, (term, "ListMarker"));

    [Theory]
    [InlineData("std::vector")]
    [InlineData("-x")]
    [InlineData("1.5 times")]
    [InlineData("a - b")]
    public void Other_text_is_no_marker(string line) => Check(line);

    [Theory]
    [InlineData("NOTE")]
    [InlineData("TIP")]
    [InlineData("IMPORTANT")]
    [InlineData("WARNING")]
    [InlineData("CAUTION")]
    public void An_admonition_label_is_coloured(string label)
    {
        Check($"{label}: *a*", ($"{label}:", "Admonition"), ("*a*", "StrongEmphasis"));
        Check($"a {label}: b");
    }

    [Fact]
    public void Block_macros_take_the_whole_line()
    {
        Check("include::a/b_c_.adoc[leveloffset=+1]", ("include::a/b_c_.adoc[leveloffset=+1]", "Directive"));
        Check("ifdef::env[]", ("ifdef::env[]", "Directive"));
        Check("toc::[]", ("toc::[]", "Directive"));
        Check("image::a b.png[Alt *text*]", ("image::a b.png[Alt *text*]", "Image"));
    }

    [Theory]
    [InlineData("*a b*", "StrongEmphasis")]
    [InlineData("_a b_", "Emphasis")]
    [InlineData("`a b`", "Code")]
    [InlineData("#a b#", "Mark")]
    [InlineData("**a b**", "StrongEmphasis")]
    [InlineData("__a b__", "Emphasis")]
    [InlineData("``a b``", "Code")]
    [InlineData("##a b##", "Mark")]
    [InlineData("*a*", "StrongEmphasis")]
    [InlineData("*2*3*", "StrongEmphasis")]
    [InlineData("*a_b*", "StrongEmphasis")]
    [InlineData("_snake_case_", "Emphasis")]
    [InlineData("`a*b_c`", "Code")]
    [InlineData("`*a*`", "Code")]
    public void An_inline_construct_is_coloured_with_its_marks(string markup, string colour)
    {
        Check(markup, (markup, colour));
        Check($"x ({markup}), y", (markup, colour));
    }

    [Fact]
    public void Unconstrained_forms_stand_inside_words()
    {
        Check("a**b**c d__e__f g``h``i j##k##l", ("**b**", "StrongEmphasis"), ("__e__", "Emphasis"), ("``h``", "Code"), ("##k##", "Mark"));
    }

    [Fact]
    public void Constrained_marks_follow_a_colon_after_them()
    {
        Check("*Bold*: x", ("*Bold*", "StrongEmphasis"));
    }

    [Theory]
    [InlineData("snake_case_name")]
    [InlineData("2*3*4")]
    [InlineData("a*b*")]
    [InlineData("*a*b")]
    [InlineData("a * b * c")]
    [InlineData("* a*", "ListMarker")]
    [InlineData("x *a * y")]
    [InlineData("x * a* y")]
    [InlineData("C# and F#")]
    [InlineData("&#8212; and &#x2014;")]
    [InlineData("x:_a_ y;*b* z}`c`")]
    [InlineData("\\*a* \\_b_ \\`c` \\{d} \\<<e>>")]
    [InlineData("x \"`a`\" y")]
    public void Text_that_is_not_markup_is_not_coloured(string line, string? marker = null)
    {
        Assert.Equal(marker is null ? [] : [("*", marker)], SyntaxRuns.Single(Asciidoc, line));
    }

    [Theory]
    [InlineData("x *a b")]
    [InlineData("x _a b")]
    [InlineData("x `a b")]
    [InlineData("x #a b")]
    [InlineData("x **a b")]
    [InlineData("x __a b")]
    [InlineData("x ``a b")]
    [InlineData("x ##a b")]
    [InlineData("x <<a b")]
    [InlineData("x {a b")]
    [InlineData("x link:a[b")]
    public void An_unclosed_mark_colours_nothing_on_its_line_or_later(string line)
    {
        CheckLines($"{line}\nplain* _ ` # >> }} ]", [], []);
    }

    [Fact]
    public void An_unclosed_mark_does_not_take_a_later_construct()
    {
        Check("*a *b*", ("*b*", "StrongEmphasis"));
        Check("`a _b_", ("_b_", "Emphasis"));
    }

    [Theory]
    [InlineData("xref:a.adoc#_b_c[See *this*]", "Link")]
    [InlineData("xref:a.adoc[]", "Link")]
    [InlineData("link:http://a.org/x_y_[z]", "Link")]
    [InlineData("link:a.pdf[see [1]]", "Link")]
    [InlineData("image:a.png[Alt]", "Image")]
    [InlineData("image:a b.png[]", "Image")]
    [InlineData("http://a.org/x_y_z?q=*1*&r", "Link")]
    [InlineData("https://a.org[the *site*]", "Link")]
    [InlineData("<<_a_b>>", "Link")]
    [InlineData("<<id,Some text>>", "Link")]
    [InlineData("{a-b}", "Attribute")]
    [InlineData("{counter:n}", "Attribute")]
    public void Macros_urls_and_references_are_coloured_as_a_whole(string markup, string colour)
    {
        Check($"see {markup} now", (markup, colour));
    }

    [Fact]
    public void A_url_leaves_the_punctuation_after_it()
    {
        Check("at http://a.org/b.", ("http://a.org/b", "Link"));
        Check("(http://a.org), x", ("http://a.org", "Link"));
    }

    [Theory]
    [InlineData("a << b >> c")]
    [InlineData("{ x }")]
    [InlineData("xref: none")]
    [InlineData("http: no")]
    public void Look_alikes_of_macros_are_text(string line) => Check(line);

    [Fact]
    public void Carriage_returns_of_crlf_text_change_nothing()
    {
        CheckLines(
            "== T\r\n----\r\n*a*\r\n----\r\n|===\r\n|b\r\n|===\r\n// c\r\n*d*\r\n",
            [("== T", "Heading")],
            [("----", "Delimiter")],
            [("*a*", "Block")],
            [("----", "Delimiter")],
            [("|===", "Delimiter")],
            [("|", "Delimiter")],
            [("|===", "Delimiter")],
            [("// c", "Comment")],
            [("*d*", "StrongEmphasis")],
            []);
    }

    [Theory]
    [InlineData("Heading")]
    [InlineData("Emphasis")]
    [InlineData("StrongEmphasis")]
    [InlineData("Code")]
    [InlineData("Link")]
    [InlineData("Image")]
    public void A_shared_construct_looks_as_in_markdown(string colour)
    {
        HighlightingColor markdown = SyntaxHighlighting.ForFile("a.md", string.Empty)!.GetNamedColor(colour)!;
        HighlightingColor asciidoc = Asciidoc.GetNamedColor(colour)!;
        Assert.Equal(markdown.Role, asciidoc.Role);
        Assert.Equal(markdown.Bold, asciidoc.Bold);
        Assert.Equal(markdown.Italic, asciidoc.Italic);
    }

    private static void Check(string line, params (string, string)[] runs) => Assert.Equal(runs, SyntaxRuns.Single(Asciidoc, line));

    private static void CheckLines(string text, params (string, string)[][] lines)
    {
        List<List<(string Text, string Colour)>> actual = SyntaxRuns.Lines(Asciidoc, text);
        Assert.Equal(lines.Length, actual.Count);
        for (int i = 0; i < lines.Length; i++)
        {
            Assert.Equal(lines[i], actual[i]);
        }
    }
}
