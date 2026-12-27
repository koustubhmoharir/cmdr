using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Mdedit.Core.Tests;

/// <summary>What AsciiDoc edits keep: markers, blocks, literal marks and what each line is.</summary>
public class AsciidocKeptTests
{
    // The source has the caret as ¦ and, where there is a selection, its other end as «.
    [Theory]
    [InlineData("|===\n|a |\n\n|c |d\n|===", "|===\n|a |¦\n\n|c |d\n|===")]
    [InlineData("|===\n|a |\n|===", "|===\n|a |¦\n|===")]
    [InlineData("|===\n|a |b\n\n|c |\n\n\n|e |f\n|===", "|===\n|a |b\n\n|c |¦\n\n\n|e |f\n|===")]
    [InlineData("|===\r\n|a |\r\n\r\n|c |d\r\n|===", "|===\r\n|a |¦\r\n\r\n|c |d\r\n|===")]
    public void AnEmptyCellIsOnItsOwnLine(string source, string expected)
    {
        var block = AsciidocSyntax.Instance.Parse(source).Blocks.Single(b => b.Table is not null);
        var empty = block.Table!.Rows.SelectMany(row => row.Cells.Select((cell, column) => (cell, at: block.Start + row.Positions[column])))
            .First(c => c.cell.Cells.IsEmpty).at;

        Assert.Equal(expected, source.Insert(empty, "¦"));
    }

    private static (FormatSource Source, int Start, int End) Read(string marked)
    {
        int caret = marked.IndexOf('¦'), anchor = marked.IndexOf('«');
        string text = marked.Replace("¦", "").Replace("«", "");
        if (anchor < 0) return (FormatSource.Of(AsciidocSyntax.Instance, text), caret, caret);
        if (anchor < caret) caret--;
        else anchor--;
        return (FormatSource.Of(AsciidocSyntax.Instance, text), Math.Min(anchor, caret), Math.Max(anchor, caret));
    }

    private static string Show(AsciidocPlan plan) => plan.Refusal is null ? plan.Text.Insert(plan.Caret, "¦") : "refused";

    [Theory]
    // A selected line break before a marked block takes the marker with it where text is joined.
    [InlineData("* o\n\nq«\n\n* ¦t", " ", "* o\n\nq ¦t")]
    [InlineData("* o«\n¦* *", "", "* o¦*")]
    [InlineData("* o\n\nq«\n\n* ¦t", "", "* o\n\nq¦t")]
    // Else the blank line stays.
    [InlineData("q\n\n«\n¦* t", "", "q\n\n¦* t")]
    [InlineData("q\n«\n¦* t", "x", "q\nx¦\n\n* t")]
    // An item or heading whose text becomes a space keeps its marker.
    [InlineData("* «a¦", " ", "* {empty} ¦")]
    [InlineData("= «T¦", " ", "= {empty} ¦")]
    // A selection does not take a delimited block apart; all of the block goes.
    [InlineData("----\nco«de\n----¦", "", "refused")]
    [InlineData("____\nquoted«\n¦____", "x", "refused")]
    [InlineData("a\n\n«----\ncode\n----¦", "", "a\n\n¦")]
    // Text typed on the closing delimiter goes into the block.
    [InlineData("----\n----¦", "x", "----\nx¦\n----")]
    [InlineData("----\nab\n----¦", "x", "----\nabx¦\n----")]
    // A letter completes no syntax.
    [InlineData("a *¦*", "x", "a \\*x¦*")]
    // What a line is stays as it was.
    [InlineData("«q¦\n:n:\n{n}", "", "¦\n{empty}:n:\n{n}")]
    [InlineData("x\n«\n¦:n:\n{n}", "", "x\n¦\n:n:\n{n}")]
    // Blanks go outside the marks, and no line starts with them.
    [InlineData("*«b¦o* e", " ", "{empty} ¦*o* e")]
    // Else {empty} keeps the format.
    [InlineData("e_« ¦_i_", "", "e_¦{empty}__i__")]
    public void AReplacementKeeps(string source, string typed, string expected)
    {
        var (read, start, end) = Read(source);

        Assert.Equal(expected, Show(AsciidocEditing.Replace(read, start, end, typed)));
    }

    // A break that would make a block or a format of the literal marks before it is left to the plain break.
    // Typing does not make a two-line title of a line and the delimiter below it, which would take the block apart.
    [Theory]
    [InlineData("x\n\n1z¦\n----\ncode\n----", "z", "x\n\n1zz\n\n----\ncode\n----")]
    [InlineData("____\nq\n____\n1z¦\n----\ncode\n----", "z", "____\nq\n____\n1zz\n\n----\ncode\n----")]
    public void ALetterAboveADelimiterMakesNoTitle(string source, string typed, string expected)
    {
        var (read, start, end) = Read(source);

        Assert.Equal(expected, AsciidocEditing.Replace(read, start, end, typed).Text);
    }

    [Theory]
    [InlineData("**¦b* e")]
    [InlineData("``¦c` x")]
    [InlineData("`_#x_¦e` x")]
    public void AFormatIsNotSplitWhereItsMarksWouldChange(string source)
    {
        var (read, at, _) = Read(source);

        Assert.Null(AsciidocStructure.BreakFormats(read.Document, at, "\n"));
    }

