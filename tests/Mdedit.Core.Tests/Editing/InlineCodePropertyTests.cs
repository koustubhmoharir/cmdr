using System.Net;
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
        "a", "b", " ", "{name}", "*", "_", "<<", ">>", "http://a.b", "(C)", "->", "...", "`", "``", "+", "++", "\\", "[", "]", "#", "'",
        "&amp;", "C:\\dir", "|", "<", ">", "~",
    ];

    // The '^' marks are the places; those of a source are tried one at a time. The first of each list are ordinary places.
    private static readonly string[] Markdown =
    [
        "one ^ two^\n", "- item ^\n- other ^ end\n", "## Head ^\n\ntext^ here\n", "| h | i |\n|---|---|\n| x ^ | y |\n",
        "*em^ph* and `co` then^ [t](u)\n", "a^b `c`^d\n",
    ];

    private static readonly string[] Asciidoc =
    [
        "one ^ two^\n", "* item ^\n* other ^ end\n", "== Head ^\n\ntext^ here\n", "|===\n| h | i\n\n| x ^ | y\n|===\n",
        "_em^ph_ and `co` then^ http://c.d[t]\n", "a^b `c`^d\n",
    ];

    [Theory]
    [InlineData(false, 1500)]
    [InlineData(true, 1500)]
    public void A_written_code_shows_its_text_and_changes_nothing_else(bool asciidoc, int rounds)
    {
        IDocumentSyntax syntax = asciidoc ? AsciidocSyntax.Instance : MarkdownSyntax.Instance;
        string[] sources = asciidoc ? Asciidoc : Markdown;
        var random = new Random(20261222);
        int ordinary = 0;
        int refused = 0;
        var failures = new List<string>();
        for (int round = 0; round < rounds; round++)
        {
            string code = string.Concat(Enumerable.Range(0, random.Next(1, 4)).Select(_ => Pieces[random.Next(Pieces.Length)]));
            int which = random.Next(sources.Length);
            string marked = sources[which];
            int[] marks = Enumerable.Range(0, marked.Length).Where(i => marked[i] == '^').ToArray();
            int chosen = random.Next(marks.Length);
            int at = marks[chosen] - chosen;
            string source = marked.Replace("^", string.Empty, StringComparison.Ordinal);

            // Ordinary: between blanks or at a line's end in the first four sources, and no pipe where a table would read it.
            bool usual = which < 4 && !(which == 3 && code.Contains('|'));
            ordinary += usual ? 1 : 0;
            ViewEditResult result = InlineCode.Replace(syntax, syntax.Parse(source), at, at, code);
            if (result is not ViewEditResult.Replacement edit)
            {
                refused += usual ? 1 : 0;
                continue;
            }

            string written = source[..edit.Start] + edit.Text + source[(edit.Start + edit.Length)..];
            string plain = source.Insert(at, Word);
            bool holds = asciidoc ? SameShown(syntax, plain, written, code) : SameHtml(plain, written, code);
            if (!holds)
            {
                failures.Add($"{code} in {marked} gave {written}");
            }
        }

        Assert.True(failures.Count == 0, string.Join('\n', failures.Take(20)));
        Assert.True(refused * 20 < ordinary, $"{refused} of {ordinary} ordinary places refused");
    }

    private static bool SameHtml(string plain, string written, string code)
    {
        // A heading's identifier follows its text, so identifiers are left out.
        static string Html(string text) => Regex.Replace(Markdig.Markdown.ToHtml(text, MdPipeline.Pipeline), " id=\"[^\"]*\"", string.Empty);

        string expected = Html(plain).Replace(Word, "<code>" + WebUtility.HtmlEncode(code).Replace("&#39;", "'", StringComparison.Ordinal) + "</code>", StringComparison.Ordinal);
        return Html(written) == expected;
    }

    // Each block as its kind, containers and shown characters with their styles; the wanted code, or the word, as one mark.
    private static bool SameShown(IDocumentSyntax syntax, string plain, string written, string code)
    {
        static string Show(RenderDocument doc) => string.Join('\n', doc.Blocks.Select(block =>
        {
            var text = new StringBuilder($"{block.Kind} {block.HeadingLevel} {string.Join(',', block.Containers.Select(c => c.Kind))}:");
            foreach (Cell cell in block.Runs.SelectMany(run => run.Cells))
            {
                text.Append(cell.Text).Append((int)cell.Style.Inline).Append(';');
            }

            return text.ToString();
        }));

        static string Cells(string value, InlineStyle style) => string.Concat(value.Select(c => $"{c}{(int)style};"));

        string before = Show(syntax.Parse(plain));
        string after = Show(syntax.Parse(written));

        // The word takes the style around it; the code adds the code style to that.
        foreach (InlineStyle around in new[] { InlineStyle.None, InlineStyle.Emphasis, InlineStyle.Strong })
        {
            string word = Cells(Word, around);
            if (before.Contains(word, StringComparison.Ordinal))
            {
                return before.Replace(word, Cells(code, around | InlineStyle.Code), StringComparison.Ordinal) == after
                    && Codes(syntax.Parse(written)) == Codes(syntax.Parse(plain)) + 1;
            }
        }

        return false;

        static int Codes(RenderDocument doc) => doc.Blocks.Sum(block => block.InlineSpans.Count(span => span.Kind == InlineSpanKind.Code));
    }
}
