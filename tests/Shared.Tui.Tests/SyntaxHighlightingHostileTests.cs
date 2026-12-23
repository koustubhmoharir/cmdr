using Terminal.Gui.Editor.Document;
using Terminal.Gui.Editor.Highlighting;

namespace Shared.Tui.Tests;

/// <summary>
/// The Markdown and AsciiDoc grammars on lines made to make their rules backtrack: the opening mark of a rule, then what the rule
/// takes in more than one way or looks far ahead for, repeated. A rule whose time grows with the cube of a line or faster cannot
/// highlight them within the limit.
/// </summary>
public sealed class SyntaxHighlightingHostileTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    // Each entry is the start of a line and what is repeated after it.
    private static readonly (string Start, string Unit)[] Asciidoc =
    [
        // The marks: after a letter and before a blank, unclosed, doubled, escaped.
        ("*a", "a** "), ("_a", "a__ "), ("`a", "a`` "), ("#a", "a## "), ("", "*a "), ("", "_a "), ("", "`a "), ("", "#a "), ("", "a* "),
        ("", "a_ "), ("", "a` "), ("", "a# "), ("", "**a "), ("", "__a "), ("", "``a "), ("", "##a "), ("", "*"), ("", "_"), ("", "`"),
        ("", "#"), ("*a", "a*a*x "), ("_a", "a_a_x "), ("`a", "a`a`x "), ("#a", "a#a#x "), ("**a", "* "), ("__a", "_ "), ("``a", "` "),
        ("##a", "# "), ("", "\\**a "), ("", "\\__a "), ("", "\\``a "), ("", "\\##a "), ("", "**a`"), ("", "*a`_"),
        // Macros, cross references, attribute references and addresses.
        ("", "image:a["), ("", "image:a "), ("image:", "a "), ("", "image:a[["), ("image:a[", "[] "), ("image:a[", "a"), ("", "xref:a["), ("", "link:a[["),
        ("", "mailto:a "), ("", "<<a"), ("<<a", "<"), ("", "<<a>"), ("", "{"), ("", "{a"), ("", "{set:"), ("{set:", "a"), ("", "{counter:a "),
        ("", "http://"), ("", "http://a["), ("", "(http://a"), ("", "(http://a["), ("http://a", "."), ("http://a[", "[] "), ("", "http://a.,"),
        ("", "["), ("", "[["), ("", "]["), ("[", "[] "),
        // What is bound to the start of a line.
        ("[", "a]  "), ("[", "] "), ("", " "), (" ", "- "), ("", "*. "), ("", "."), ("", ":"), (":", "a"), (":a", ": "), ("", "a:: "),
        ("a", ":"), ("", "a;; "), ("", "="), ("= ", "a "), ("include::", "a["), ("image::", "[] "), ("", "-"), ("", "|"), ("```", "a`"), ("", "/"),
    ];

    private static readonly (string Start, string Unit)[] Markdown =
    [
        // Runs of backticks with and without a partner.
        ("", "`"), ("", "`a "), ("", "a` ``b "), ("`", "a "), ("``", "a` "), ("", "\\`a "), ("", "` a ` "),
        // Links and images: unclosed and nested brackets and parentheses.
        ("", "["), ("", "!["), ("", "[a]("), ("", "![a]("), ("", "[a](()"), ("", "[[]"), ("", "[]["), ("[", "[] "), ("[a](", "() "), ("", "[a][b"),
        ("", "[a](b "), ("", "]("), ("", "[a]((x) "),
        // Emphasis: the mark after a letter and before a blank, unclosed, with code and other marks between.
        ("*a", "a** "), ("_a", "a__ "), ("", "*a "), ("", "_a "), ("", "a* "), ("", "a_ "), ("", "**a "), ("", "__a "), ("", "*"), ("", "_"),
        ("", "**a`"), ("", "**a `"), ("", "*a`"), ("", "_a`"), ("", "__a`"), ("", "*a **b"), ("", "*a**a**"), ("", "**a* "), ("", "_a_a"),
        ("**a", " `**a` "), ("*a", " `*a` "), ("__a", " `__a` "), ("_a", " `_a` "), ("*", "**a** "), ("_", "a_a "), ("*a ", "**b "),
        // What is bound to the start of a line.
        ("", " "), ("```", "a`"), ("~~~", "~"), ("", "#"), ("", ">"), ("    ", "- "), ("", "\t"),
    ];

    [Fact]
    public void AsciiDoc_highlights_every_hostile_line_in_time() => Check(SyntaxHighlighting.Asciidoc, Asciidoc);

    [Fact]
    public void Markdown_highlights_every_hostile_line_in_time() => Check(SyntaxHighlighting.Markdown, Markdown);

    private static void Check(IHighlightingDefinition definition, (string Start, string Unit)[] lines)
    {
        var slow = new List<string>();
        foreach ((string start, string unit) in lines)
        {
            foreach (int count in new[] { 200, 2000 })
            {
                int repeats = Math.Min(count, (SyntaxHighlighting.MaxLineLength - start.Length) / unit.Length);
                string line = start + string.Concat(Enumerable.Repeat(unit, repeats));
                // On a thread of its own, so that a rule that does not end fails the test and does not stop it.
                var thread = new Thread(() =>
                {
                    var document = new TextDocument(line);
                    using var highlighter = new DocumentHighlighter(document, definition);
                    highlighter.HighlightLine(1);
                })
                { IsBackground = true };
                thread.Start();
                bool done = thread.Join(Limit);
                if (!done)
                {
                    slow.Add($"'{start}' + '{unit}' x {count}");
                    break;
                }
            }
        }

        Assert.Empty(slow);
    }
}
