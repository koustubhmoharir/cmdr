using System.Collections.Immutable;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Mdedit.Core.Tests.Editing;

/// <summary>Writing inline code: the form chosen for a text, the places that are refused, and the places the caret and selection give.</summary>
public sealed class InlineCodeTests
{
    private static IDocumentSyntax Syntax(bool asciidoc) => asciidoc ? AsciidocSyntax.Instance : MarkdownSyntax.Instance;

    // Writes code over the '^' of a source, or over the range between two of them; returns the new source, or the refusal's message.
    private static string Write(IDocumentSyntax syntax, string marked, string code, bool alignTables = false, string held = "")
    {
        int start = marked.IndexOf('^');
        string text = marked.Remove(start, 1);
        int second = text.IndexOf('^', start);
        int end = second < 0 ? start : second;
        text = second < 0 ? text : text.Remove(second, 1);
        ViewEditResult result = InlineCode.Replace(syntax, syntax.Parse(text), start, end, code, alignTables, held);
        if (result is ViewEditResult.Refusal refusal)
        {
            return refusal.Message;
        }

        var edit = (ViewEditResult.Replacement)result;
        return text[..edit.Start] + edit.Text + text[(edit.Start + edit.Length)..];
    }

    [Theory]
    [InlineData("a", "`a`", "`a`")]
    [InlineData("{name}", "`{name}`", "`+{name}+`")]
    [InlineData("*a*", "`*a*`", "`+*a*+`")]
    [InlineData("a_b_c", "`a_b_c`", "`a_b_c`")]
    [InlineData("<<x>>", "`<<x>>`", "`+<<x>>+`")]
    [InlineData("http://a.b", "`http://a.b`", "`+http://a.b+`")]
    [InlineData("(C)", "`(C)`", "`+(C)+`")]
    [InlineData("->", "`->`", "`+->+`")]
    [InlineData("...", "`...`", "`+...+`")]
    [InlineData("a`b", "``a`b``", "`a`b`")]
    [InlineData("+", "`+`", "`+`")]
    [InlineData("++", "`++`", "`++`")]
    [InlineData("`", "`` ` ``", "```")]
    [InlineData("\\", "`\\`", "`\\`")]
    [InlineData("[x]", "`[x]`", "`[x]`")]
    [InlineData("]", "`]`", "`]`")]
    [InlineData("#", "`#`", "`#`")]
    [InlineData("'", "`'`", "`'`")]
    [InlineData("_", "`_`", "`_`")]
    [InlineData(" a ", "`  a  `", "`` a ``")]
    [InlineData(" a", "` a`", "`` a``")]
    [InlineData("&amp;", "`&amp;`", "`+&amp;+`")]
    [InlineData("C:\\dir", "`C:\\dir`", "`C:\\dir`")]
    [InlineData("`a`", "`` `a` ``", "`+`a`+`")]
    [InlineData("^a^", "`^a^`", "`+^a^+`")]
    public void A_text_is_written_with_the_lightest_markup(string code, string markdown, string asciidoc)
    {
        Assert.Equal($"x {markdown} y\n", Write(MarkdownSyntax.Instance, "x ^ y\n", code));
        Assert.Equal($"x {asciidoc} y\n", Write(AsciidocSyntax.Instance, "x ^ y\n", code));
    }

    [Theory]
    [InlineData(false, "a", "x`a`y")]
    [InlineData(true, "a", "x``a``y")]
    [InlineData(true, "{n}", "x``+{n}+``y")]
    public void Inside_a_word_asciidoc_takes_the_unconstrained_marks(bool asciidoc, string code, string expected)
    {
        Assert.Equal(expected, Write(Syntax(asciidoc), "x^y", code));
    }

