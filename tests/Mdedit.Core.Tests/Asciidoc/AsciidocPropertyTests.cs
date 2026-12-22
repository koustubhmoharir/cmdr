using System.Diagnostics;
using System.Globalization;
using System.Text;
using Mdedit.Core.Render;
using Shared.Core;
using static Mdedit.Core.Tests.Asciidoc.AdocDump;

namespace Mdedit.Core.Tests.Asciidoc;

/// <summary>
/// Properties that hold for every document: a mapped cell holds its source character (with the rules for attribute values,
/// character references, generated text and included lines), blocks are in order and do not overlap, no two blocks map one
/// offset, and nothing throws.
/// </summary>
public sealed class AsciidocPropertyTests
{
    private const string Sample = """
        = Title
        Ann Lee <ann@example.org>
        :name: value

        == Section *one* [[s1]]

        Text with {name}, {nbsp}, &amp; &#x41; +
        a break, a footnote:[note] and <<s1>> or <<_two>>.

        NOTE: admonition

        .Title
        [source,c#]
        ----
        int x; // <1>
        ----
        <1> callout

        * [x] done
        ** nested::
        +
        attached
        . one

        term:: description

        [cols="1,2",options="header"]
        |===
        |a |b
        2+|c \| d
        |===

        [quote, Ann]
        ____
        "`quoted`" image:p.png[alt] link:x.html[*text*]
        ____

        include::other.adoc[]

        == Two
        // comment
        """;

    /// <summary>Line breaks of every kind, characters of several units, NUL, a BOM and unclosed constructs.</summary>
    public static IEnumerable<object[]> NastyInputs() => new[]
    {
        new object[] { Sample },
        new object[] { Sample.ReplaceLineEndings("\r\n") },
        new object[] { Sample.ReplaceLineEndings("\r") },
        new object[] { "\uFEFF= T\r\n\r\n* a\rb\r\n+\n----\r\nx" },
        new object[] { "👨\u200D👩\u200D👧 *x* 👍🏽 e\u0301 *a*\u0301 b\n\n* ✨ item\n\n|===\n|中|e\u0301\n|===" },
        new object[] { "a\0b *\0*\n\n----\n\0\n----\n== \0\n<<\0>>" },
        new object[] { "*\u0301a* _\u200D_ `\u0301`" },
        new object[] { "\u0001 \u0002 \u0003 *x\u0001* {a\u0001}" },
        new object[] { "[\n]\n[[\n<<\n{\n}\n|===\n----\n====\n////\n++++\n--\n```\n" },
        new object[] { "::\n:: a\n;;\n. \n* \n<1>\n[x]\n.\n:\n::::\n=\n== \n" },
        new object[] { "image::[]\ninclude::[]\nfootnote:[]\nxref:[]\nlink:[]\n<<>>\n[[]]\n{counter:a} {counter:a} {set:a:1}" },
        new object[] { "[cols=\"0,,*,9*9\"]\n|===\n999999999999*|a\n.99999+|b\n|===\n[cols=\"-1\"]\n,===\n\"\n,===" },
        new object[] { "" },
        new object[] { "\n\n\n" },
        new object[] { ":::\n::::\n;;;\n:: ::\n::: x" },
    };

    [Theory]
    [MemberData(nameof(NastyInputs))]
    public void Nasty_inputs_keep_the_properties(string text) => Assert.Empty(Violations(Parse(text)));

    [Fact]
    public void Random_mixes_of_constructs_keep_the_properties()
    {
        string[] pieces =
        [
            "a", "b c", " ", " ", "\n", "\n", "\n\n", "\r\n", "*", "**", "_", "__", "`", "``", "#", "^", "~", "+", "++", "\\",
            "\"`", "`\"", "'`", "`'", "[", "]", "[[", "]]", "<<", ">>", ",", "{", "}", "{a}", ":a: 1", ":a!:", "= ", "== ", "=== ",
            "* ", "** ", "- ", ". ", ".. ", "1. ", "<1> ", "[ ] ", ":: ", "::", ";; ", "+\n", "----", "....", "====", "****", "____",
            "--", "```", "////", "++++", "|===", "!===", ",===", "|", "!", "2+|", ".2+|", "a|", "3*|", "\"", "[source,c]", "[cols=2]",
            "[%header]", "[quote,x]", "[verse]", "[NOTE]", "NOTE: ", ".T", "> ", "// c", "ifdef::a[]", "'''", "<<<", "include::x.adoc[]",
            "include::x.cs[]", "image::a.png[]", "image:", "link:", "xref:", "http://a.b", "a@b.cc", "footnote:[", "pass:[", "kbd:[",
            "stem:[", "((", "))", "[#x]", "&amp;", "&#1234;", "👍", "e\u0301", "\u200D", "\t", " +", "[discrete]", "[bibliography]",
        ];
        var random = new Random(20261222);
        var watch = Stopwatch.StartNew();
        var files = new Files();
        for (int round = 0; round < 1500 && watch.Elapsed < TimeSpan.FromSeconds(4); round++)
        {
            var text = new StringBuilder();
            for (int count = random.Next(1, 60); count > 0; count--)
            {
                text.Append(pieces[random.Next(pieces.Length)]);
            }

            string source = text.ToString();
            try
            {
                RenderDocument doc = Parse(source, round % 2 == 0 ? files : null);
                Assert.True(Violations(doc) is [], $"round {round}: {string.Join("; ", Violations(doc).Take(3))} in <{source}>");
                DocumentLayout.Build(doc, 1 + (round % 50), new LayoutCache());
                AsciidocSyntax.Instance.CopySource(doc, round % 7, round % 41);
                PlainTextCopy.Of(doc, 0, source.Length);
            }
            catch (Exception exception) when (exception is not Xunit.Sdk.XunitException)
            {
                Assert.Fail($"round {round}: {exception} in <{source}>");
            }
        }
    }

