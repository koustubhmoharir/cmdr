using Mdedit.Core.Render;
using Mdedit.Core.Tests.Render;
using static Mdedit.Core.Tests.Asciidoc.AdocDump;

namespace Mdedit.Core.Tests.Asciidoc;

/// <summary>The inline constructs. Each case is the content of one paragraph and what it shows.</summary>
public sealed class AsciidocInlineTests
{
    private static string Shown(string source)
    {
        const string Prefix = "Paragraph: ";
        string dump = Of(source);
        Assert.StartsWith(Prefix, dump);
        return dump[Prefix.Length..];
    }

    [Theory]
    [InlineData("*b* _e_ `m`", "{strong:b} {em:e} {code:m}")]
    [InlineData("**b**x __e__x ``m``x", "{strong:b}x {em:e}x {code:m}x")]
    [InlineData("a*b* c_d_ e`f`", "a*b* c_d_ e`f`")]
    [InlineData("*a *b", "*a *b")]
    [InlineData("* a*", null)]
    [InlineData("(*b*), \"_e_\".", "({strong:b}), \"{em:e}\".")]
    [InlineData("*two words* and *a*b*", "{strong:two words} and {strong:a*b}")]
    [InlineData("`*both*`", "{strong+code:both}")]
    [InlineData("#hi# [big]#role# ##u##n", "hi role un")]
    [InlineData("x^2^ H~2~O \\^a^", "x^2^ H~2~O ^a^")]
    [InlineData("\\*a* \\_b_ \\`c` \\#d#", "*a* _b_ `c` #d#")]
    [InlineData("\\**a** \\__b__", "{strong:*a}* {em:_b_}")]
    [InlineData("a \\ b \\x", "a \\ b \\x")]
    [InlineData("+*a*+ ++*b*++x +++<i>+++", "*a* *b*x <i>")]
    [InlineData("pass:[*a*] pass:q[_b_]", "*a* _b_")]
    [InlineData("`+{x}+`", "{code:{x}}")]
    [InlineData("\"`a`\" '`b`' it`'s", "\"a\" 'b' it`'s")]
    [InlineData("-- ... (C) -> 'x'", "-- ... (C) -> 'x'")]
    [InlineData("\\(C) \\-> a\\...", "(C) -> a...")]
    [InlineData("&amp; &#169; &#xA9; &nope &x;", "& \u00A9 \u00A9 &nope &x;")]
    [InlineData("{lt}b{gt} {plus} {amp} {nbsp}|{nope}|\\{lt}", "<b> + & \u00A0|{nope}|{lt}")]
    [InlineData("stem:[x^2] latexmath:[a]", "stem:[x^2] latexmath:[a]")]
    [InlineData("kbd:[F1] menu:File[Save]", "kbd:[F1] menu:File[Save]")]
    [InlineData("a ((term)) (((hidden))) b", "a term  b")]
    [InlineData("indexterm:[x]y indexterm2:[z]", "y z")]
    [InlineData("a[[id]]b anchor:other[]c", "ab c")]
    [InlineData("x footnote:[*note*] y", "x [{strong:note}] y")]
    [InlineData("a footnote:n[t] b footnote:n[]", "a [t] b [t]")]
    [InlineData("see image:a/my-pic.png[] icon:tags[]", "see {ImageMarker:[image] }{img:my pic} {img:[tags]}")]
    [InlineData("image:a.png[Alt, 20]", "{ImageMarker:[image] }{img:Alt}")]
    [InlineData("footnote[x] footnoteref[y]", "footnote[x] footnoteref[y]")]
    [InlineData("x >+a+ <+b+ &+c+ ;+d+", "x >a <b &c ;+d+")]
    [InlineData("->+a+ a <\\+b+", "->a a <+b+")]
    [InlineData("x >`+a+` y", "x >`a` y")]
    [InlineData("x >*a* <`b` &_c_ >#d#", "x >*a* <`b` &_c_ >#d#")]
    // Characters are escaped before addresses are found, so a "&" or ">" of the source is no "&" or ">" before them.
    [InlineData("&http://a.b >a@b.co", "&{link0:http://a.b} >{link1:a@b.co}")]
    // Blanks inside the marks of code are code, at the ends of a line too.
    [InlineData("`` a``", "{code: a}")]
    [InlineData("``a `` ", "{code:a }")]
    [InlineData("`` a `` ", "{code: a }")]
    [InlineData("*`` a``*", "{strong+code: a}")]
    [InlineData("x `` a``\n``b ``", "x {code: a} {code:b }")]
    public void Markup(string source, string? expected)
    {
        if (expected is null)
        {
            Assert.Equal("Paragraph [bullet0*]: a*", Of(source));
        }
        else
        {
            Assert.Equal(expected, Shown(source));
        }
    }

    [Theory]
    [InlineData("kbd:[F1] btn:[OK] menu:File[Save]", "{code:F1} OK File \u203A Save")]
    public void Ui_macros_need_the_experimental_attribute(string source, string expected) =>
        Assert.Equal("Raw: {Html::experimental:}\nParagraph: " + expected, Of(":experimental:\n\n" + source));

