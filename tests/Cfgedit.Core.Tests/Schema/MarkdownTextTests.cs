using Cfgedit.Core.Schema;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The Markdown-to-plain conversion of schema descriptions. Each row is a Markdown text and the exact plain text written out by hand.
/// </summary>
public sealed class MarkdownTextTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("Plain text.", "Plain text.")]
    [InlineData("# Title", "Title")]
    [InlineData("## Sub heading ##", "Sub heading")]
    [InlineData("#hashtag is not a heading", "#hashtag is not a heading")]
    [InlineData("Title\n=====\nBody", "Title\n\nBody")]
    [InlineData("Hard\n---", "Hard")]
    [InlineData("---", "")]
    [InlineData("**bold** and *em* and __strong__ and _under_", "bold and em and strong and under")]
    [InlineData("Use `a` and **b** together", "Use `a` and b together")]
    [InlineData("Keep `code *x*` here", "Keep `code *x*` here")]
    [InlineData("snake_case_name stays", "snake_case_name stays")]
    [InlineData("2 * 3 * 4", "2 * 3 * 4")]
    [InlineData("text with \\* escaped star", "text with * escaped star")]
    [InlineData("[docs](https://example.test/a)", "docs (https://example.test/a)")]
    [InlineData("[](https://example.test/b)", "https://example.test/b")]
    [InlineData("<https://example.test/x>", "https://example.test/x")]
    [InlineData("<b>bold</b> tag", "<b>bold</b> tag")]
    [InlineData("- one\n- two", "- one\n- two")]
    [InlineData("1. first\n2. second", "1. first\n2. second")]
    [InlineData("1) paren", "1. paren")]
    [InlineData("* star\n+ plus", "- star\n- plus")]
    [InlineData("- item one\n  continued\n- item two", "- item one continued\n- item two")]
    [InlineData("a soft\nwrap", "a soft wrap")]
    [InlineData("para one\n\n\npara two", "para one\n\npara two")]
    [InlineData("```\nline 1\n  line 2\n```", "    line 1\n      line 2")]
    [InlineData("Before\n```json\n{}\n```\nAfter", "Before\n\n    {}\n\nAfter")]
    [InlineData("~~~\ncode\n~~~", "    code")]
    [InlineData("```\nunclosed", "    unclosed")]
    public void Markdown_becomes_plain_text_with_its_structure_kept(string markdown, string expected)
    {
        Assert.Equal(expected, MarkdownText.ToPlain(markdown));
    }
}