    [Theory]
    [InlineData(false, "- one ^\n- two", "- one `c`\n- two")]
    [InlineData(false, "# Title ^", "# Title `c`")]
    [InlineData(false, "^", "`c`")]
    [InlineData(false, "a\n\n^\n\nb", "a\n\n`c`\n\nb")]
    [InlineData(false, "> ^word", "> `c`word")]
    [InlineData(true, "* one ^\n* two", "* one `c`\n* two")]
    [InlineData(true, "== Title ^", "== Title `c`")]
    [InlineData(true, "a\n\n^\n\nb", "a\n\n`c`\n\nb")]
    public void Code_is_inserted_in_blocks_and_on_blank_lines(bool asciidoc, string source, string expected)
    {
        Assert.Equal(expected, Write(Syntax(asciidoc), source, "c"));
    }

    [Theory]
    [InlineData(false, "a `^b c^` d", "z", InlineCode.AlreadyCode)]
    [InlineData(false, "a `b ^c` d^", "z", InlineCode.CutsCode)]
    [InlineData(false, "```\nx^\n```", "z", InlineCode.InBlock)]
    [InlineData(false, "    x^y", "z", InlineCode.InBlock)]
    [InlineData(false, "<div>\n^x\n</div>", "z", InlineCode.InBlock)]
    [InlineData(true, "----\nx^\n----", "z", InlineCode.InBlock)]
    [InlineData(false, "[t](http://a^b)", "z", InlineCode.InAddress)]
    [InlineData(false, "see http://a^b.c now", "z", InlineCode.InAddress)]
    [InlineData(true, "see http://a^b.c[t] now", "z", InlineCode.InAddress)]
    [InlineData(false, "a ^ b", "one\ntwo", InlineCode.OneLine)]
    [InlineData(false, "a ^ b", "", "")]
    [InlineData(false, "`a`^ b", "z", InlineCode.CantWrite)]
    [InlineData(false, "a\n^b", "z", "a\n`z`b")]
    [InlineData(false, "a\n^\nb", "z", InlineCode.CantWrite)]
    public void Places_where_code_cannot_be_are_refused(bool asciidoc, string source, string code, string expected)
    {
        // The row that is written is a second line of a paragraph; on the blank line between two paragraphs code would join them.
        Assert.Equal(expected, Write(Syntax(asciidoc), source, code));
    }

    // Written forms that Asciidoctor was seen to read as the text: the passthroughs, then character references, which a document cannot
    // redefine as it can attributes.
    [Theory]
    [InlineData("a", "`a`")]
    [InlineData("++++", "`$$++++$$`")]
    [InlineData("a$$b++", "`a$$b++`")]
    [InlineData("a`b", "`a`b`")]
    [InlineData("`", "```")]
    [InlineData("+a", "`+a`")]
    [InlineData("a+", "`a+`")]
    [InlineData(" ", "`` ``")]
    [InlineData("   ", "``   ``")]
    [InlineData(" a ", "`` a ``")]
    [InlineData("]", "`]`")]
    [InlineData("\\]", "`\\]`")]
    [InlineData("a\\", "`a\\`")]
    [InlineData("\\", "`\\`")]
    [InlineData("``", "````")]
    [InlineData("a```b", "`a```b`")]
    [InlineData("pass:c[x]", "`++pass:c[x]++`")]
    [InlineData("{empty}", "`+{empty}+`")]
    [InlineData("&#43;", "`+&#43;+`")]
    [InlineData("é 日本", "`é 日本`")]
    [InlineData("$$", "`$$`")]
    [InlineData("(C)", "`+(C)+`")]
    [InlineData("++++ a->b", "`$$++++ a->b$$`")]
    [InlineData("++++`", "`$$++++`$$`")]
    [InlineData("++++$$", "`&#43;&#43;&#43;&#43;&#36;&#36;`")]
    [InlineData("{x}]++", "`+{x}]+++`")]
    [InlineData("a@b.co", "`+a@b.co+`")]
    public void An_asciidoc_code_takes_any_text(string code, string expected)
    {
        Assert.Equal($"x {expected} y", Write(AsciidocSyntax.Instance, "x ^ y", code));
    }