    [Theory]
    [InlineData("http://a.com.", "{link0:http://a.com}.", "http://a.com")]
    [InlineData("(https://a.com/x)", "({link0:https://a.com/x})", "https://a.com/x")]
    [InlineData("<http://a.com>", "{link0:http://a.com}", "http://a.com")]
    [InlineData("http://a.com[text]", "{link0:text}", "http://a.com")]
    [InlineData("http://a.com[t^]", "{link0:t}", "http://a.com")]
    [InlineData("link:a.html[A page]", "{link0:A page}", "a.html")]
    [InlineData("link:a.html[]", "{link0:a.html}", "a.html")]
    [InlineData("mailto:a@b.cc[Me]", "{link0:Me}", "mailto:a@b.cc")]
    [InlineData("mail a@b.cc.", "mail {link0:a@b.cc}.", "mailto:a@b.cc")]
    [InlineData("<<x>>", "{link0:[x]}", "#x")]
    [InlineData("<<x,the *x*>>", "{link0:the }{strong+link0:x}", "#x")]
    [InlineData("xref:#x[t]", "{link0:t}", "#x")]
    [InlineData("xref:o.adoc#_a_b[t] `_`", "{em+link0:t}", "o.adoc#_a_b")]
    [InlineData("link:x/_a_[t]", "{link0:t}", "x/_a_")]
    [InlineData("https://a.org/*b*[t]", "{link0:t}", "https://a.org/*b*")]
    [InlineData("link:++a_b++[t]", "{link0:t}", "a_b")]
    [InlineData("<<o.adoc#id,t>>", "{link0:t}", "o.adoc#id")]
    [InlineData("<<o#,t>>", "{link0:t}", "o.adoc")]
    [InlineData("xref:o.adoc#id[t]", "{link0:t}", "o.adoc#id")]
    [InlineData("xref:o.adoc[]", "{link0:o.adoc}", "o.adoc")]
    [InlineData("xref:o#[t]", "{link0:t}", "o.adoc")]
    [InlineData("xref:o[t]", "{link0:t}", "#o")]
    [InlineData("xref:a.html[t]", "{link0:t}", "a.html")]
    public void Links(string source, string shown, string url)
    {
        RenderDocument doc = Parse(source);

        Assert.Equal("Paragraph: " + shown, Of(doc));
        Assert.Equal(url, Assert.Single(doc.Blocks[0].Links).Url);
    }

    [Theory]
    [InlineData("\\http://a.com")]
    [InlineData("\"http://a.com\"")]
    [InlineData("\\a@b.cc")]
    [InlineData("ahttp://a.com")]
    public void Not_links(string source) => Assert.Empty(Parse(source).Blocks[0].Links);

    [Theory]
    [InlineData("<<_the_one>>\n\n== The *one*", "The one", "#_the_one")]
    [InlineData("<<The one>>\n\n== The one", "The one", "#_the_one")]
    [InlineData("<<i>>\n\n[[i,Label]]\n== H", "Label", "#i")]
    [InlineData("<<i>>\n\n[#i]\n.A title\n----\nx\n----", "A title", "#i")]
    [InlineData("<<i>>\n\n* [[i,Item]] x", "Item", "#i")]
    public void A_cross_reference_without_text_shows_the_targets(string source, string text, string url)
    {
        RenderBlock first = Parse(source).Blocks[0];

        Assert.Equal(text, RenderDump.Text(first, 0));
        Assert.Equal(url, Assert.Single(first.Links).Url);
        Assert.All(first.Runs[0].Cells, cell => Assert.Equal(0, cell.Offset));
    }

    [Fact]
    public void Every_cell_of_an_attribute_value_maps_the_reference()
    {
        RenderDocument doc = Parse(":v: ab\n\nx {v}.");

        Assert.Equal("x@8| @9|a@10|b@10|.@13", RenderDump.Cells(doc.Blocks[1], 0));
        Assert.Equal(3, SourceLength.Of(doc, doc.Blocks[1], doc.Blocks[1].Runs[0], 3));
    }

    [Fact]
    public void Markup_is_not_counted_in_offsets_and_is_recorded_as_spans()
    {
        RenderDocument doc = Parse("a *b* [x]`c`");

        Assert.Equal("a@0| @1|b@3+strong| @5|c@10+code", RenderDump.Cells(doc.Blocks[0], 0));
        Assert.Equal(
            new[] { "Strong 2..5 3..4 * *", "Code 6..12 10..11 [x]` `" },
            doc.Blocks[0].InlineSpans.Select(span => $"{span.Kind} {span.OuterStart}..{span.OuterEnd} {span.InnerStart}..{span.InnerEnd} {span.Opener} {span.Closer}"));
    }

    [Theory]
    [InlineData("a *bold* b", 4, 6, "*ol*")]
    [InlineData("a *bold* b", 0, 5, "a *bo*")]
    [InlineData("see http://a.com[the text] x", 21, 26, "http://a.com[text]")]
    public void A_copy_of_source_adds_the_cut_markup_again(string source, int start, int end, string expected) =>
        Assert.Equal(expected, AsciidocSyntax.Instance.CopySource(Parse(source), start, end));

    [Fact]
    public void A_copy_of_source_has_no_container_prefix_and_a_table_range_is_as_written()
    {
        Assert.Equal("text", AsciidocSyntax.Instance.CopySource(Parse("* text"), 2, 6));
        Assert.Equal("*b", AsciidocSyntax.Instance.CopySource(Parse("|===\n|*bc*\n|==="), 6, 8));
    }
}
