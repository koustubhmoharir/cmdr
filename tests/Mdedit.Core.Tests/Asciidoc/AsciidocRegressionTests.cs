using System.Diagnostics;
using Mdedit.Core.Render;
using Shared.Core;
using static Mdedit.Core.Tests.Asciidoc.AdocDump;

namespace Mdedit.Core.Tests.Asciidoc;

/// <summary>Defects a review found, each with its input and what it gives now.</summary>
public sealed class AsciidocRegressionTests
{
    [Fact]
    public void Repeated_footnote_references_share_the_expansion_allowance()
    {
        string source = "footnote:f[" + new string('a', 1100) + "] " + string.Concat(Enumerable.Repeat("footnote:f[] ", 1100));

        RenderDocument doc = Parse(source);

        int cells = doc.Blocks[0].Runs[0].Cells.Length;
        Assert.InRange(cells, source.Length / 2, source.Length + (1 << 20) + (4 * 1100));
        Assert.EndsWith("[f]", Text(doc.Blocks[0].Runs[0]));
    }

    [Fact]
    public void A_search_in_the_text_of_a_footnote_reference_gives_a_range_that_goes_forward()
    {
        RenderDocument doc = Parse("footnote:f[x] footnote:f[]");

        Assert.Equal([new SourceRange(10, 12), new SourceRange(24, 25)], Find(doc, @"\[x"));
        Assert.Equal([new SourceRange(11, 13), new SourceRange(24, 26)], Find(doc, @"x\]"));
    }

    [Fact]
    public void A_repeated_cell_is_mapped_once()
    {
        RenderDocument doc = Parse("[cols=1]\n|===\n20*|xy\n|===");

        RenderBlock block = doc.Blocks[0];
        Assert.Equal(20, block.Table!.Rows.Length);
        Assert.All(block.Table.Rows, row => Assert.InRange(row.Start, 0, block.End - block.Start));
        Assert.All(block.Runs, run => Assert.InRange(run.Start, 0, block.End - block.Start));
        Assert.Equal("xy", Text(block.Runs[19]));
        Assert.DoesNotContain(block.Runs.Skip(1).SelectMany(run => run.Cells), cell => cell.IsMapped);
        Assert.Single(Find(doc, "xy"));
        Assert.Equal(-1, Mdedit.Core.Editing.EditSite.EmptyCellOffset(block, 19));
        DocumentLayout.Build(doc, 40, new LayoutCache());

        Assert.Equal([8, 9], Parse("|===\n2*|xy\n|===").Blocks[0].Runs.SelectMany(run => run.Cells).Where(cell => cell.IsMapped)
            .Select(cell => cell.Offset));
    }

    [Fact]
    public void Includes_are_not_read_once_one_does_not_fit()
    {
        var files = new Counting(new string('a', 1 << 20));

        Parse(string.Concat(Enumerable.Range(0, 25).Select(index => $"include::{index}[]\n\n")), files);

        Assert.Equal(4, files.Reads);
    }

    [Fact]
    public void Searching_an_expanded_value_and_entities_is_near_linear()
    {
        Scales(count => ":a: x\n\n" + string.Concat(Enumerable.Repeat("{a}", count)), "x");
        Scales(count => ":a: " + new string('x', 4000) + "\n\n" + string.Concat(Enumerable.Repeat("{a}", count / 100)), "x");
        Scales(count => string.Concat(Enumerable.Repeat("&amp;", count)), "&");
    }

    [Theory]
    [InlineData("term::\n+\n--\n--", "Paragraph: {strong:term}")]
    [InlineData("a::\nb:: c\n+\n--\n--", "Paragraph: {strong:a}\nParagraph: {strong:b}\nParagraph [indent*]: c")]
    public void An_empty_description_makes_no_block_over_its_term(string source, string expected) => Assert.Equal(expected, Of(source));

