using Mdedit.Core.Render;
using Mdedit.Core.Tests.Render;
using static Mdedit.Core.Tests.Asciidoc.AdocDump;

namespace Mdedit.Core.Tests.Asciidoc;

/// <summary>The block constructs, one case per rule of Asciidoctor that changes what is shown.</summary>
public sealed class AsciidocBlockTests
{
    [Theory]
    [InlineData("= T", "H1: T")]
    [InlineData("== A\n\n=== B\n\n====== F", "H2: A\nH3: B\nH6: F")]
    [InlineData("## Markdown style ##", "H2: Markdown style")]
    [InlineData("= T =", "H1: T")]
    [InlineData("Setext\n------", "H2: Setext")]
    [InlineData("[discrete]\n== D", "H2: D")]
    [InlineData("=No space", "Paragraph: =No space")]
    [InlineData("====== F\n\n======= G", "H6: F\nParagraph: ======= G")]
    public void Titles(string source, string expected) => Assert.Equal(expected, Of(source));

    [Fact]
    public void The_header_lines_after_the_title_are_shown_and_define_attributes() =>
        Assert.Equal(
            "H1: T\nParagraph: Ann Lee / v1.2\nRaw: {Html::x: 1}\nParagraph: Ann 1.2 1",
            Of("= T\nAnn Lee\nv1.2\n:x: 1\n\n{firstname} {revnumber} {x}"));

    [Theory]
    [InlineData("a\nb\n\nc", "Paragraph: a b\nParagraph: c")]
    [InlineData("a +\nb", "Paragraph: a / b")]
    [InlineData("[%hardbreaks]\na\nb", "Paragraph: a / b")]
    [InlineData(":hardbreaks:\n\na\nb", "Raw: {Html::hardbreaks:}\nParagraph: a / b")]
    [InlineData("  one\n    two", "Code(-): one /   two")]
    [InlineData(".Head\ntext", "Paragraph: {em:Head}\nParagraph: text")]
    [InlineData("'''\n\n---\n\n* * *", "Break\nBreak\nBreak")]
    [InlineData("<<<", "Raw: {Html:<<<}")]
    public void Paragraphs_and_breaks(string source, string expected) => Assert.Equal(expected, Of(source));

    [Theory]
    [InlineData("// c\n:a: 1\nifdef::a[]\nx\nendif::[]", "Raw: {Html:// c} / {Html::a: 1} / {Html:ifdef::a[]}\nParagraph: x\nRaw: {Html:endif::[]}")]
    [InlineData("////\nhidden\n////", "Raw: {Html:////} / {Html:hidden} / {Html:////}")]
    [InlineData("++++\n<i>x</i>\n++++", "Raw: {Html:<i>x</i>}")]
    [InlineData("a\n// c\nb", "Paragraph: a / {Html:// c} / b")]
    public void Lines_shown_dim_as_written(string source, string expected) => Assert.Equal(expected, Of(source));

    [Theory]
    [InlineData("----\na\n  b\n----", "Code(-): a /   b")]
    [InlineData("....\n*a*\n....", "Code(-): *a*")]
    [InlineData("```ruby\nx\n```", "Code(ruby): x")]
    [InlineData("[source,c#]\n----\nx\n----", "Code(c#): x")]
    [InlineData("[source, java]\n----\nx\n----", "Code(java): x")]
    [InlineData("[,go]\n----\nx\n----", "Code(go): x")]
    [InlineData(":source-language: sh\n\n----\nx\n----", "Raw: {Html::source-language: sh}\nCode(sh): x")]
    [InlineData("[source,js]\nlet a\nlet b\n\nc", "Code(js): let a / let b\nParagraph: c")]
    [InlineData("------\n----\n------", "Code(-): ----")]
    [InlineData("----\nunterminated", "Code(-): unterminated")]
    [InlineData("----\nx <1>\n----\n<1> why", "Code(-): x <1>\nParagraph [written <1>*]: why")]
    public void Code_blocks(string source, string expected) => Assert.Equal(expected, Of(source));

    [Theory]
    [InlineData("NOTE: a\nb", "Paragraph [note*]: a b")]
    [InlineData("[WARNING]\n====\na\n\nb\n====", "Paragraph [warning*]: a\nParagraph [warning]: b")]
    [InlineData("[TIP]\nx", "Paragraph [tip*]: x")]
    [InlineData("Note: x", "Paragraph: Note: x")]
    [InlineData("____\nq\n____", "Paragraph [quote*]: q")]
    [InlineData("====\ne\n====", "Paragraph [quote*]: e")]
    [InlineData("****\ns\n****", "Paragraph [quote*]: s")]
    [InlineData("--\no\n--", "Paragraph: o")]
    [InlineData("[abstract]\n--\no\n--", "Paragraph [quote*]: o")]
    [InlineData("[sidebar]\ntext", "Paragraph [quote*]: text")]
    [InlineData("[quote, Ann, Book]\nsaid", "Paragraph [quote*]: said\nParagraph [quote]: \u2014 Ann, Book")]
    [InlineData("[verse]\n____\n a\nb\n____", "Paragraph [quote*]:  a / b")]
    [InlineData("> md\n> quote\n> -- Ann", "Paragraph [quote*]: md quote\nParagraph [quote]: \u2014 Ann")]
    [InlineData("\"said\nit\"\n-- Ann", "Paragraph [quote*]: said it\nParagraph [quote]: \u2014 Ann")]
    [InlineData("====\n====", "")]
    [InlineData("****\n____\nin\n____\n****", "Paragraph [quote*] [quote*]: in")]
    public void Containers(string source, string expected) => Assert.Equal(expected, Of(source));

    [Fact]
    public void A_code_block_starts_at_its_attribute_line_and_ends_after_its_delimiter()
    {
        RenderDocument doc = Parse(".T\n[source,c]\n----\nx\n----\n");

        Assert.Equal("Paragraph 0..2 level=0 lang=- tight=yes first=no containers=[-]", RenderDump.Shape(doc.Blocks[0]));
        Assert.Equal("Code 3..25 level=0 lang=c tight=yes first=no containers=[-]", RenderDump.Shape(doc.Blocks[1]));
        Assert.Equal("x@19/CodeBlock", RenderDump.Cells(doc.Blocks[1], 0));
    }

    [Fact]
    public void A_byte_order_mark_and_carriage_returns_do_not_move_offsets()
    {
        RenderDocument doc = Parse("\uFEFF== A\r\n\r\nb\rc");

        Assert.Equal("A@4/Heading#2", RenderDump.Cells(doc.Blocks[0], 0));
        Assert.Equal("b@9| @10|c@11", RenderDump.Cells(doc.Blocks[1], 0));
    }
}