    // Texts that Asciidoctor once read otherwise than our parser did, and one inside a word.
    [Theory]
    [InlineData("C:\\dir>a@b.co", "`co` ^ then http://c.d[t]\n", "`co` `+C:\\dir>a@b.co+` then http://c.d[t]\n")]
    [InlineData("~a@b.co日本", "one  two^\n", "one  two``+~a@b.co日本+``\n")]
    [InlineData(">>a@b.co", "|===\n| |a^b\n|===\n", "|===\n| |a``+>>a@b.co+``b\n|===\n")]
    [InlineData("'>>a@b.co", "``co``x and `e`^. f\n", "``co``x and `e`{empty}``+'>>a@b.co+``. f\n")]
    [InlineData("b&http://a.b", "``co``x and `e`^. f\n", "``co``x and `e`{empty}``+b&http://a.b+``. f\n")]
    [InlineData("++++", "in^side", "in``$$++++$$``side")]
    public void An_asciidoc_code_is_written_in_its_place(string code, string source, string expected)
    {
        Assert.Equal(expected, Write(AsciidocSyntax.Instance, source, code));
    }

    // A caret in the attribute list, or directly before the mark, is in no code.
    [Theory]
    [InlineData("[#f^oo]`abc`\r\n", false)]
    [InlineData("[#foo^]`abc`\r\n", false)]
    [InlineData("[#foo]^`abc`\r\n", false)]
    [InlineData("[#foo]`^abc`\r\n", true)]
    [InlineData("[#foo]``a^bc``\r\n", true)]
    [InlineData("x ^`abc`", false)]
    public void A_caret_is_in_a_code_only_after_its_opening_mark(string marked, bool inside)
    {
        int caret = marked.IndexOf('^');

        InlineCodeSpan? found = InlineCode.At(AsciidocSyntax.Instance.Parse(marked.Remove(caret, 1)), caret, inView: false);

        Assert.Equal(inside, found is not null);
    }

    // Each of these would change what is beside the place: the list would become text, or go to the new code.
    [Theory]
    [InlineData("[#f^oo]`abc`\r\n")]
    [InlineData("[#foo^]`abc`\r\n")]
    [InlineData("[#foo]^`abc`\r\n")]
    [InlineData("[.r]^*b*")]
    public void An_insertion_that_would_break_or_take_an_attribute_list_is_refused(string marked)
    {
        Assert.Equal(InlineCode.CantWrite, Write(AsciidocSyntax.Instance, marked, "xyz"));
    }

    // Asciidoctor makes formulas of these between backticks.
    [Theory]
    [InlineData("stem:[x]", "`+stem:[x]+`")]
    [InlineData("latexmath:[x]", "`+latexmath:[x]+`")]
    [InlineData("asciimath:[x]", "`+asciimath:[x]+`")]
    [InlineData("stem:q[x]", "`+stem:q[x]+`")]
    public void An_asciidoc_formula_macro_is_passed_through(string code, string written)
    {
        Assert.Equal($"x {written} y", Write(AsciidocSyntax.Instance, "x ^ y", code));
    }

    // A fence longer than every run of the paragraph is not closed or opened by one of them.
    [Theory]
    [InlineData("`a ``b ^", "x", "`a ``b ```x```")]
    [InlineData("```x ``y `z ^", "x", "```x ``y `z ````x````")]
    [InlineData("a\n\n`a ``b ^\n\n```", "x", "a\n\n`a ``b ```x```\n\n```")]
    [InlineData("`a ``b ^", "`", InlineCode.CantWrite)]
    public void A_markdown_fence_is_longer_than_the_runs_around_when_it_has_to_be(string source, string code, string expected)
    {
        Assert.Equal(expected, Write(MarkdownSyntax.Instance, source, code));
    }