    [Fact]
    public void The_text_of_an_item_has_the_attributes_of_its_marker_line()
    {
        string dump = Of(":a: first\n\n* {a}\n+\n:a: second\n+\n{a}");

        Assert.Contains("Paragraph [bullet0*]: first", dump);
        Assert.Contains("Paragraph [bullet0]: second", dump);
    }

    [Fact]
    public void The_credit_of_a_quote_has_the_attributes_before_its_lines() =>
        Assert.Contains("\u2014 one", Of(":a: one\n\n> :a: two\n> x\n> -- {a}"));

    [Theory]
    [InlineData("|===\nl|{cpp}\n|===", "Table {code:{cpp}}")]
    [InlineData("[cols=a]\n|===\n|----\n*x*\n----\n|===", "Table {code:*x*}")]
    [InlineData("|===\na|one\n\n* two\n* _three_\n|===", "Table one two {em:three}")]
    [InlineData("|===\na|:v: inner\n\n{v}\n|===\n\n{v}", "Table {Html::v: inner} inner\nParagraph: {v}")]
    [InlineData("|===\na|out\n\n!===\n!in ! *two*\n!===\n|===", "Table out in {strong:two}")]
    public void Literal_and_AsciiDoc_cells(string source, string expected)
    {
        RenderDocument doc = Parse(source);

        Assert.Equal(expected, Of(doc).Replace("head: ", string.Empty, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("== .NET\n\n<<_net>>", "_net")]
    [InlineData("== foo__bar", "_foo_bar")]
    [InlineData("== \U00010400 Test", "_\U00010428_test")]
    [InlineData("== a--b -> c (c) (C)", "_ab_c_c")]
    [InlineData(":idprefix:\n:idseparator: -\n\n== .x__y - z", "x__y-z")]
    public void Section_ids_are_those_of_Asciidoctor(string source, string id)
    {
        RenderDocument doc = Parse(source);

        Assert.Equal(id, Assert.Single(doc.Anchors).Anchor);
    }

    [Fact]
    public void A_link_to_an_id_that_starts_with_a_dot_shows_the_title() =>
        Assert.EndsWith("Paragraph: {link0:.NET}", Of("== .NET\n\n<<_net>>"));

    [Fact]
    public void A_long_value_is_cut_between_grapheme_clusters()
    {
        string surrogates = Text(Parse(":a: " + new string('a', 4095) + "\U0001F600\n\n{a}").Blocks[^1].Runs[0]);
        string mark = Text(Parse(":a: " + new string('a', 4095) + "e\u0301\n\n{a}").Blocks[^1].Runs[0]);

        Assert.Equal(new string('a', 4095), surrogates);
        Assert.Equal(new string('a', 4095), mark);
    }

    [Fact]
    public void Unmatched_backtick_runs_in_a_row_are_read_once()
    {
        // Over four million characters, of which the rescan of the row for each run read billions. The scan is timed alone:
        // Markdig's own time on such a row grows with the square of the runs.
        string row = string.Concat(Enumerable.Range(1, 3000).Select(length => new string('`', length) + " ")) + "|";

        var watch = Stopwatch.StartNew();
        var pipes = Mdedit.Core.Tables.TableSourceScanner.UnescapedPipes(row, 0, row.Length);

        Assert.Equal(row.Length - 1, Assert.Single(pipes));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"{watch.Elapsed}");
    }

    [Theory]
    [InlineData("footnote:[xyz]", 10, 11, "footnote:[x]")]
    [InlineData("footnote:[xyz]", 9, 11, "footnote:[x]")]
    [InlineData("footnote:[xyz]", 9, 10, "footnote:[]")]
    [InlineData("footnote:[xyz]", 12, 14, "footnote:[z]")]
    [InlineData("footnote:[xyz]", 9, 14, "footnote:[xyz]")]
    [InlineData("footnoteref:[g,ab]", 13, 16, "footnoteref:[g,a]")]
    public void A_copy_of_part_of_a_footnote_is_a_footnote(string source, int start, int end, string copy) =>
        Assert.Equal(copy, AsciidocSyntax.Instance.CopySource(Parse(source), start, end));

    [Theory]
    [InlineData("[subs=\"attributes\"]\n----\n{cpp} *x*\n----", "Code(-): C++ *x*")]
    [InlineData("[subs=\"+quotes\"]\n----\n{cpp} *x*\n  y\n----", "Code(-): {cpp} {strong:x} /   y")]
    [InlineData("[subs=\"verbatim,attributes\"]\n....\n{cpp} <.>\n....", "Code(-): C++ <1>")]
    [InlineData("[subs=\"none\"]\n{cpp} *x*", "Paragraph: {cpp} *x*")]
    [InlineData("[subs=\"-quotes\"]\n{cpp} *x*", "Paragraph: C++ *x*")]
    public void The_substitutions_of_a_block(string source, string expected) => Assert.Equal(expected, Of(source));

    [Theory]
    [InlineData("{counter:n:5} {counter:n} {n}", "Paragraph: 5 6 6")]
    [InlineData("{counter:n:a} {counter:n} {counter2:n}{n}", "Paragraph: a b c")]
    [InlineData(":n: 7\n\n{counter:n} {n}", "Paragraph: 8 8")]
    public void Counters(string source, string expected) => Assert.EndsWith(expected, Of(source));

    [Fact]
    public void A_counter_in_a_title_counts_once()
    {
        string dump = Of("{counter:n}\n\n== A {counter:n}\n\n{counter:n} {n}\n\n== B {counter:n}\n\n[[x]]\n== C {counter:n}\n\n{counter:n} <<x>>");

        Assert.Equal(
            "Paragraph: 1\nH2: A 1\nParagraph: 2 2\nH2: B 2\nH2: C 3\nParagraph: 3 {link0:C 3}",
            dump);
    }

    [Fact]
    public void Automatic_callouts_show_their_numbers()
    {
        RenderDocument doc = Parse("----\nx <.>\ny <1> <!--.-->\n\\<.>\n----\n<.> first\n<.> second");

        Assert.Equal(
            "Code(-): x <1> / y <1> <!--2--> / \\<.>\nParagraph [written <1>*]: first\nParagraph [written <2>*]: second",
            Of(doc));
        Assert.Equal(doc.Text.IndexOf('.'), doc.Blocks[0].Start + doc.Blocks[0].Runs[0].Cells[3].Offset);
    }

    [Theory]
    [InlineData(":var: foo\n\ninclude::{var}.txt[]", "include::{var}.txt[]")]
    [InlineData("include::a.txt[lines=\"*1*\"]", "include::a.txt[lines=\"*1*\"]")]
    public void A_failed_include_is_shown_as_written(string source, string shown) =>
        Assert.Equal(shown, Text(Parse(source).Blocks[^1].Runs[0]));

    private static string Text(Run run) => string.Concat(run.Cells.Select(cell => cell.Text));

    private static SourceRange[] Find(RenderDocument doc, string regex) =>
        [.. RenderSearch.Find(doc, SearchPattern.Create(new SearchQuery(regex, false, false, true), out _)!).Matches];

    /// <summary>Four times the input takes about four times as long to search, far from the sixteen of a quadratic search.</summary>
    private static void Scales(Func<int, string> source, string query)
    {
        static TimeSpan Best(RenderDocument doc, string query)
        {
            TimeSpan best = TimeSpan.MaxValue;
            for (int round = 0; round < 3; round++)
            {
                var watch = Stopwatch.StartNew();
                Find(doc, query);
                best = watch.Elapsed < best ? watch.Elapsed : best;
            }

            return best;
        }

        TimeSpan small = Best(Parse(source(10_000)), query);
        TimeSpan large = Best(Parse(source(40_000)), query);

        Assert.True(large < (small * 10) + TimeSpan.FromMilliseconds(200), $"{small} then {large} for {query}");
    }

    private sealed class Counting(string content) : IIncludeSource
    {
        public int Reads { get; private set; }

        public string? Read(string target)
        {
            Reads++;
            return content;
        }
    }
}
