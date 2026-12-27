using Shared.Core;

namespace Shared.Core.Tests.Archives;

/// <summary>The name and link-target rules, and the names of extracted folders.</summary>
public class ArchivePathTests
{
    [Theory]
    [InlineData("a/b/c.txt", "a", "b", "c.txt")]
    [InlineData("./a//b/./c", "a", "b", "c")]
    [InlineData("a/", "a")]
    public void Parse_KeepsTheParts(string name, params string[] parts)
    {
        ArchivePath.Parsed parsed = ArchivePath.Parse(name, backslashSeparates: false);

        Assert.Null(parsed.Refusal);
        Assert.Equal(parts, parsed.Parts);
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("a/../../b")]
    [InlineData("a/..")]
    [InlineData("/etc/passwd")]
    [InlineData("C:/x")]
    [InlineData("bad\0name")]
    public void Parse_RefusesAnAbsoluteOrEscapingName(string name)
    {
        Assert.NotNull(ArchivePath.Parse(name, backslashSeparates: false).Refusal);
    }

    [Fact]
    public void Parse_BackslashSeparatesFoldersOnlyInAZip()
    {
        Assert.Equal(new[] { "foo", "bar", "x.txt" }, ArchivePath.Parse("foo\\bar\\x.txt", backslashSeparates: true).Parts);
        Assert.NotNull(ArchivePath.Parse("..\\x", backslashSeparates: true).Refusal);
    }

    [Fact]
    public void Parse_DotOnlyNameHasNoPartsAndNoRefusal()
    {
        ArchivePath.Parsed parsed = ArchivePath.Parse("./", backslashSeparates: false);

        Assert.Null(parsed.Refusal);
        Assert.Empty(parsed.Parts);
    }

    [Theory]
    [InlineData("x", 0, null)]
    [InlineData("../x", 0, "points outside the extracted folder")]
    [InlineData("../x", 1, null)]
    [InlineData("a/b/../../../x", 9, "points to '..' after another part")]
    [InlineData("a/../b", 5, "points to '..' after another part")]
    [InlineData("../../x", 1, "points outside the extracted folder")]
    [InlineData("/abs", 3, "points to an absolute path")]
    [InlineData("", 0, "has no target")]
    public void LinkTargetProblem_AllowsOnlyTargetsInsideTheTree(string target, int depth, string? expected)
    {
        Assert.Equal(expected, ArchivePath.LinkTargetProblem(target, backslashSeparates: false, depth));
    }

    [Fact]
    public void LinkTargetProblem_ReadsBackslashesAsSeparatorsInAZip()
    {
        Assert.Equal("points outside the extracted folder", ArchivePath.LinkTargetProblem("..\\x", backslashSeparates: true, depth: 0));
        // Without the zip rule a backslash is part of a name, so this target is one ordinary file name.
        Assert.Null(ArchivePath.LinkTargetProblem("..\\x", backslashSeparates: false, depth: 0));
    }

    [Theory]
    [InlineData("foo-1.2.zip", "foo-1.2")]
    [InlineData("foo.tar.gz", "foo")]
    [InlineData("foo.tgz", "foo")]
    [InlineData("foo.tar", "foo")]
    [InlineData("x.tar.bz2", "x")]
    [InlineData("x.txz", "x")]
    [InlineData("x.tbz2", "x")]
    [InlineData("x.tzst", "x")]
    [InlineData("x.7z", "x")]
    [InlineData("x.rar", "x")]
    [InlineData("a.b.c.zip", "a.b.c")]
    [InlineData(".zip", ".zip")]
    [InlineData("README", "README")]
    public void ArchiveNames_Stem_DropsTheArchiveExtension(string fileName, string expected)
    {
        Assert.Equal(expected, ArchiveNames.Stem(fileName));
    }
}
