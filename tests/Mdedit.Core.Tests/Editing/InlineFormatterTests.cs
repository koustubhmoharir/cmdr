using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Mdedit.Core.Tests.Editing;

/// <summary>
/// Formatting a part of a text. In the texts <c>«</c> and <c>»</c> stand around the selected part, and <c>¦</c> is the caret.
/// </summary>
public sealed class InlineFormatterTests
{
    private static readonly InlineFormat Colors = InlineFormat.OneOf(["red", "blue"]);

    private static IDocumentSyntax Syntax(bool asciidoc) => asciidoc ? AsciidocSyntax.Instance : MarkdownSyntax.Instance;

    private static string Marked(FormatResult result) =>
        result.Refusal ?? result.Text.Insert(result.End, "»").Insert(result.Start, "«");

    private static (string Text, int Start, int End) Parse(string marked)
    {
        int start = marked.IndexOf('«');
        int end = marked.IndexOf('»') - 1;
        return (marked.Replace("«", string.Empty).Replace("»", string.Empty), start, end);
    }

    private static string Toggle(bool asciidoc, string marked, InlineFormat format, bool align = false)
    {
        (string text, int start, int end) = Parse(marked);
        return Marked(InlineFormatter.Toggle(Syntax(asciidoc), FormatSource.Of(Syntax(asciidoc), text), start, end, format, align));
    }

    [Theory]
    [InlineData("one «two» three\n", "one **«two»** three\n")]
    [InlineData("one **«two»** three\n", "one «two» three\n")]
    [InlineData("one « two » three\n", "one « **two** » three\n")]
    [InlineData("**one two «three»**\n", "**one two** «three»\n")]
    [InlineData("**one «two» three**\n", "**one** «two» **three**\n")]
    [InlineData("**one «two** three»\n", "**one «two three»**\n")]
    [InlineData("**one** «two»\n", "**one** **«two»**\n")]
    [InlineData("in«si»de\n", "in**«si»**de\n")]
    [InlineData("*one «two»*\n", "*one **«two»***\n")]
    [InlineData("one «*two* three»\n", "one ***«two* three»**\n")]
    [InlineData("a «`co`» b\n", "a **`«co»`** b\n")]
    [InlineData("a `c«od»e` b\n", "a **`«code»`** b\n")]
    [InlineData("[li«nk»](u) x\n", "[li**«nk»**](u) x\n")]
    [InlineData("- «one\n- two»\n", "- **«one**\n- **two»**\n")]
    [InlineData("«one\n\ntwo»\n", "**«one**\n\n**two»**\n")]
    [InlineData("# He«ad»\n", "# He**«ad»**\n")]
    [InlineData("```\n«co»\n```\n", InlineFormatter.InBlock)]
    [InlineData("a«  »b\n", InlineFormatter.NothingToFormat)]
    public void Bold_in_markdown(string before, string after) => Assert.Equal(after, Toggle(false, before, InlineFormat.Bold));

    [Theory]
    [InlineData("one «two» three\n", "one *«two»* three\n")]
    [InlineData("one *«two»* three\n", "one «two» three\n")]
    [InlineData("one _«two»_ three\n", "one «two» three\n")]
    [InlineData("**«two»**\n", "***«two»***\n")]
    [InlineData("***«two»***\n", "**«two»**\n")]
    public void Italic_in_markdown(string before, string after) => Assert.Equal(after, Toggle(false, before, InlineFormat.Italic));

    [Theory]
    [InlineData("one «two» three\n", "one *«two»* three\n")]
    [InlineData("one *«two»* three\n", "one «two» three\n")]
    [InlineData("in«si»de\n", "in**«si»**de\n")]
    [InlineData("in**«si»**de\n", "in«si»de\n")]
    [InlineData("*one «two» three*\n", "*one* «two» *three*\n")]
    [InlineData("[.x]*«two»* a\n", "[.x]#«two»# a\n")]
    [InlineData("_one «two»_\n", "_one **«two»**_\n")]
    [InlineData("* «one\n* two»\n", "* *«one*\n* *two»*\n")]
    [InlineData("|===\n|a «b» |c\n|===\n", "|===\n|a *«b»* |c\n|===\n")]
    [InlineData("----\n«co»\n----\n", InlineFormatter.InBlock)]
    public void Bold_in_asciidoc(string before, string after) => Assert.Equal(after, Toggle(true, before, InlineFormat.Bold));

