using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Mdedit.Core.Tables;
using Shared.Core;

namespace Mdedit.Core.Tests.Editing;

/// <summary>
/// A pipe in a code span of a Markdown table cell: the source writes <c>\|</c> and the code shows <c>|</c>, as GFM says. The backslash is the
/// pipe's, so that edits, copy and search treat the two as one character. Outside a table the backslash is part of the code.
/// </summary>
public sealed class TableCodePipeTests
{
    // The code of the second row: "a" at 15, the backslash at 16, the pipe at 17, "b" at 18, the closing mark at 19.
    private const string Table = "| h |\n|---|\n| `a\\|b` |\n";

    private static string Shown(string source) =>
        string.Concat(RenderDocument.Parse(source).Blocks[^1].Runs[^1].Cells.Where(cell => cell.IsMapped).Select(cell => cell.Text));

    [Theory]
    [InlineData("| h |\n|---|\n| `a\\|b` |\n", "a|b")]
    [InlineData("| h |\n|---|\n| `\\|` |\n", "|")]
    [InlineData("| h |\n|---|\n| `a\\\\|b` |\n", "a\\|b")]
    [InlineData("| h |\n|---|\n| `a\\` |\n", "a\\")]
    [InlineData("`a\\|b`", "a\\|b")]
    public void The_code_shows_what_gfm_shows(string source, string expected)
    {
        Assert.Equal(expected, Shown(source));
    }

    [Fact]
    public void The_pipe_keeps_its_own_offset()
    {
        int[] offsets = RenderDocument.Parse(Table).Blocks[0].Runs[1].Cells.Where(cell => cell.IsMapped).Select(cell => cell.Offset).ToArray();

        Assert.Equal([15, 17, 18], offsets);
    }

    [Fact]
    public void Deleting_the_pipe_takes_its_backslash()
    {
        Assert.Equal("| h |\n|---|\n| `ab` |\n", EditCase.Backspace(Table, 18).Text);
        Assert.Equal("| h |\n|---|\n| `ab` |\n", EditCase.Delete(Table, 17).Text);
        Assert.Equal("| h |\n|---|\n| `a` |\n", EditCase.Replace(Table, 17, 19, string.Empty).Text);
    }

    [Theory]
    [InlineData(17, "| h |\n|---|\n| `ax\\|b` |\n")]
    [InlineData(18, "| h |\n|---|\n| `a\\|xb` |\n")]
    public void Typing_beside_the_pipe_leaves_its_escape_whole(int caret, string expected)
    {
        Assert.Equal(expected, EditCase.Type(Table, caret, "x").Text);
    }

    [Fact]
    public void A_typed_pipe_in_a_code_of_a_cell_is_escaped()
    {
        Assert.Equal(new EditCase.Outcome("| h |\n|---|\n| `a\\|b` |\n", 18), EditCase.Type("| h |\n|---|\n| `ab` |\n", 16, "|"));
        Assert.Equal("| h |\n|---|\n| `a` |\n| `x\\|` |\n", EditCase.Type("| h |\n|---|\n| `a` |\n| `x` |\n", 24, "|").Text);
        Assert.Equal("`a|b`", EditCase.Type("`ab`", 2, "|").Text);
    }

    [Fact]
    public void A_pipe_is_pasted_into_a_code_of_a_cell()
    {
        Assert.Equal("| h |\n|---|\n| `a\\|b` |\n", EditCase.Paste("| h |\n|---|\n| `ab` |\n", 16, 16, "|").Text);
    }

    [Fact]
    public void Plain_text_copy_and_search_see_one_pipe()
    {
        RenderDocument doc = RenderDocument.Parse(Table);

        Assert.Equal("a|b", TextExtraction.PlainText(doc, 15, 19));
        SourceRange match = Assert.Single(RenderSearch.Find(doc, SearchPattern.Create(new SearchQuery("a|b", false, false, false), out _)!).Matches);
        Assert.Equal((15, 19), (match.Start, match.End));
    }

    [Theory]
    [InlineData("a|b", "`a\\|b`")]
    [InlineData("|", "`\\|`")]
    [InlineData("a\\", "`a\\`")]
    public void Inline_code_takes_a_pipe_in_a_cell(string code, string expected)
    {
        const string source = "| h |\n|---|\n|  |\n";
        RenderDocument doc = RenderDocument.Parse(source);

        foreach (bool align in new[] { false, true })
        {
            var edit = Assert.IsType<ViewEditResult.Replacement>(InlineCode.Replace(MarkdownSyntax.Instance, doc, 14, 14, code, align));
            string written = source[..edit.Start] + edit.Text + source[(edit.Start + edit.Length)..];
            Assert.Contains(expected, written, StringComparison.Ordinal);
            Assert.Equal(code, Shown(written));
        }
    }

    [Theory]
    [InlineData("a\\|b", "| `a\\\\|b` |")]
    [InlineData("\\|))", "| `\\\\|))` |")]
    public void A_backslash_before_a_pipe_is_written_in_an_aligned_table(string code, string expected)
    {
        const string source = "| h |\n|---|\n|  |\n";
        RenderDocument doc = RenderDocument.Parse(source);

        foreach (bool align in new[] { false, true })
        {
            var edit = Assert.IsType<ViewEditResult.Replacement>(InlineCode.Replace(MarkdownSyntax.Instance, doc, 14, 14, code, align));
            string written = source[..edit.Start] + edit.Text + source[(edit.Start + edit.Length)..];
            Assert.Contains(expected, written, StringComparison.Ordinal);
            Assert.Equal(code, Shown(written));
            Assert.Single(TableSource.Parse(written, RenderDocument.Parse(written).Blocks[0]).Row(1).Contents);
        }
    }

    [Fact]
    public void The_code_around_a_caret_of_a_cell_shows_the_pipe_unescaped()
    {
        Assert.Equal("a|b", InlineCode.At(RenderDocument.Parse(Table), 17, inView: true)?.Text);
    }
}
