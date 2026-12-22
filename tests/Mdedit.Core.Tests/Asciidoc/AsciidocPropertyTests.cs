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
            "footnote:f[", "footnote:f[]", "{counter:n}", "{n}", "{cpp}", "[subs=\"+quotes\"]", "[subs=\"attributes,macros\"]", "<.>", "<!--.-->",
            "[cols=a]", "20*|", "\n+\n", "l|", "term::", "|===\n",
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
            violations.AddRange(OutOfOrder(index, block));
            foreach (Cell cell in block.Runs.SelectMany(run => run.Cells))
            {
                if (LoneSurrogate(cell.Text))
                {
                    violations.Add($"block {index} has half a surrogate pair");
                }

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

        foreach (SourceRange range in Searched(document))
        {
            if (range.Start < 0 || range.Start >= range.End || range.End > text.Length)
            {
                violations.Add($"search range {range.Start}..{range.End}");
            }
        }

        return violations;
    }

    /// <summary>The ranges of searches for every shown character, pair of characters and three of them.</summary>
    private static IEnumerable<SourceRange> Searched(RenderDocument document) =>
        new[] { ".", "..", "..." }.SelectMany(pattern => RenderSearch.Find(document, SearchPattern.Create(new SearchQuery(pattern, false, false, true), out _)!).Matches);

    /// <summary>
    /// The offsets of the mapped cells of a run never decrease, and the starts of runs and rows lie in their block, in order.
    /// </summary>
    private static IEnumerable<string> OutOfOrder(int index, RenderBlock block)
    {
        int length = block.End - block.Start;
        foreach (Run run in block.Runs)
        {
            if (run.Start < 0 || run.Start > length)
            {
                yield return $"block {index} has a run that starts at {run.Start} of {length}";
            }

            int previous = 0;
            foreach (Cell cell in run.Cells.Where(cell => cell.IsMapped))
            {
                if (cell.Offset < previous)
                {
                    yield return $"block {index} goes back from {previous} to {cell.Offset} at '{cell.Text}'";
                }

                previous = cell.Offset;
            }
        }

        int row = 0;
        foreach (TableRowModel model in block.Table?.Rows ?? [])
        {
            if (model.Start < row || model.Start > length)
            {
                yield return $"block {index} has a row that starts at {model.Start} after {row} of {length}";
            }

            row = model.Start;
        }
    }

    private static bool LoneSurrogate(string text)
    {
        for (int index = 0; index < text.Length; index++)
        {
            if (char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                index++;
            }
            else if (char.IsSurrogate(text[index]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Inline text in which every range from a letter to a letter is copied.</summary>
    [Theory]
    [InlineData("a *bold _both_* and `code` text")]
    [InlineData("see footnote:[one two] and footnote:f[three] then footnote:f[] end")]
    [InlineData("say \"`curved words`\" and '`single`' marks")]
    [InlineData("go to http://example.com/x[the *page*] or link:a.html[here] now")]
    [InlineData("keep +as *written*+ and ##marked## and **un**constrained")]
    [InlineData("footnoteref:[g,old form] and kbd:[Ctrl] end")]
    public void A_copy_of_a_range_reads_back_as_its_text(string source)
    {
        RenderDocument doc = Parse(source);
        Run run = doc.Blocks[0].Runs[0];
        for (int first = 0; first < run.Cells.Length; first++)
        {
            for (int last = first; last < run.Cells.Length; last++)
            {
                // The cells of a footnote's text shown again stand at one offset, so a range cannot end among them.
                if (!IsLetter(run.Cells[first]) || !IsLetter(run.Cells[last]) || Shared(run.Cells[first]) || Shared(run.Cells[last]))
                {
                    continue;
                }

                int start = doc.Blocks[0].Start + run.Cells[first].Offset;
                int end = doc.Blocks[0].Start + run.Cells[last].Offset + 1;
                string selected = Words(string.Concat(run.Cells[first..(last + 1)].Select(cell => cell.Text)));
                string copy = AsciidocSyntax.Instance.CopySource(doc, start, end);
                string read = Words(string.Concat(Parse(copy).Blocks.SelectMany(block => block.Runs).SelectMany(r => r.Cells).Select(cell => cell.Text)));

                // A range over a footnote's second reference copies the reference, whose text is its definition's.
                Assert.True(read == selected || copy.Contains("footnote:f[]", StringComparison.Ordinal),
                    $"[{start},{end}) copied <{copy}> reads <{read}> for <{selected}>");
            }
        }

        static bool IsLetter(Cell cell) => cell.IsMapped && char.IsLetter(cell.Text[0]);

        bool Shared(Cell cell) => run.Cells.Count(other => other.Offset == cell.Offset) > 1;

        // Without the marks that a container adds again around a part of its text.
        static string Words(string text) => string.Concat(text.Where(c => c is not ('[' or ']' or '"' or '\'' or '\u201C' or '\u201D')));
    }

    /// <summary>
    /// Whether a mapped cell may stand at <paramref name="offset"/>: its own character; a space for a line break; a value at
    /// the brace of its reference; a decoded character at its ampersand; generated text at the first character of a cross
    /// reference, an image, an icon or a menu; the text of a footnote at the bracket of a reference to it; or the first
    /// included cell at its include line; or the number of a callout at its dot.
    /// </summary>
    /// <summary>Whether the source before a bracket is the name of a footnote macro.</summary>
    private static bool OfFootnote(ReadOnlySpan<char> before)
    {
        int start = before.Length;
        while (start > 0 && (char.IsLetterOrDigit(before[start - 1]) || before[start - 1] is '_' or '-' or ':'))
        {
            start--;
        }

        return before[start..].Contains("footnote", StringComparison.Ordinal);
    }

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
            || (source == '[' && OfFootnote(text.AsSpan(0, offset)))
            || (source == '.' && block.Kind == BlockKind.Code && char.IsAsciiDigit(cell.Text[0]))
            || block.Runs.Any(run => run.IncludeOffset == offset - block.Start)
            || (block.Kind == BlockKind.Code && rest.StartsWith("include::"));
    }
}