    private sealed class Files : IIncludeSource
    {
        public string? Read(string target) => "a\n\n  b\n";
    }

    /// <summary>Inputs that would be quadratic or worse, or overflow the stack, in a naive parser.</summary>
    public static IEnumerable<object[]> Pathological() =>
        new[]
        {
            "*a _b ", "**a __b `` ## ", "[", "]", "<<", "[[a", "[[a,", "footnote:[", "((a ", "{a", "{counter:a", "http://", "a@a.",
            "image:a", "+a ", "\\", "a::", "a:: b\n", "====\n", "----\n====\n", "[\n", "// c\n", "|a", "\"`", "xref:a[", "pass:[",
        }.Select(piece => new object[] { piece });

    [Theory]
    [MemberData(nameof(Pathological))]
    public void Repeated_markup_is_read_in_reasonable_time(string piece) =>
        Timed(string.Concat(Enumerable.Repeat(piece, 100_000 / piece.Length)));

    [Fact]
    public void Deeply_nested_blocks_and_lists_do_not_overflow()
    {
        Timed(string.Concat(Enumerable.Range(0, 100_000).Select(_ => "====\n")));
        Timed(new string('[', 100_000) + new string(']', 100_000));
        Timed(string.Concat(Enumerable.Range(1, 800).Select(depth => new string('*', depth) + " a\n")));
        Timed(string.Concat(Enumerable.Range(4, 2000).Select(length => new string('=', length) + "\n")));
        Timed(string.Concat(Enumerable.Range(0, 3000).Select(depth => "a" + new string(':', 2 + (depth % 3)) + "\n")));
    }

    [Fact]
    public void Tables_and_expansions_are_bounded()
    {
        Timed("|===\n" + string.Concat(Enumerable.Repeat("1000*|a\n", 10_000)) + "|===\n");
        Timed("[cols=\"1000*\"]\n|===\n" + string.Concat(Enumerable.Repeat("|a\n", 50_000)) + "|===\n");
        Timed("|===\n|a|b\n" + string.Concat(Enumerable.Repeat(".1000+|a\n", 20_000)) + "|===\n");
        Timed(":a: " + new string('a', 4000) + "\n:b: {a}{a}{a}\n\n" + string.Concat(Enumerable.Repeat("{b}", 30_000)));
        Timed("[[x]]\n== " + new string('t', 50_000) + "\n\n" + string.Concat(Enumerable.Repeat("<<x>> ", 20_000)));
        Timed(string.Concat(Enumerable.Repeat("== A\n\n", 20_000)));
    }

    private static void Timed(string text)
    {
        var watch = Stopwatch.StartNew();

        Parse(text);

        // Generous: a quadratic pass over these inputs takes far longer.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"{watch.Elapsed} for {text[..Math.Min(40, text.Length)]}");
    }

    private static List<string> Violations(RenderDocument document)
    {
        var violations = new List<string>();
        string text = document.Text;
        int previousStart = 0;
        int previousEnd = 0;
        var owners = new Dictionary<int, int>();
        for (int index = 0; index < document.Blocks.Length; index++)
        {
            RenderBlock block = document.Blocks[index];
            if (block.Start < previousStart || block.Start < previousEnd || block.End < block.Start || block.End > text.Length)
            {
                violations.Add($"block {index} {block.Start}..{block.End} after {previousStart}..{previousEnd}");
            }

            (previousStart, previousEnd) = (block.Start, block.End);
            foreach (Cell cell in block.Runs.SelectMany(run => run.Cells))
            {
                if (cell.Width != DisplayWidth.OfGrapheme(cell.Text.AsSpan()) || StringInfo.GetNextTextElementLength(cell.Text) != cell.Text.Length)
                {
                    violations.Add($"cell '{cell.Text}' is not one cluster of its width");
                }

                if (!cell.IsMapped)
                {
                    continue;
                }

                int offset = block.Start + cell.Offset;
                if (offset < 0 || offset >= text.Length)
                {
                    violations.Add($"cell '{cell.Text}' at {offset} is outside the source");
                    continue;
                }

                if (owners.TryGetValue(offset, out int owner) && owner != index)
                {
                    violations.Add($"offset {offset} is mapped by blocks {owner} and {index}");
                }

                owners[offset] = index;
                if (!Holds(document, block, cell, offset))
                {
                    violations.Add($"cell '{cell.Text}' at {offset} but the source has '{text[offset]}'");
                }
            }
        }

        return violations;
    }

    /// <summary>
    /// Whether a mapped cell may stand at <paramref name="offset"/>: its own character; a space for a line break; a value at
    /// the brace of its reference; a decoded character at its ampersand; generated text at the first character of a cross
    /// reference, an image, an icon, a footnote or a menu; or the first included cell at its include line.
    /// </summary>
    private static bool Holds(RenderDocument document, RenderBlock block, Cell cell, int offset)
    {
        string text = document.Text;
        char source = text[offset];
        // A space for white space in the source; a joiner after it is part of its cluster.
        if (cell.Text[0] == source || (cell.Text[0] == ' ' && source is '\r' or '\n' or '\t' or '\f' or '\v'))
        {
            return true;
        }

        ReadOnlySpan<char> rest = text.AsSpan(offset);
        return source is '{' or '&'
            || rest.StartsWith("<<")
            || rest.StartsWith("xref:")
            || rest.StartsWith("image:")
            || rest.StartsWith("icon:")
            || rest.StartsWith("footnote")
            || block.Runs.Any(run => run.IncludeOffset == offset - block.Start)
            || (block.Kind == BlockKind.Code && rest.StartsWith("include::"));
    }
}