    [Theory]
    [InlineData(false, "a\n^", "a\n`x`")]
    [InlineData(true, "a\n^", "a\n`x`")]
    [InlineData(false, "a\r\n^", "a\r\n`x`")]
    [InlineData(true, "a\r\n^", "a\r\n`x`")]
    [InlineData(false, "a\r\n^\r\n\r\nb", "a\r\n`x`\r\n\r\nb")]
    [InlineData(true, "a\r\n^\r\n\r\nb", "a\r\n`x`\r\n\r\nb")]
    [InlineData(false, "- a\n^", "- a\n`x`")]
    [InlineData(true, "* a\n^", "* a\n`x`")]
    [InlineData(false, "- a\r\n^\r\n- b", "- a\r\n`x`\r\n- b")]
    [InlineData(false, "> a\n^", "> a\n`x`")]
    [InlineData(true, "> a\n^", "> a\n`x`")]
    [InlineData(false, "> a\r\n> ^", "> a\r\n> `x`")]
    [InlineData(false, "a  \n^", "a  \n`x`")]
    // Between two paragraphs, and above one, the code would join them.
    [InlineData(false, "a\n^\nb", InlineCode.CantWrite)]
    [InlineData(true, "a\n^\nb", InlineCode.CantWrite)]
    [InlineData(false, "a\r\n^\r\nb", InlineCode.CantWrite)]
    [InlineData(true, "a\n\n^\nb", InlineCode.CantWrite)]
    [InlineData(false, "^\nb", InlineCode.CantWrite)]
    // The backslash at the end of the line above would become a line break.
    [InlineData(false, "a\\\n^", InlineCode.CantWrite)]
    // A line below a table would be one more row.
    [InlineData(false, "| h |\n|---|\n| c |\n^", InlineCode.CantWrite)]
    public void An_empty_line_below_a_paragraph_takes_a_code(bool asciidoc, string source, string expected)
    {
        Assert.Equal(expected, Write(Syntax(asciidoc), source, "x"));
    }

    [Theory]
    [InlineData(false, "a ^ b", "a `p\tq` b")]
    [InlineData(true, "a ^ b", "a `p\tq` b")]
    [InlineData(true, "|===\n| ^\n|===\n", "|===\n| `p\tq`\n|===\n")]
    [InlineData(false, "| h |\n|---|\n| ^ |", "| h |\n|---|\n| `p\tq` |")]
    public void A_tab_is_written_as_a_tab_and_given_back(bool asciidoc, string source, string expected)
    {
        IDocumentSyntax syntax = Syntax(asciidoc);

        Assert.Equal(expected, Write(syntax, source, "p\tq"));
        Assert.Equal("p\tq", InlineCode.At(syntax.Parse(expected), expected.IndexOf('q'), inView: false)?.Text);
    }

    [Theory]
    [InlineData("`a\tb`", "a\tb")]
    [InlineData("`a&#9;b`", "a&#9;b")]
    [InlineData("`a&#09;b`", "a\tb")]
    [InlineData("`a b`", "a b")]
    [InlineData("`a&#32;b`", "a b")]
    public void The_text_of_an_asciidoc_code_tells_a_tab_from_a_blank(string source, string expected)
    {
        Assert.Equal(expected, InlineCode.At(AsciidocSyntax.Instance.Parse(source), 1, inView: false)?.Text);
    }

    [Theory]
    [InlineData(false, "`a ``b ", "`")]
    [InlineData(true, "ab `c`d", "x")]
    public void A_refusal_parses_the_document_a_few_times(bool asciidoc, string end, string code)
    {
        var syntax = new CountingSyntax(Syntax(asciidoc));
        string source = string.Concat(Enumerable.Repeat("Some words.\n\n", 20)) + end;
        int at = asciidoc ? source.Length - 1 : source.Length;

        ViewEditResult result = InlineCode.Replace(syntax, Syntax(asciidoc).Parse(source), at, at, code);

        Assert.Equal(new ViewEditResult.Refusal(InlineCode.CantWrite), result);
        Assert.InRange(syntax.Whole, 1, 8);
    }

