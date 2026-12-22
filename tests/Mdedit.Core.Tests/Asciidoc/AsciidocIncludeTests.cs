using Mdedit.Core.Render;
using Mdedit.Core.Tests.Render;
using Shared.Core;
using static Mdedit.Core.Tests.Asciidoc.AdocDump;

namespace Mdedit.Core.Tests.Asciidoc;

/// <summary>Includes: links to AsciiDoc files, the content of others, and how copy, search and the layout see it.</summary>
public sealed class AsciidocIncludeTests
{
    /// <summary>Files by target.</summary>
    private sealed class Files(params (string Target, string Content)[] files) : IIncludeSource
    {
        public string? Read(string target) => files.FirstOrDefault(file => file.Target == target).Content;
    }

    private static readonly Files Source = new(("a.cs", "int x;\n\nint y;\n"), ("inc.cs", "include::a.cs[]"), ("d/a.cs", "x"));

    [Theory]
    [InlineData("include::other.adoc[]", "{link0:other.adoc}", "other.adoc")]
    [InlineData("include::o.asciidoc[leveloffset=+1]", "{link0:o.asciidoc}", "o.asciidoc")]
    [InlineData("include::o.asc[tag=x]", "{link0:o.asc}", "o.asc")]
    [InlineData("include::o.adoc[The label]", "{link0:The label}", "o.adoc")]
    [InlineData("include::o.adoc[First,label=Named]", "{link0:Named}", "o.adoc")]
    public void An_asciidoc_file_is_a_link(string source, string shown, string url)
    {
        RenderDocument doc = Parse(source);

        Assert.Equal("Paragraph: " + shown, Of(doc));
        Assert.Equal(url, Assert.Single(doc.Blocks[0].Links).Url);
        foreach (Cell cell in doc.Blocks[0].Runs[0].Cells)
        {
            Assert.Equal(source.Substring(cell.Offset, 1), cell.Text);
        }
    }

    [Theory]
    [InlineData("include::a.cs[]", "Code(cs): int x; /  / int y;")]
    [InlineData("include::a.cs[lines=1]", "Code(cs): int x; /  / int y;")]
    [InlineData("include::{d}/a.cs[]", "Code(cs): x")]
    [InlineData("include::inc.cs[]", "Code(cs): include::a.cs[]")]
    [InlineData("include::no.cs[]", "Paragraph: {link0:include::no.cs[]}")]
    [InlineData("----\n1\ninclude::d/a.cs[]\n2\n----", "Code(-): 1 / x / 2")]
    [InlineData("----\ninclude::no.cs[]\n----", "Code(-): {link0:include::no.cs[]}")]
    public void Other_files_are_shown(string source, string expected) =>
        Assert.Equal(expected, Of(":d: d\n\n" + source, Source).Replace("Raw: {Html::d: d}\n", string.Empty));

    [Fact]
    public void Without_a_source_the_directive_is_shown() =>
        Assert.Equal("Paragraph: {link0:include::a.cs[]}", Of("include::a.cs[]"));

    [Fact]
    public void Included_text_is_synthetic_and_the_caret_rests_on_the_include_line()
    {
        RenderDocument doc = Parse("include::a.cs[]", Source);
        RenderDocument inside = Parse("----\n1\ninclude::a.cs[]\n----", Source);

        Assert.All(doc.Blocks[0].Runs.SelectMany(run => run.Cells), cell => Assert.False(cell.IsMapped));
        Assert.All(doc.Blocks[0].Runs, run => Assert.Equal(0, run.IncludeOffset));
        Assert.Equal("7,-,-,-,-,-", RenderDump.Offsets(inside.Blocks[0], 1));
        Assert.Null(inside.Blocks[0].Runs[0].IncludeOffset);
        Assert.Equal(7, inside.Blocks[0].Runs[3].IncludeOffset);
        Assert.Equal(7, inside.Blocks[0].Runs[3].Start);

        foreach ((RenderDocument document, int include) in new[] { (doc, 0), (inside, 7) })
        {
            DocumentLayout layout = DocumentLayout.Build(document, 40, new LayoutCache());
            (int line, int column) = layout.PositionOf(include);
            Assert.Equal(include, layout.OffsetAt(line, column));
        }
    }

    [Fact]
    public void Copy_takes_the_included_lines_with_their_include_line()
    {
        RenderDocument doc = Parse("----\n1\ninclude::a.cs[]\n2\n----", Source);

        Assert.Equal("1\nint x;\n\nint y;\n2", PlainTextCopy.Of(doc, 0, doc.Text.Length));
        Assert.Equal("int x;\n\nint y;", PlainTextCopy.Of(doc, 7, 8));
        Assert.Equal("1", PlainTextCopy.Of(doc, 5, 6));
    }

    [Fact]
    public void A_search_match_in_included_text_is_the_include_line()
    {
        RenderDocument doc = Parse("----\n1\ninclude::a.cs[]\n----", Source);

        RenderSearchResult result = RenderSearch.Find(doc, SearchPattern.Create(new SearchQuery("int", false, false, false), out _)!);

        Assert.Equal(new[] { new SourceRange(7, 22) }, result.Matches);
    }

    [Fact]
    public void The_content_key_tells_apart_blocks_with_the_same_source()
    {
        RenderBlock one = Parse("include::d/a.cs[]", new Files(("d/a.cs", "1"))).Blocks[0];
        RenderBlock two = Parse("include::d/a.cs[]", new Files(("d/a.cs", "2"))).Blocks[0];
        RenderBlock first = Parse(":v: 1\n\n{v}").Blocks[1];
        RenderBlock second = Parse(":v: 2\n\n{v}").Blocks[1];

        Assert.NotEqual(one.ContentKey, two.ContentKey);
        Assert.NotEqual(first.ContentKey, second.ContentKey);
        Assert.Equal(first.ContentKey, Parse(":v: 1\n\n{v}").Blocks[1].ContentKey);
        Assert.NotEqual(
            new LayoutKey("{v}", first, 40, string.Empty),
            new LayoutKey("{v}", second, 40, string.Empty));
    }
}
