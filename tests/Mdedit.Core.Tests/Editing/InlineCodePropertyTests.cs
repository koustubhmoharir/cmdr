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
        "image:x[", "footnote:[", "((", "))", ":", ".", "-", "(", ")", "{", "}", "&", ";", "é", "日本",
    ];

    // The '^' marks are the places; those of a source are tried one at a time. All of them can hold code.
    private static readonly string[] Markdown =
    [
        "one ^ two^\n", "- item ^\n- other ^ end\n", "## Head ^\n\ntext^ here\n", "| h | i |\n|---|---|\n| x ^ | y |\n",
        "^start\n", "in^side wo^rd\n", "**bold**^ and ^*em* x\n", "*em ^ ph* **st^rong**\n", "`co` ^ then^ [t](u)\n",
        "x ^ *a* <b> [c] y\n", "| h | i |\n|---|---|\n|^ | a^b |\n",
    ];

    private static readonly string[] Asciidoc =
    [
        "one ^ two^\n", "* item ^\n* other ^ end\n", "== Head ^\n\ntext^ here\n", "|===\n| h | i\n\n| x ^ | y\n|===\n",
        "^start\n", "in^side wo^rd\n", "*bold*^ and ^_em_ x\n", "_em ^ ph_ *st^rong*\n", "`co` ^ then^ http://c.d[t]\n",
        "x ^ *a* #b# +c+ `d` y\n", "|===\n|^ |a^b\n|===\n", "a^b `c`^ d\n", "``co``^x and `e`^. f\n",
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
        " a", "a ", " a ", " ", "   ", "++++", "$$", "a$$b", "+a", "a+", "+", "]", "\\]", "a\\", "\\", "`", "``", "a```b", "pass:c[x]", "{empty}",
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
            refused.Add($"[{code}] at {at} of {marked.Replace("\n", "\\n", StringComparison.Ordinal)}");
            return;
        }

        string written = source[..edit.Start] + edit.Text + source[(edit.Start + edit.Length)..];
        bool holds = asciidoc ? SameShown(syntax, source, at, written, code) : SameHtml(source.Insert(at, Word), written, code);
        if (!holds)
        {
            failures.Add($"{code} in {marked} gave {written}");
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
                return before.Replace(word, Cells(code, around | InlineStyle.Code), StringComparison.Ordinal) == Show(after)
                    && Codes(after) == codes + 1;
            }
        }

        return false;
    }
}
