using Shared.Core;

namespace Shared.Core.Tests.Files;

/// <summary>
/// One line of a gitignore file as a matcher: the syntax of gitignore(5), the letter cases, the string shapes that are chosen as fast paths, and
/// the general matcher that the shapes must agree with. The expected answers are those of gitignore(5) and of git.
/// </summary>
public class GlobPatternTests
{
    /// <summary>The paths that the fast paths and the general matcher are compared on, with and without case.</summary>
    private static readonly string[] Paths =
    [
        "bin", "a/bin", "bin/x", "Bin", "node_modules", "x/node_modules", "NODE_MODULES", "x.log", "a/x.log", ".log", "x.logs",
        "X.LOG", "docs/readme", "readme", "docs/readme/x", "build", "a/build", "x", "a*b", "a/b", "ab", "axxb", "a.tar.gz",
        "a.tar.gz.bak", "*.tar.gz", "a/c", "abc", "!bang", "#hash", "a[bc]",
    ];

    /// <summary>The gitignore cases: a line, a path, whether the path is a folder, and whether the line matches it.</summary>
    public static TheoryData<string, string, bool, bool> GitignoreCases()
    {
        var cases = new TheoryData<string, string, bool, bool>
        {
            // gitignore(5): a pattern with a slash in the middle is anchored; one without matches a name at any depth.
            { "doc/frotz/", "doc/frotz", true, true },
            { "doc/frotz/", "doc/frotz", false, false },
            { "doc/frotz/", "a/doc/frotz", true, false },
            { "frotz/", "frotz", true, true },
            { "frotz/", "a/frotz", true, true },
            { "frotz/", "frotz", false, false },
            { "/*.c", "cat-file.c", false, true },
            { "/*.c", "mozilla-sha1/sha1.c", false, false },
            { "*.c", "mozilla-sha1/sha1.c", false, true },
            { "/foo", "foo", false, true },
            { "/foo", "a/foo", false, false },
            { "foo/bar", "foo/bar", false, true },
            { "foo/bar", "x/foo/bar", false, false },

            // gitignore(5): ** forms.
            { "**/foo", "foo", false, true },
            { "**/foo", "a/foo", false, true },
            { "**/foo", "a/b/foo", true, true },
            { "**/foo", "foo/bar", false, false },
            { "**/foo/bar", "foo/bar", false, true },
            { "**/foo/bar", "x/y/foo/bar", false, true },
            { "**/foo/bar", "foo/bar/baz", false, false },
            { "abc/**", "abc/x", false, true },
            { "abc/**", "abc/x/y", false, true },
            { "abc/**", "abc", true, false },
            { "abc/**", "x/abc/y", false, false },
            { "a/**/b", "a/b", false, true },
            { "a/**/b", "a/x/b", false, true },
            { "a/**/b", "a/x/y/b", false, true },
            { "a/**/b", "a/xb", false, false },
            { "a/**/b", "b", false, false },
            { "a/**", "a/b/c", false, true },
            { "a/**", "a", true, false },
            { "**", "a/b/c", false, true },
            { "**", "anything", true, true },
            { "doc/**/", "doc/x", true, true },
            { "doc/**/", "doc/x", false, false },
            { "a/**b", "a/xb", false, true },
            { "a/**b", "a/x/b", false, false },
            { "**a", "dir/xa", false, true },

            // gitignore(5): wildcards do not cross a slash.
            { "foo/*", "foo/bar", false, true },
            { "foo/*", "foo/bar/baz", false, false },
            { "foo/*", "foo/bar/baz", true, false },
            { "foo/*", "foo", false, false },
            { "*.log", "x/y.log", false, true },
            { "*.log", "x.logs", false, false },
            { "*.log", ".log", false, true },
            { "a*b", "ab", false, true },
            { "a*b", "axxb", false, true },
            { "a*b", "a/b", false, false },
            { "*a*a*b", "xaxxab", false, true },
            { "*a*a*b", "xaxxa", false, false },
            { "?", "a", false, true },
            { "?", "ab", false, false },
            { "?", "a/b", false, true },
            { "a?c", "abc", false, true },
            { "a?c", "a/c", false, false },
            { "*", "x/y", false, true },
            { "*/", "x", true, true },
            { "*/", "x", false, false },

            // gitignore(5): bracket classes.
            { "[a-z]", "q", false, true },
            { "[a-z]", "5", false, false },
            { "[!a]", "b", false, true },
            { "[!a]", "a", false, false },
            { "[^a]", "b", false, true },
            { "[^a]", "a", false, false },
            { "[]a]", "]", false, true },
            { "[]a]", "a", false, true },
            { "[]a]", "b", false, false },
            { "[a-]", "-", false, true },
            { "a[", "a[", false, true },
            { "a[", "a", false, false },
            { "a[b", "a[b", false, true },

            // gitignore(5): escapes, and the spaces and carriage return at the end of a line.
            { "\\#notcomment", "#notcomment", false, true },
            { "\\!bang", "!bang", false, true },
            { "\\*literal", "*literal", false, true },
            { "\\*literal", "xliteral", false, false },
            { "name\\ ", "name ", false, true },
            { "name\\ ", "name", false, false },
            { "name   ", "name", false, true },
            { "name\r", "name", false, true },
            { "name \r", "name", false, true },
            { "\\\\", "\\", false, true },
            { "  #x", "  #x", false, true },
        };

        return cases;
    }

