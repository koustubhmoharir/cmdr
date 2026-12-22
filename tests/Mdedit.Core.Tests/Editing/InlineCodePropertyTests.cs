using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Mdedit.Core.Tests.Editing;

/// <summary>
/// Random texts written at random places. A result either is a refusal, or reads back as exactly one more code showing the text, with all
/// else as before. The check does not use the production verifier: it compares the new document with the source that has a plain word at the
/// place, for Markdown in the HTML that Markdig writes, and for AsciiDoc in the shown characters of the blocks.
/// </summary>
public sealed class InlineCodePropertyTests
{
    private const string Word = "QZQ";

    private static readonly string[] Pieces =
    [
        "a", "b", " ", "   ", "{name}", "{empty}", "*", "_", "<<", ">>", "http://a.b", "a@b.co", "(C)", "->", "=>", "--", "...", "`", "``", "```",
        "+", "++", "++++", "$", "$$", "\\", "\\]", "[", "]", "#", "'", "\"", "&amp;", "&#43;", "C:\\dir", "|", "<", ">", "~", "^", "pass:c[x]",
        "image:x[", "footnote:[", "((", "))", ":", ".", "-", "(", ")", "{", "}", "&", ";", "é", "日本", "\t", "stem:[x]", "latexmath:[", "asciimath:q[y]",
        "kbd:[x]", "btn:[OK]", "menu:a[b]", "\"a > b\"", "icon:a[]", "image:a.png[]", "footnote:[y]", "((z))", "(((z)))", "indexterm:[z]", "anchor:i[]", "[[i]]",
        "<<i>>", "xref:i[]", "link:u[t]", "mailto:a@b.co[t]", "https://a.bc/d", "pass:[x]",
    ];

    // The '^' marks are the places; those of a source are tried one at a time. All of them can hold code.
    private static readonly string[] Markdown =
    [
        "one ^ two^\n", "- item ^\n- other ^ end\n", "## Head ^\n\ntext^ here\n", "| h | i |\n|---|---|\n| x ^ | y |\n",
        "^start\n", "in^side wo^rd\n", "**bold**^ and ^*em* x\n", "*em ^ ph* **st^rong**\n", "`co` ^ then^ [t](u)\n",
        "x ^ *a* <b> [c] y\n", "| h | i |\n|---|---|\n|^ | a^b |\n",
        "one\n^", "- item\n^", "> quote\n^\n\ntwo^\n", "one\r\n^\r\n\r\ntwo^\r\n", "`a ``b ^", "```x ``y `z ^ w\n", "a\tb ^\tc^\n",
    ];

    private static readonly string[] Asciidoc =
    [
        "one ^ two^\n", "* item ^\n* other ^ end\n", "== Head ^\n\ntext^ here\n", "|===\n| h | i\n\n| x ^ | y\n|===\n",
        "^start\n", "in^side wo^rd\n", "*bold*^ and ^_em_ x\n", "_em ^ ph_ *st^rong*\n", "`co` ^ then^ http://c.d[t]\n",
        "x ^ *a* #b# +c+ `d` y\n", "|===\n|^ |a^b\n|===\n", "a^b `c`^ d\n", "``co``^x and `e`^. f\n",
        "one\n^", "* item\n^", "> quote\n^\n\ntwo^\n", "one\r\n^\r\n\r\ntwo^\r\n", ":experimental:\n\none ^ two^\n", "a\tb ^\tc^\n", "`a ^ b\n",
    ];

    [Theory]
    [InlineData(false, 3000)]
    [InlineData(true, 3000)]
    public void A_written_code_shows_its_text_and_changes_nothing_else(bool asciidoc, int rounds)
    {
        IDocumentSyntax syntax = asciidoc ? AsciidocSyntax.Instance : MarkdownSyntax.Instance;
        var refused = new List<string>();
        var failures = new List<string>();
        foreach ((string code, string marked, int at) in Cases(asciidoc, rounds))
        {
            Check(syntax, asciidoc, code, marked, at, refused, failures);
        }

        Assert.True(failures.Count == 0, $"{failures.Count}:\n" + string.Join('\n', failures.Take(20)));
        Assert.True(refused.Count == 0, $"{refused.Count} refused:\n" + string.Join('\n', refused));
    }