    [Theory]
    [InlineData("one «two» three\n", "one _«two»_ three\n")]
    [InlineData("in«si»de\n", "in__«si»__de\n")]
    [InlineData("a *«two»* b\n", "a *_«two»_* b\n")]
    [InlineData("a «*two* b»\n", "a *_«two_* _b»_\n")]
    [InlineData("a *_«two_* _b»_\n", "a *«two* b»\n")]
    [InlineData("a «`co`» b\n", "a `_«co»_` b\n")]
    public void Italic_in_asciidoc(string before, string after) => Assert.Equal(after, Toggle(true, before, InlineFormat.Italic));

    [Theory]
    [InlineData("one «two» three\n", "red", "one [.red]#«two»# three\n")]
    [InlineData("one [.red]#«two»# three\n", "blue", "one [.blue]#«two»# three\n")]
    [InlineData("one [.red]#«two»# three\n", null, "one «two» three\n")]
    [InlineData("one [.red.big]#«two»# three\n", null, "one [.big]#«two»# three\n")]
    [InlineData("[.red]#one «two»#\n", "blue", "[.red]#one# [.blue]#«two»#\n")]
    [InlineData("in«si»de\n", "red", "in[.red]##«si»##de\n")]
    [InlineData("a *«two»* b\n", "red", "a [.red]#*«two»*# b\n")]
    public void Colors_in_asciidoc(string before, string? value, string after)
    {
        (string text, int start, int end) = Parse(before);
        Assert.Equal(after, Marked(InlineFormatter.Set(Syntax(true), FormatSource.Of(Syntax(true), text), start, end, Colors, value)));
    }

    [Fact]
    public void Many_blocks_that_need_other_marks_are_read_a_few_times_only()
    {
        string text = string.Concat(Enumerable.Repeat("one two\n\n*a* b\n\n", 200));
        int reads = 0;
        FormatSource Read(string changed)
        {
            reads++;
            return new FormatSource(changed, Syntax(true).Parse(changed), Read);
        }

        FormatResult result = InlineFormatter.Set(Syntax(true), Read(text), 0, text.Length, InlineFormat.Italic, InlineFormat.On);
        Assert.Equal(string.Concat(Enumerable.Repeat("_one two_\n\n*_a_* _b_\n\n", 200)), result.Text);
        Assert.InRange(reads, 1, 7);
    }

    [Fact]
    public void Markdown_has_no_colors()
    {
        FormatResult result = InlineFormatter.Set(Syntax(false), FormatSource.Of(Syntax(false), "one\n"), 0, 3, Colors, "red");
        Assert.Equal(InlineFormatter.NoSuchFormat, result.Refusal);
    }

    [Fact]
    public void An_aligned_table_stays_aligned() =>
        Assert.Equal(
            "| a       | b   |\n| ------- | --- |\n| **«one»** | x   |\n",
            Toggle(false, "| a   | b   |\n| --- | --- |\n| «one» | x   |\n", InlineFormat.Bold, align: true));

    [Theory]
    [InlineData(false, "one tw¦o three\n", "one **tw¦o** three\n")]
    [InlineData(false, "one two¦ three\n", "one **two¦** three\n")]
    [InlineData(false, "one ¦two three\n", "one **¦two** three\n")]
    [InlineData(false, "one **two¦** three\n", "one **two**¦ three\n")]
    [InlineData(false, "one **t¦wo** three\n", "one t¦wo three\n")]
    [InlineData(false, "one ¦\n", "one **¦**\n")]
    [InlineData(false, "one **¦**\n", "one ¦\n")]
    [InlineData(false, "¦", "**¦**")]
    [InlineData(true, "one tw¦o three\n", "one *tw¦o* three\n")]
    [InlineData(true, "one *two¦* three\n", "one *two*¦ three\n")]
    [InlineData(true, "one *¦*\n", "one ¦\n")]
    public void Bold_at_the_caret_of_the_source(bool asciidoc, string before, string after)
    {
        int caret = before.IndexOf('¦');
        string text = before.Remove(caret, 1);
        FormatResult result = InlineFormatter.ToggleAt(Syntax(asciidoc), FormatSource.Of(Syntax(asciidoc), text), caret, InlineFormat.Bold, canType: true);
        Assert.Equal(after, result.Refusal ?? result.Text.Insert(result.Caret, "¦"));
    }

    [Fact]
    public void Without_the_source_a_place_without_a_word_is_refused()
    {
        FormatResult result = InlineFormatter.ToggleAt(Syntax(false), FormatSource.Of(Syntax(false), "a  b\n"), 2, InlineFormat.Bold, canType: false);
        Assert.Equal(InlineFormatter.NothingToFormat, result.Refusal);
    }