    /// <summary>Counts the parses of a whole document, which is longer than any line that a form is tried in alone.</summary>
    private sealed class CountingSyntax(IDocumentSyntax inner) : IDocumentSyntax
    {
        public int Whole { get; private set; }

        public string Name => inner.Name;

        public bool CanEditView => inner.CanEditView;

        public RenderDocument Parse(string text, ICodeColorizer? colorizer = null, IIncludeSource? includes = null)
        {
            Whole += text.Length > 100 ? 1 : 0;
            return inner.Parse(text, colorizer, includes);
        }

        public string CopySource(RenderDocument doc, int start, int end) => inner.CopySource(doc, start, end);

        public ImmutableArray<HeadingAnchor> Anchors(RenderDocument doc) => inner.Anchors(doc);

        public IReadOnlyList<InlineCodeForm> InlineCodeForms(string code, bool inTableCell, string around) =>
            inner.InlineCodeForms(code, inTableCell, around);

        public System.Collections.Immutable.ImmutableArray<InlineMark> FormatMarks(InlineFormatKind kind) => MarkdownSyntax.Instance.FormatMarks(kind);
    }

    [Theory]
    [InlineData(false, "| h | i |\n|---|---|\n| ^ | j |", "c", "| h | i |\n|---|---|\n| `c` | j |")]
    [InlineData(true, "|===\n| h | i\n\n| ^ | j\n|===\n", "a|b", "|===\n| h | i\n\n| `a\\|b` | j\n|===\n")]
    [InlineData(false, "| h |\n|---|\n| ^ |", "a|b", "| h |\n|---|\n| `a\\|b` |")]
    public void A_table_cell_takes_code(bool asciidoc, string source, string code, string expected)
    {
        Assert.Equal(expected, Write(Syntax(asciidoc), source, code));
    }

    [Fact]
    public void An_aligned_table_stays_aligned_when_asked()
    {
        const string source = "| h   | i |\n|-----|---|\n| a^   | j |";

        Assert.Equal("| h     | i   |\n| ----- | --- |\n| a`cd` | j   |", Write(MarkdownSyntax.Instance, source, "cd", alignTables: true));
    }

    [Fact]
    public void Held_blanks_are_written_in_front_and_the_caret_is_after_the_code()
    {
        RenderDocument doc = RenderDocument.Parse("ab");

        var edit = Assert.IsType<ViewEditResult.Replacement>(InlineCode.Replace(MarkdownSyntax.Instance, doc, 2, 2, "c", held: " "));

        Assert.Equal(" `c`", edit.Text);
        Assert.Equal("ab `c`".Length, edit.Caret);
    }

    [Theory]
    [InlineData(false, "a `b` c", 2, false, null)]
    [InlineData(false, "a `b` c", 3, false, "b")]
    [InlineData(false, "a `b` c", 4, false, "b")]
    [InlineData(false, "a `b` c", 5, false, null)]
    [InlineData(false, "a `b` c", 3, true, "b")]
    [InlineData(false, "a `b` c", 4, true, null)]
    [InlineData(false, "a `` ` `` c", 6, false, "`")]
    [InlineData(true, "a `+*x*+` c", 4, false, "*x*")]
    [InlineData(true, "a ``+x+``c", 6, false, "x")]
    [InlineData(true, "a `pass:c[\\]]` c", 4, false, "]")]
    public void The_code_around_a_caret_is_found_with_the_text_it_shows(bool asciidoc, string source, int offset, bool inView, string? text)
    {
        InlineCodeSpan? found = InlineCode.At(Syntax(asciidoc).Parse(source), offset, inView);

        Assert.Equal(text, found?.Text);
    }

