using Shared.Core;

namespace Shared.Core.Tests.Files;

/// <summary>
/// The comma-separated globs of the find row's include and exclude fields: how the text is split, the globs' anchoring, whether an entry or an
/// ancestor folder is included, and the examples the design gives for the two fields.
/// </summary>
public class GlobListTests
{
    [Fact]
    public void An_empty_text_holds_no_glob()
    {
        Assert.True(GlobList.Parse("").IsEmpty);
        Assert.True(GlobList.Parse(" , ,  ").IsEmpty);
    }

    [Fact]
    public void Items_are_split_at_commas_and_trimmed()
    {
        GlobList list = GlobList.Parse("  *.cs ,docs/**,  , *.md  ");

        Assert.False(list.IsEmpty);
        Assert.True(list.MatchesEntry("a.cs", false));
        Assert.True(list.MatchesEntry("docs/x.txt", false));
        Assert.True(list.MatchesEntry("readme.md", false));
        Assert.False(list.MatchesEntry("a.txt", false));
    }

    [Fact]
    public void A_comma_inside_brackets_does_not_split_the_glob()
    {
        GlobList list = GlobList.Parse("file[a,b].txt, z");

        Assert.True(list.MatchesEntry("filea.txt", false));
        Assert.True(list.MatchesEntry("file,.txt", false));
        Assert.True(list.MatchesEntry("fileb.txt", false));
        Assert.False(list.MatchesEntry("file.txt", false));
        Assert.True(list.MatchesEntry("z", false));
    }

    [Fact]
    public void An_escaped_comma_does_not_split_the_glob()
    {
        GlobList list = GlobList.Parse("a\\,b, c");

        Assert.True(list.MatchesEntry("a,b", false));
        Assert.True(list.MatchesEntry("c", false));
    }

    [Fact]
    public void A_leading_bang_is_an_ordinary_character_here()
    {
        GlobList list = GlobList.Parse("!old");

        Assert.True(list.MatchesEntry("!old", false));
        Assert.False(list.MatchesEntry("old", false));
    }

    [Fact]
    public void A_glob_that_starts_with_a_hash_is_no_glob()
    {
        Assert.True(GlobList.Parse("#notes").IsEmpty);
    }

    [Fact]
    public void A_glob_without_a_slash_matches_a_name_at_any_depth()
    {
        GlobList list = GlobList.Parse("node_modules");

        Assert.True(list.MatchesEntry("node_modules", true));
        Assert.True(list.MatchesEntry("a/b/node_modules", true));
        Assert.False(list.MatchesEntry("node_modules/x", false));
    }

    [Fact]
    public void A_glob_with_a_slash_is_anchored_to_the_searched_folder()
    {
        GlobList list = GlobList.Parse("/top.txt");

        Assert.True(list.MatchesEntry("top.txt", false));
        Assert.False(list.MatchesEntry("sub/top.txt", false));
    }

    [Fact]
    public void Exclude_matches_the_entry_itself_by_its_kind()
    {
        GlobList list = GlobList.Parse("build/");

        Assert.True(list.MatchesEntry("build", true));
        Assert.False(list.MatchesEntry("build", false));
    }

    [Theory]
    [InlineData("src", "src/a/b.cs", true)]
    [InlineData("src", "a/src/b.cs", true)]
    [InlineData("src", "srcx/a.cs", false)]
    [InlineData("src/", "src/a.cs", true)]
    [InlineData("src/", "src", false)]
    [InlineData("docs/**", "docs/readme.md", true)]
    [InlineData("docs/**", "docs/a/b.txt", true)]
    [InlineData("docs/**", "docs", false)]
    [InlineData("docs/**", "other/docs/x.md", false)]
    [InlineData("*.cs", "a/b/c.cs", true)]
    [InlineData("*.cs", "a/b/c.txt", false)]
    [InlineData("*.cs", "a.cs/x.txt", true)]
    [InlineData("/top.txt", "top.txt", true)]
    [InlineData("/top.txt", "sub/top.txt", false)]
    public void A_file_is_included_when_it_or_an_ancestor_folder_matches(string glob, string file, bool expected)
    {
        Assert.Equal(expected, GlobList.Parse(glob).IncludesFile(file));
    }

    [Fact]
    public void The_design_examples_for_the_include_field_hold_together()
    {
        // Files to include: "*.cs, docs/**" includes C# files at any depth and everything under docs, and nothing else.
        GlobList include = GlobList.Parse("*.cs, docs/**");

        Assert.True(include.IncludesFile("app/Program.cs"));
        Assert.True(include.IncludesFile("docs/guide/intro.md"));
        Assert.False(include.IncludesFile("app/readme.md"));
        Assert.False(include.IncludesFile("app/docs"));
    }

    [Fact]
    public void The_design_examples_for_the_exclude_field_hold_together()
    {
        // Files to exclude: "build/, *.min.js" leaves out a build folder at any depth and minified scripts, and nothing else.
        GlobList exclude = GlobList.Parse("build/, *.min.js");

        Assert.True(exclude.MatchesEntry("build", true));
        Assert.True(exclude.MatchesEntry("web/build", true));
        Assert.True(exclude.MatchesEntry("web/app.min.js", false));
        Assert.False(exclude.MatchesEntry("web/build", false));
        Assert.False(exclude.MatchesEntry("web/app.js", false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Letter_case_follows_the_parameter(bool ignoreCase)
    {
        GlobList list = GlobList.Parse("README.md", ignoreCase);

        Assert.Equal(ignoreCase, list.MatchesEntry("readme.md", false));
        Assert.True(list.MatchesEntry("README.md", false));
    }
}
