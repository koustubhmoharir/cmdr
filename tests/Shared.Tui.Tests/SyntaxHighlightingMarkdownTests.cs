using System.Diagnostics;
using Terminal.Gui.Editor.Highlighting;

namespace Shared.Tui.Tests;

/// <summary>The Markdown grammar, with the runs asserted per line.</summary>
public sealed class SyntaxHighlightingMarkdownTests
{
    private static readonly IHighlightingDefinition Markdown = SyntaxHighlighting.Markdown;

    [Fact]
    public void Each_code_span_is_coloured_and_the_text_between_them_is_not()
    {
        Check("a `b` c `d_e` f_g `h`", ("`b`", "Code"), ("`d_e`", "Code"), ("`h`", "Code"));
        Check("x_y `b` z_w", ("`b`", "Code"));
        Check("[a](b) and `c` and [d](e)", ("[a](b)", "Link"), ("`c`", "Code"), ("[d](e)", "Link"));
    }

    [Theory]
    [InlineData("``a ` b``")]
    [InlineData("`` `a` ``")]
    [InlineData("```a``b```")]
    [InlineData("`*a* [b](c) # d`")]
    [InlineData("`a\\`")]
    public void A_code_span_ends_at_a_run_of_the_same_length(string code) => Check($"x {code} y", (code, "Code"));

    [Theory]
    [InlineData("a `b")]
    [InlineData("a ``b` c")]
    [InlineData("a \\`b")]
    [InlineData("a **b")]
    [InlineData("a *b")]
    [InlineData("snake_case_name")]
    [InlineData("2 * 3 * 4")]
    [InlineData("#hash")]
    [InlineData("[a] (b)")]
    public void Look_alikes_and_unclosed_marks_are_text(string line) => Check(line);

    [Fact]
    public void The_other_constructs()
    {
        Check("# A `b` *c*", ("# A `b` *c*", "Heading"));
        Check("**a** b **c**", ("**a**", "StrongEmphasis"), ("**c**", "StrongEmphasis"));
        Check("*a* b _c_ __d__", ("*a*", "Emphasis"), ("_c_", "Emphasis"), ("__d__", "StrongEmphasis"));
        Check("**a `*` b**", ("**a `*` b**", "StrongEmphasis"));
        Check("![a](b.png) [c][d] [e](f_(g))", ("![a](b.png)", "Image"), ("[c][d]", "Link"), ("[e](f_(g))", "Link"));
        CheckLines("> a `b`\n> c\nd", [("> a `b`", "BlockQuote")], [("> c", "BlockQuote")], []);
    }

    [Fact]
    public void A_fenced_block_is_code_and_holds_no_markup()
    {
        CheckLines(
            "```csharp\n# a\n\n*b* `c`\n```\n`d`\r\n~~~\r\ne\r\n~~~\r\nf",
            [("```csharp", "Code")],
            [("# a", "Code")],
            [],
            [("*b* `c`", "Code")],
            [("```", "Code")],
            [("`d`", "Code")],
            [("~~~", "Code")],
            [("e", "Code")],
            [("~~~", "Code")],
            []);
    }

    [Fact]
    public void Indented_code_is_code_and_a_nested_list_is_not()
    {
        CheckLines(
            "- a\n    - for `b` in c\n    1. d\n\n    x = `1`\n    - `e`\nf",
            [],
            [("`b`", "Code")],
            [],
            [],
            [("    x = `1`", "Code")],
            [("`e`", "Code")],
            []);
    }

    [Fact]
    public void Code_looks_the_same_in_markdown_and_asciidoc_blocks_and_spans()
    {
        VisualRoleOf(Markdown, "Code", out var expected);
        VisualRoleOf(SyntaxHighlighting.Asciidoc, "Code", out var span);
        VisualRoleOf(SyntaxHighlighting.Asciidoc, "Block", out var block);
        Assert.NotNull(expected);
        Assert.Equal(expected, span);
        Assert.Equal(expected, block);
    }

    [Theory]
    [InlineData("*a _b ")]
    [InlineData("`a ``b ")]
    [InlineData("[a ![b ")]
    [InlineData("**a __b ")]
    [InlineData("[a](b ")]
    [InlineData("*")]
    [InlineData("_")]
    [InlineData("`")]
    [InlineData("[")]
    public void A_longest_line_of_unclosed_marks_is_read_in_time(string repeated)
    {
        string line = string.Concat(Enumerable.Repeat(repeated, SyntaxHighlighting.MaxLineLength / repeated.Length));
        SyntaxRuns.Single(Markdown, "warm up");
        long start = Stopwatch.GetTimestamp();
        SyntaxRuns.Single(Markdown, line);
        Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(3), $"{Stopwatch.GetElapsedTime(start)}");
    }

    private static void VisualRoleOf(IHighlightingDefinition definition, string colour, out object? role) =>
        role = definition.GetNamedColor(colour)!.Role;

    private static void Check(string line, params (string, string)[] runs) => Assert.Equal(runs, SyntaxRuns.Single(Markdown, line));

    private static void CheckLines(string text, params (string, string)[][] lines)
    {
        List<List<(string Text, string Colour)>> actual = SyntaxRuns.Lines(Markdown, text);
        Assert.Equal(lines.Length, actual.Count);
        for (int i = 0; i < lines.Length; i++)
        {
            Assert.Equal(lines[i], actual[i]);
        }
    }
}