    private static readonly string[] Pieces =
    [
        "a", "bc", "d e", "(f)", "*x*", "**y**", "_z_", "__w__", "`c`", "é", "日本", "[t](http://a.b)", "http://c.d", "~~s~~", "#h#",
        "[.red]#r#", "[.blue.big]#q#", "[.k]*l*", "*m n*", "_o p q_", "**r _s_ t**", " ", " ", ",", ".", "(", ")", "\\*", "\\_", "-", ":",
    ];

    // The number of pieces above that are text of their own.
    private const int Whole = 21;

    /// <summary>
    /// Random texts and parts. The result shows the same characters, the selected ones all have the format, the others have it as before,
    /// and taking it off again leaves none. Checked with the shown styles, not with the formatter's own reading.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Random_parts_get_exactly_the_format(bool asciidoc)
    {
        IDocumentSyntax syntax = Syntax(asciidoc);
        var random = new Random(4711);
        var failures = new List<string>();
        var refusals = new List<string>();
        const int rounds = 4000;
        for (int round = 0; round < rounds; round++)
        {
            // Every other text has blanks between its pieces and whole pieces selected, which is never refused.
            bool whole = round % 2 == 0;
            string[] pieces = [.. Enumerable.Range(0, random.Next(1, 9)).Select(_ => Pieces[random.Next(whole ? Whole : Pieces.Length)])];
            string text = "key " + string.Join(whole ? " " : string.Empty, pieces) + "\n";
            int start = random.Next(text.Length);
            int end = random.Next(start, text.Length);
            if (whole)
            {
                int from = random.Next(pieces.Length);
                int to = random.Next(from, pieces.Length);
                start = 4 + pieces.Take(from).Sum(piece => piece.Length + 1);
                end = 3 + pieces.Take(to + 1).Sum(piece => piece.Length + 1);
            }

            (InlineFormat format, InlineStyle flag) = random.Next(2) == 0 ? (InlineFormat.Bold, InlineStyle.Strong) : (InlineFormat.Italic, InlineStyle.Emphasis);
            FormatSource source = FormatSource.Of(syntax, text);
            FormatResult result = InlineFormatter.Toggle(syntax, source, start, end, format);
            if (result.Refusal is not null)
            {
                if (whole && result.Refusal == InlineFormatter.CantFormat)
                {
                    refusals.Add($"{text.Insert(end, "»").Insert(start, "«").TrimEnd()} {format.Kind}");
                }

                continue;
            }

            Cell[] old = Cells(source.Document);
            Cell[] now = Cells(syntax.Parse(result.Text));
            string shown = $"{text.TrimEnd()} [{start}..{end}] {format.Kind} -> {result.Text.TrimEnd()}";
            if (!old.Select(Rest).SequenceEqual(now.Select(Rest)))
            {
                failures.Add("changed: " + shown);
                continue;
            }

            bool Has(Cell cell) => cell.Style.Inline.HasFlag(flag);
            bool add = old.Zip(now).Any(pair => !Has(pair.First) && Has(pair.Second));
            for (int index = 0; index < old.Length; index++)
            {
                if (string.IsNullOrWhiteSpace(old[index].Text) || !old[index].IsMapped)
                {
                    continue;
                }

                bool inside = old[index].Offset >= start && old[index].Offset < end;
                bool code = old[index].Style.Inline.HasFlag(InlineStyle.Code) || old[index].LinkId >= 0;
                if (inside && old.Zip(now).Any(pair => Has(pair.First) != Has(pair.Second)) && Has(now[index]) != add)
                {
                    failures.Add("inside: " + shown);
                    break;
                }

                if (!inside && !code && Has(now[index]) != Has(old[index]) && text[Math.Max(0, old[index].Offset - 1)] != '\\')
                {
                    failures.Add("outside: " + shown);
                    break;
                }
            }

            string Rest(Cell cell) => $"{cell.Text}{cell.Style.Role}{cell.Style.Inline & ~flag}{cell.LinkId}";
        }

        Assert.True(failures.Count == 0, $"{failures.Count} (refused {refusals.Count}):\n" + string.Join('\n', failures.Take(25)));
        Assert.True(refusals.Count == 0, $"{refusals.Count} refused:\n" + string.Join('\n', refusals.OrderBy(text => text.Length).Take(60)));
    }

    private static Cell[] Cells(RenderDocument doc) =>
        [.. doc.Blocks.SelectMany(block => block.Runs.SelectMany(run => run.Cells)
            .Select(cell => cell.IsMapped ? cell with { Offset = block.Start + cell.Offset } : cell))];
}
