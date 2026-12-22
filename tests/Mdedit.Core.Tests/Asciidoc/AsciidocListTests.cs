using Mdedit.Core.Render;
using Mdedit.Core.Tests.Render;
using static Mdedit.Core.Tests.Asciidoc.AdocDump;

namespace Mdedit.Core.Tests.Asciidoc;

/// <summary>Lists: nesting by marker, attached blocks, continuation lines and markers.</summary>
public sealed class AsciidocListTests
{
    [Theory]
    [InlineData("* a\n* b", "Paragraph [bullet0*]: a\nParagraph [bullet0*]: b")]
    [InlineData("- a\n* b\n- c", "Paragraph [bullet0*]: a\nParagraph [bullet0] [bullet1*]: b\nParagraph [bullet0*]: c")]
    [InlineData("** a\n* b", "Paragraph [bullet0*]: a\nParagraph [bullet0] [bullet1*]: b")]
    [InlineData("* a\n\n\n* b", "Paragraph [bullet0*]: a\nParagraph [bullet0*]: b")]
    [InlineData("* a\nmore\n   indented", "Paragraph [bullet0*]: a more indented")]
    [InlineData("* a\n+\nb\n\nc", "Paragraph [bullet0*]: a\nParagraph [bullet0]: b\nParagraph: c")]
    [InlineData("* a\n** b\n\n+\nfor a", "Paragraph [bullet0*]: a\nParagraph [bullet0] [bullet1*]: b\nParagraph [bullet0]: for a")]
    [InlineData("* a\n\n  lit", "Paragraph [bullet0*]: a\nCode(-) [bullet0]: lit")]
    [InlineData("* a\n+\n----\nc\n----\n* b", "Paragraph [bullet0*]: a\nCode(-) [bullet0]: c\nParagraph [bullet0*]: b")]
    [InlineData("* a\n----------\nc\n----------", "Paragraph [bullet0*]: a\nCode(-): c")]
    [InlineData("* a\n\npara", "Paragraph [bullet0*]: a\nParagraph: para")]
    [InlineData(". a\n.. b\n. c", "Paragraph [number 1.*]: a\nParagraph [number 1.] [number 1.*]: b\nParagraph [number 2.*]: c")]
    [InlineData("[start=4]\n. a\n. b", "Paragraph [number 4.*]: a\nParagraph [number 5.*]: b")]
    [InlineData("3. a\n4. b", "Paragraph [written 3.*]: a\nParagraph [written 4.*]: b")]
    [InlineData("* [ ] a\n* [x] b\n* [*] c", "Paragraph [bullet0*]: {TaskBox:[ ]} a\nParagraph [bullet0*]: {TaskBox:[x]} b\nParagraph [bullet0*]: {TaskBox:[*]} c")]
    [InlineData("t:: d", "Paragraph: {strong:t}\nParagraph [indent*]: d")]
    [InlineData("t::\n\nd\nmore", "Paragraph: {strong:t}\nParagraph [indent*]: d more")]
    [InlineData("a::\nb:: d", "Paragraph: {strong:a}\nParagraph: {strong:b}\nParagraph [indent*]: d")]
    [InlineData("a:: x\nb::: y", "Paragraph: {strong:a}\nParagraph [indent*]: x\nParagraph [indent]: {strong:b}\nParagraph [indent] [indent*]: y")]
    [InlineData("<1> one\n<.> two", "Paragraph [written <1>*]: one\nParagraph [written <.>*]: two")]
    [InlineData(":::", "Paragraph: {strong::}")]
    public void Structure(string source, string expected) => Assert.Equal(expected, Of(source));

    [Fact]
    public void A_written_number_maps_the_source_and_a_generated_one_does_not()
    {
        RenderDocument written = Parse("12. a");
        RenderDocument generated = Parse(". a");

        Assert.Equal("ordered:12.@0*", RenderDump.Containers(written.Blocks[0]));
        Assert.False(written.Blocks[0].Containers[0].IsGenerated);
        Assert.True(generated.Blocks[0].Containers[0].IsGenerated);
        Assert.All(LinePrefix.Containers(generated.Blocks[0], showMarker: true), cell => Assert.False(cell.IsMapped));
        Assert.Equal(new[] { 0, 1, 2 }, LinePrefix.Containers(written.Blocks[0], showMarker: true).Take(3).Select(cell => cell.Offset + 4));
    }
}
