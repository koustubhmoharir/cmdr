using Mdedit.Core.Render;
using static Mdedit.Core.Tests.Asciidoc.AdocDump;

namespace Mdedit.Core.Tests.Asciidoc;

/// <summary>The explicit ids and the ids Asciidoctor makes for sections.</summary>
public sealed class AsciidocAnchorTests
{
    private static string Anchors(string source) =>
        string.Join(" ", AsciidocSyntax.Instance.Anchors(Parse(source)).Select(anchor => $"{anchor.Anchor}@{anchor.Start}"));

    [Theory]
    [InlineData("= Doc\n\n== Some Title", "_some_title@7")]
    [InlineData("== A\n\n== A\n\n== A", "_a@0 _a_2@6 _a_3@12")]
    [InlineData("== A & B... (C) `x`-y.z", "_a_b_x_y_z@0")]
    [InlineData(":idprefix:\n:idseparator: -\n\n== A b", "a-b@28")]
    [InlineData(":sectids!:\n\n== A", "")]
    [InlineData("[discrete]\n== D", "_d@11")]
    [InlineData("[[x]]\n== A", "x@6")]
    [InlineData("[#x.role]\n== A", "x@10")]
    [InlineData("[id=x]\ntext", "x@7")]
    [InlineData("== A [[x]]", "x@0")]
    [InlineData("a [[x]] b\n\n[#y]#z#", "x@0 y@11")]
    [InlineData("[bibliography]\n* [[[b]]] c", "b@17")]
    [InlineData("anchor:x[] a", "x@0")]
    public void Anchors_of(string source, string expected) => Assert.Equal(expected, Anchors(source));
}