    // Texts that each need care, in every place.
    private static readonly string[] Named =
    [
        " a", "a ", " a ", " ", "   ", "\t", "a\tb", "\ta\t", "stem:[x]", "latexmath:[x]", "asciimath:[x]", "++++", "$$", "a$$b", "+a", "a+", "+", "]", "\\]", "a\\", "\\", "`", "``", "a```b", "pass:c[x]", "{empty}",
        "&#43;", "é 日本",
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_text_that_needs_care_is_written_in_every_place(bool asciidoc)
    {
        IDocumentSyntax syntax = asciidoc ? AsciidocSyntax.Instance : MarkdownSyntax.Instance;
        var refused = new List<string>();
        var failures = new List<string>();
        foreach (string marked in asciidoc ? Asciidoc : Markdown)
        {
            int[] marks = Enumerable.Range(0, marked.Length).Where(i => marked[i] == '^').ToArray();
            foreach (string code in Named)
            {
                for (int place = 0; place < marks.Length; place++)
                {
                    Check(syntax, asciidoc, code, marked, marks[place] - place, refused, failures);
                }
            }
        }

        Assert.True(failures.Count == 0, $"{failures.Count}:\n" + string.Join('\n', failures.Take(20)));
        Assert.True(refused.Count == 0, $"{refused.Count} refused:\n" + string.Join('\n', refused));
    }

    private static void Check(IDocumentSyntax syntax, bool asciidoc, string code, string marked, int at, List<string> refused, List<string> failures)
    {
        string source = marked.Replace("^", string.Empty, StringComparison.Ordinal);
        ViewEditResult result = InlineCode.Replace(syntax, syntax.Parse(source), at, at, code);
        if (result is not ViewEditResult.Replacement edit)
        {
            // The view reads a tab at the start of a code that needs a padding blank as that blank (Render/Alignment.cs).
            if (asciidoc || !(ClosesAnEarlierRun(source[..at], code) || (code.StartsWith('\t') && code.EndsWith('`'))))
            {
                refused.Add($"[{code}] at {at} of {marked.Replace("\n", "\\n", StringComparison.Ordinal)}");
            }

            return;
        }

        string written = source[..edit.Start] + edit.Text + source[(edit.Start + edit.Length)..];
        bool holds = asciidoc ? SameShown(syntax, source, at, written, code) : SameHtml(source.Insert(at, Word), written, code);

        // A blank shows for a tab: the source is to hold the tab, as it is or as a reference.
        holds &= Count(written, "\t") + Count(written, "&#09;") == Count(source, "\t") + Count(code, "\t");
        if (!holds)
        {
            failures.Add($"{code} in {marked} gave {written}");
        }
    }

    // CommonMark reads from the left: a run of backticks without a partner before the place takes the first run of its length that
    // follows, also one inside a new code, whatever the fence. Such a text cannot be a code there.
    private static bool ClosesAnEarlierRun(string before, string code)
    {
        static HashSet<int> Lengths(string text) => Regex.Matches(text, "`+").Select(match => match.Length).ToHashSet();

        List<int> open = Regex.Matches(before, "`+").Select(match => match.Length).ToList();
        for (int index = 0; index < open.Count;)
        {
            int close = open.IndexOf(open[index], index + 1);
            if (close < 0)
            {
                index++;
            }
            else
            {
                open.RemoveRange(index, close - index + 1);
            }
        }

        return Lengths(code).Overlaps(open);
    }

    private static int Count(string text, string part) => (text.Length - text.Replace(part, string.Empty, StringComparison.Ordinal).Length) / part.Length;

    // Sources with what a caret can be in the middle of: attribute lists, marks without a partner, empty lines and tabs.
    private static readonly string[] Awkward =
    [
        "[#foo]`abc` and [.r]*b* [#g]``c``d\r\n", "x [#f.o]#m# [role=\"a b\"]_e_ `+p+`\n", "a ` b `` c ``` d\n\n`e\n", "a\n\nb\n\n\n- c\n\n> d\n",
        "a\tb `c\td` e\t\n", "[[i]]text <<i>> ((t)) kbd:[x]\n", "|===\n| [#a]`b` | c\n|===\n",
    ];

    [Theory]
    [InlineData(false, 1500)]
    [InlineData(true, 1500)]
    public void A_code_at_any_caret_of_the_source_loses_nothing(bool asciidoc, int rounds)
    {
        IDocumentSyntax syntax = asciidoc ? AsciidocSyntax.Instance : MarkdownSyntax.Instance;
        static string Shown(RenderDocument doc) => string.Concat(doc.Blocks.SelectMany(block => block.Runs).SelectMany(run => run.Cells)
            .Where(cell => cell.IsMapped && !string.IsNullOrWhiteSpace(cell.Text)).Select(cell => cell.Text));
        var random = new Random(20261223);
        for (int round = 0; round < rounds; round++)
        {
            string source = Awkward[random.Next(Awkward.Length)];
            int caret = random.Next(source.Length + 1);
            RenderDocument doc = syntax.Parse(source);
            InlineCodeSpan? found = InlineCode.At(doc, caret, inView: false);
            string at = $"at {caret} of {source}";
            if (found is not null)
            {
                // The caret is inside the marks that the found range starts and ends with.
                Assert.True(source[found.Start] == '`' && found.Start < caret && caret < found.End, at);
                continue;
            }

            string code = string.Concat(Enumerable.Range(0, random.Next(1, 3)).Select(_ => Pieces[random.Next(Pieces.Length)]));
            if (InlineCode.Replace(syntax, doc, caret, caret, code) is not ViewEditResult.Replacement edit)
            {
                continue;
            }

            Assert.Equal(0, edit.Length);
            RenderDocument after = syntax.Parse(source.Insert(edit.Start, edit.Text));
            string added = string.Concat(code.Where(c => !char.IsWhiteSpace(c)));
            string was = Shown(doc);
            string now = Shown(after);

            // GFM and a plain line alike: what was shown is still shown, around the new text.
            Assert.True(
                now.Length == was.Length + added.Length && Enumerable.Range(0, was.Length + 1).Any(i => now == was.Insert(i, added)),
                $"{code} {at}: {was} became {now}");
            foreach (InlineSpan span in doc.Blocks.SelectMany(block => block.InlineSpans).Where(span => span.Opener.StartsWith('[')))
            {
                Assert.Contains(after.Blocks.SelectMany(block => block.InlineSpans), other => other.Opener == span.Opener && other.Closer == span.Closer);
            }
        }
    }

    // Things that Asciidoctor changes between plain backticks although this parser shows them as written.
    [Theory]
    [InlineData("{a}")]
    [InlineData("{set:a:b}")]
    [InlineData("{counter2:a}")]
    [InlineData("(C)")]
    [InlineData("a--b")]
    [InlineData("...")]
    [InlineData("->")]
    [InlineData("<=")]
    [InlineData("a's")]
    [InlineData("`'")]
    [InlineData("^a^")]
    [InlineData("~a~")]
    [InlineData("a@b.co")]
    [InlineData("&amp;")]
    [InlineData("&#43;")]
    [InlineData("\"a > b\"")]
    [InlineData("stem:[x]")]
    [InlineData("latexmath:[x]")]
    [InlineData("asciimath:[x]")]
    [InlineData("stem:q[x]")]
    [InlineData("latexmath:quotes,macros[x]")]
    public void A_text_that_asciidoctor_would_change_is_never_written_in_plain_backticks(string part)
    {
        var random = new Random(20261223);
        for (int round = 0; round < 200; round++)
        {
            string code = Pieces[random.Next(Pieces.Length)] + " " + part + " " + Pieces[random.Next(Pieces.Length)];
            Assert.DoesNotContain(AsciidocSyntax.Instance.InlineCodeForms(code, false, string.Empty), form => form.Content == code);
        }
    }

    private static IEnumerable<(string Code, string Marked, int At)> Cases(bool asciidoc, int rounds)
    {
        string[] sources = asciidoc ? Asciidoc : Markdown;
        var random = new Random(20261222);
        for (int round = 0; round < rounds; round++)
        {
            string code = string.Concat(Enumerable.Range(0, random.Next(1, 4)).Select(_ => Pieces[random.Next(Pieces.Length)]));
            string marked = sources[random.Next(sources.Length)];
            int[] marks = Enumerable.Range(0, marked.Length).Where(i => marked[i] == '^').ToArray();
            int chosen = random.Next(marks.Length);
            yield return (code, marked, marks[chosen] - chosen);
        }
    }

    private static bool SameHtml(string plain, string written, string code)
    {
        // A heading's identifier follows its text, so identifiers are left out.
        static string Html(string text) => Regex.Replace(Markdig.Markdown.ToHtml(text, MdPipeline.Pipeline), " id=\"[^\"]*\"", string.Empty);

        string inner = code.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        string expected = Html(plain).Replace(Word, $"<code>{inner}</code>", StringComparison.Ordinal);
        string actual = Html(written);
        if (plain.StartsWith('|'))
        {
            // GFM takes the backslash of "\|" out of a code span in a table cell; Markdig's HTML keeps it.
            actual = Regex.Replace(actual, "<code>.*?</code>", match => match.Value.Replace(@"\|", "|", StringComparison.Ordinal));
        }

        return actual == expected;
    }

    // Each block as its kind, containers and shown characters with their styles, compared with the source that has a code of a plain word
    // at the place. Where the marks of that code would run into a code beside them, an empty attribute keeps the two apart.
    private static bool SameShown(IDocumentSyntax syntax, string source, int at, string written, string code)
    {
        static string Show(RenderDocument doc) => string.Join('\n', doc.Blocks.Select(block =>
        {
            var text = new StringBuilder($"{block.Kind} {block.HeadingLevel} {string.Join(',', block.Containers.Select(c => c.Kind))}:");
            foreach (Cell cell in block.Runs.SelectMany(run => run.Cells))
            {
                text.Append(cell.Text).Append('~').Append((int)cell.Style.Inline).Append(';');
            }

            return text.ToString();
        }));

        static string Cells(string value, InlineStyle style)
        {
            var text = new StringBuilder();
            TextElementEnumerator elements = StringInfo.GetTextElementEnumerator(value);
            while (elements.MoveNext())
            {
                text.Append(elements.GetTextElement()).Append('~').Append((int)style).Append(';');
            }

            return text.ToString();
        }

        static int Codes(RenderDocument doc) => doc.Blocks.Sum(block => block.InlineSpans.Count(span => span.Kind == InlineSpanKind.Code));

        int codes = Codes(syntax.Parse(source));
        RenderDocument reference = syntax.Parse(source.Insert(at, $"``{Word}``"));
        if (Codes(reference) != codes + 1)
        {
            reference = syntax.Parse(source.Insert(at, $"{{empty}}``{Word}``"));
        }

        RenderDocument after = syntax.Parse(written);
        string before = Show(reference);
        foreach (InlineStyle around in new[] { InlineStyle.None, InlineStyle.Emphasis, InlineStyle.Strong })
        {
            string word = Cells(Word, around | InlineStyle.Code);
            if (before.Contains(word, StringComparison.Ordinal))
            {
                return before.Replace(word, Cells(code.Replace('\t', ' '), around | InlineStyle.Code), StringComparison.Ordinal) == Show(after)
                    && Codes(after) == codes + 1;
            }
        }

        return false;
    }
}