    [Fact]
    public void The_whole_span_of_a_passthrough_code_is_replaced_and_its_attributes_stay()
    {
        RenderDocument doc = AsciidocSyntax.Instance.Parse("a [red]`+{x}+` b");
        InlineCodeSpan found = InlineCode.At(doc, 10, inView: false)!;

        var edit = Assert.IsType<ViewEditResult.Replacement>(InlineCode.Replace(AsciidocSyntax.Instance, doc, found.Start, found.End, "y"));

        Assert.Equal("a [red]`y` b", doc.Text[..edit.Start] + edit.Text + doc.Text[(edit.Start + edit.Length)..]);
    }

    [Theory]
    [InlineData("a bold c", "bold", "a **`bold`** c", "a **bold** c")]
    [InlineData("x", "a bold", "`a bold` c", "a **bold** c")]
    [InlineData("x", "a\\*b", "`a*b`", "a\\*b")]
    [InlineData("x", "http://a.b", "see `http://a.b` now", "see <http://a.b> now")]
    public void A_selection_of_the_view_becomes_code(string _, string selected, string expected, string source)
    {
        RenderDocument doc = RenderDocument.Parse(source);
        int start = source.IndexOf(selected.StartsWith("a b", StringComparison.Ordinal) ? "a " : selected, StringComparison.Ordinal);
        int end = selected == "a bold" ? source.IndexOf("**", source.IndexOf("**", StringComparison.Ordinal) + 2, StringComparison.Ordinal) : start + selected.Length;

        InlineCodeTarget target = InlineCode.ViewSelection(doc, start, end);
        var edit = Assert.IsType<ViewEditResult.Replacement>(
            InlineCode.Replace(MarkdownSyntax.Instance, doc, target.Start, target.End, target.Text));

        Assert.Equal(expected, source[..edit.Start] + edit.Text + source[(edit.Start + edit.Length)..]);
    }

    [Theory]
    [InlineData("a **bold** c", "a **bo", InlineCode.CutsMarkup)]
    [InlineData("a `code` c", "od", InlineCode.AlreadyCode)]
    [InlineData("a `code` c", "a `co", InlineCode.CutsCode)]
    [InlineData("a [t](u) c", "a [t](u) c", InlineCode.DropsLink)]
    [InlineData("a\n\nb", "a\n\nb", InlineCode.OneLine)]
    [InlineData("```\nabc\n```", "abc", InlineCode.InBlock)]
    public void A_selection_that_cannot_be_code_is_refused(string source, string selected, string message)
    {
        int start = source.IndexOf(selected, StringComparison.Ordinal);

        Assert.Equal(message, InlineCode.ViewSelection(RenderDocument.Parse(source), start, start + selected.Length).Refusal);
    }

    [Theory]
    [InlineData("a `b`", 4, "a `b` `c`", " ")]
    [InlineData("a `b` c", 5, "a `b`*n* c", "")]
    [InlineData("**a**", 3, "**a`c`**", "")]
    [InlineData("", 0, "`c`", "")]
    public void The_view_inserts_where_typing_goes_but_after_a_code(string source, int caret, string expected, string held)
    {
        ViewEditResult.Pending? pending = held.Length > 0 ? new ViewEditResult.Pending(caret, held) : null;
        ViewEditResult result = InlineCode.ViewInsert(MarkdownSyntax.Instance, RenderDocument.Parse(source), caret, expected.Contains("*n*") ? "n" : "c", pending);

        if (expected.Contains("*n*"))
        {
            // Code right after a code would run into its marks.
            Assert.Equal(new ViewEditResult.Refusal(InlineCode.CantWrite), result);
            return;
        }

        var edit = Assert.IsType<ViewEditResult.Replacement>(result);
        Assert.Equal(expected, source[..edit.Start] + edit.Text + source[(edit.Start + edit.Length)..]);
    }

    [Theory]
    [InlineData("a `b`", 5, 4)]
    [InlineData("a `b` c", 5, 5)]
    [InlineData("a `b`*c*", 5, 6)]
    public void The_view_caret_after_a_code_is_the_next_stop(string source, int after, int expected)
    {
        Assert.Equal(expected, InlineCode.ViewStop(RenderDocument.Parse(source), after));
    }
}