    [Theory]
    [MemberData(nameof(GitignoreCases))]
    public void A_gitignore_line_matches_as_gitignore_documents(string line, string path, bool isFolder, bool expected)
    {
        Assert.True(GlobPattern.TryParse(line, out GlobPattern? pattern), $"'{line}' should be a pattern");

        Assert.Equal(expected, pattern!.Matches(path, isFolder));
    }

    [Theory]
    [MemberData(nameof(GitignoreCases))]
    public void The_general_matcher_gives_the_same_answers_as_the_fast_paths(string line, string path, bool isFolder, bool expected)
    {
        Assert.True(GlobPattern.Parse(line, ignoreCase: false, fastPaths: false, allowNegation: true, out GlobPattern? general));

        Assert.Equal(expected, general!.MatchesGeneral(path, isFolder));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r")]
    [InlineData("#comment")]
    [InlineData("/")]
    [InlineData("//")]
    [InlineData("!")]
    [InlineData("!/")]
    public void A_blank_line_or_a_comment_holds_no_pattern(string line)
    {
        Assert.False(GlobPattern.TryParse(line, out GlobPattern? pattern));
        Assert.Null(pattern);
    }

    [Theory]
    [InlineData("foo", false, false, false)]
    [InlineData("foo/", false, true, false)]
    [InlineData("/foo", false, false, true)]
    [InlineData("foo/bar", false, false, true)]
    [InlineData("!foo", true, false, false)]
    [InlineData("!/foo/", true, true, true)]
    [InlineData("\\!foo", false, false, false)]
    [InlineData("**/foo", false, false, true)]
    public void The_negation_folder_and_anchoring_are_read_from_the_line(string line, bool negated, bool folderOnly, bool anchored)
    {
        Assert.True(GlobPattern.TryParse(line, out GlobPattern? pattern));

        Assert.Equal(negated, pattern!.Negated);
        Assert.Equal(folderOnly, pattern.FolderOnly);
        Assert.Equal(anchored, pattern.Anchored);
    }

    [Fact]
    public void A_negated_pattern_matches_like_its_plain_form()
    {
        Assert.True(GlobPattern.TryParse("!keep.txt", out GlobPattern? pattern));

        Assert.True(pattern!.Matches("keep.txt", false));
        Assert.True(pattern.Matches("a/keep.txt", false));
    }

    [Theory]
    [InlineData("bin")]
    [InlineData("node_modules")]
    [InlineData("*.log")]
    [InlineData("*")]
    [InlineData("docs/readme")]
    [InlineData("/build")]
    public void A_plain_name_and_a_star_suffix_take_the_fast_paths(string line)
    {
        Assert.True(GlobPattern.TryParse(line, out GlobPattern? pattern));

        Assert.True(pattern!.IsFastPath, $"'{line}' should be matched by a string operation");
    }

    [Theory]
    [InlineData("a?")]
    [InlineData("a*b")]
    [InlineData("[ab]")]
    [InlineData("**/x")]
    [InlineData("doc/**")]
    public void Other_patterns_take_the_general_matcher(string line)
    {
        Assert.True(GlobPattern.TryParse(line, out GlobPattern? pattern));

        Assert.False(pattern!.IsFastPath, $"'{line}' should be matched by the general matcher");
    }

    [Theory]
    [MemberData(nameof(FastPathLines))]
    public void The_fast_paths_and_the_general_matcher_agree_on_every_path(string line, bool ignoreCase)
    {
        Assert.True(GlobPattern.Parse(line, ignoreCase, fastPaths: true, allowNegation: true, out GlobPattern? fast));
        Assert.True(GlobPattern.Parse(line, ignoreCase, fastPaths: false, allowNegation: true, out GlobPattern? general));

        foreach (string path in Paths)
        {
            foreach (bool isFolder in new[] { false, true })
            {
                Assert.True(
                    fast!.Matches(path, isFolder) == general!.MatchesGeneral(path, isFolder),
                    $"'{line}' on '{path}' (folder {isFolder}, ignoreCase {ignoreCase}) differs between the fast path and the general matcher");
            }
        }
    }

    /// <summary>The lines whose fast paths are compared with the general matcher, each with both letter cases.</summary>
    public static TheoryData<string, bool> FastPathLines()
    {
        var data = new TheoryData<string, bool>();
        foreach (string line in new[] { "bin", "node_modules", "*.log", "*", "*.tar.gz", "docs/readme", "/build", "a*b", "bin/", "!x" })
        {
            data.Add(line, false);
            data.Add(line, true);
        }

        return data;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Letter_case_follows_the_parameter(bool ignoreCase)
    {
        GlobPattern.Parse("readme", ignoreCase, fastPaths: true, allowNegation: true, out GlobPattern? literal);
        GlobPattern.Parse("*.LOG", ignoreCase, fastPaths: true, allowNegation: true, out GlobPattern? suffix);
        GlobPattern.Parse("[a-c]x", ignoreCase, fastPaths: true, allowNegation: true, out GlobPattern? general);

        Assert.Equal(ignoreCase, literal!.Matches("README", false));
        Assert.Equal(ignoreCase, suffix!.Matches("x.log", false));
        Assert.Equal(ignoreCase, general!.Matches("BX", false));
        Assert.True(general.Matches("ax", false));
    }

    [Fact]
    public void A_star_run_that_fails_late_is_answered_without_exponential_work()
    {
        string path = new string('a', 5000);
        Assert.True(GlobPattern.TryParse("*a*a*a*a*a*a*a*a*a*a*a*a*a*a*a*a*a*a*a*a*b", out GlobPattern? pattern));

        Assert.False(pattern!.Matches(path, false));
    }

    [Fact]
    public void A_very_deep_path_is_matched_without_deep_recursion()
    {
        string path = string.Join('/', Enumerable.Repeat("a", 20000)) + "/x";
        Assert.True(GlobPattern.TryParse("**/x", out GlobPattern? found));
        Assert.True(GlobPattern.TryParse("**/y", out GlobPattern? missing));

        Assert.True(found!.Matches(path, false));
        Assert.False(missing!.Matches(path, false));
    }

    [Fact]
    public void A_question_mark_and_a_class_never_match_a_slash_between_names()
    {
        Assert.True(GlobPattern.TryParse("a?b", out GlobPattern? question));
        Assert.True(GlobPattern.TryParse("a[/]b", out GlobPattern? bracket));

        Assert.False(question!.Matches("a/b", false));
        Assert.False(bracket!.Matches("a/b", false));
    }
}