    // Else the marks are escaped.
    [Theory]
    [InlineData("\\*n*«q¦\n*n*", " ", "*n* \n*n*")]
    [InlineData("--«z¦", "", "--")]
    [InlineData("z.«a¦ b", "", "z. b")]
    public void LiteralTextStaysShown(string source, string typed, string shown)
    {
        var (read, start, end) = Read(source);

        var plan = AsciidocEditing.Replace(read, start, end, typed);

        Assert.Equal(shown.Replace("\n", "").Replace(" ", ""), string.Concat(AsciidocSyntax.Instance.Parse(plan.Text).Blocks
            .SelectMany(b => b.Runs.SelectMany(run => run.Cells.Where(c => c.IsMapped).Select(c => c.Text)))).Replace("\n", "").Replace(" ", ""));
    }

    [Theory]
    [InlineData("* x«¦\ntext", "* ¦text")]
    [InlineData("* a\n** x«¦\n   text", "* a\n** ¦text")]
    [InlineData("= T\n\n* x«¦\ntext\n* b", "= T\n\n* ¦text\n* b")]
    public void AnEmptiedFirstLinePullsUpItsContinuation(string source, string expected)
    {
        var caret = source.IndexOf('«') - 1;
        var read = FormatSource.Of(AsciidocSyntax.Instance, source.Replace("«¦", ""));

        Assert.Equal(expected, Show(AsciidocEditing.Replace(read, caret, caret + 1, "")));
    }

    // A typed mark that is shown leaves the caret after it, though equal marks stand beside it.
    [Theory]
    [InlineData("a _¦**b** c", "*", "a _*|b c")]
    [InlineData("a`¦**d** e", "*", "a`*|d e")]
    [InlineData("e __q__¦__i__", "_", "e q_|i")]
    public void TypingShowsJustWhatIsTyped(string source, string typed, string shown)
    {
        var (read, at, _) = Read(source);

        var plan = AsciidocEditing.Replace(read, at, at, typed);

        var document = AsciidocSyntax.Instance.Parse(plan.Text);
        var cells = document.Blocks.SelectMany(b => b.Runs.SelectMany(run => run.Cells.Select(c => (c.Text, At: b.Start + c.Offset, c.IsMapped)))
            .Where(c => c.IsMapped)).ToList();
        string text = string.Concat(cells.Where(c => c.At < plan.Caret).Select(c => c.Text)) + "|" +
            string.Concat(cells.Where(c => c.At >= plan.Caret).Select(c => c.Text));
        Assert.Equal(shown.Replace("\n", "").Replace("\r", "").Replace(" ", ""), text.Replace("\n", "").Replace(" ", ""));
    }

    [Theory]
    // A description's term that is joined to the text before it goes without its ::.
    [InlineData("i«\n\n¦t::", "i¦t")]
    [InlineData("i«\n\n¦t:: def", "i¦t def")]
    [InlineData("* {empty}«\n¦", "* {empty}¦")]
    [InlineData("d\n«\n¦:n:\n{n}", "d\n¦\n:n:\n{n}")]
    public void AJoinKeeps(string source, string expected)
    {
        var (read, start, end) = Read(source);

        Assert.Equal(expected, Show(AsciidocEditing.Join(read, start, end)));
    }

    [Theory]
    [InlineData("\\\n¦* i", "\\\n\n\n{empty}¦* i")]
    // A break that would leave an empty line inside a link's label takes the link apart.
    [InlineData("link:[\n¦l] y", "refused")]
    [InlineData("link:[k\n¦] y", "refused")]
    [InlineData("link:[z¦\nl]", "refused")]
    [InlineData("x link:u[link¦]\ny", "x link:u[link]\n\n¦\ny")]
    public void ALineBreakKeeps(string source, string expected)
    {
        var (read, at, _) = Read(source);

        Assert.Equal(expected, Show(AsciidocEditing.Break(read, at, "\n\n")));
    }

    [Theory]
    [InlineData("term:: def¦", "term:: def\n\n¦")]
    [InlineData("term:: ¦def", "term:: {empty}\n+\n¦def")]
    [InlineData("term:: def¦\nnext:: x", "term:: def\n\n¦\nnext:: x")]
    [InlineData("= *q*¦A", "= \\*q*\n\n= ¦A")]
    [InlineData("= A¦ _b_", "= A \n\n= ¦_b_")]
    [InlineData("> ab¦cd", "> ab\n>\n> ¦cd")]
    [InlineData("> abcd\n>\n> ¦", "> abcd\n\n¦")]
    [InlineData("> * ab¦cd", "> * ab\n> * ¦cd")]
    [InlineData("term:: de¦f", "term:: de\n+\n¦f")]
    [InlineData("a `+x¦y+` b", "a `+x+`\n\n`+¦y+` b")]
    public void EnterInside(string source, string expected)
    {
        var (read, at, _) = Read(source);

        Assert.Equal(expected, Show(AsciidocStructure.Enter(read.Document, at, hard: false)!));
    }
}
