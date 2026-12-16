using Shared.Core;

namespace Shared.Core.Tests.Text;

/// <summary>
/// <see cref="FuzzyMatch"/>: the subsequence matching of words, smart case, the ranking that follows fzf's bonuses, the positions of the best
/// alignment, and the greedy scan for long candidates. Each candidate is a path relative to the search folder, and its name starts after the last
/// <c>/</c>.
/// </summary>
public sealed class FuzzyMatchTests
{
    [Fact]
    public void Match_FindsTheWordAsASubsequenceAcrossSeparators()
    {
        FuzzyResult result = Match("abc", "a/b/c.txt");

        Assert.Equal([0, 2, 4], result.Positions);
    }

    [Fact]
    public void Match_NeedsEveryWordToMatch()
    {
        Assert.True(Matches("foo txt", "foo.txt"));
        Assert.False(Matches("foo zzz", "foo.txt"));
    }

    [Fact]
    public void Match_WordsCanSpanFolderAndName()
    {
        Assert.True(Matches("src read", "src/readme.md"));
    }

    [Fact]
    public void Match_KeepsTheOrderOfTheCharacters()
    {
        Assert.False(Matches("ba", "ab"));
    }

    [Fact]
    public void Match_NoCharactersInCommon_IsNoMatch()
    {
        Assert.False(FuzzyMatch.TryMatch("xyz", "abc", 0, out FuzzyResult? result));
        Assert.Null(result);
    }

    [Fact]
    public void EmptyQuery_MatchesNothing()
    {
        Assert.False(FuzzyMatch.TryMatch(FuzzyQuery.Parse("   "), "a.txt", 0, out _));
        Assert.False(FuzzyMatch.TryMatch(FuzzyQuery.Parse(""), "a.txt", 0, out _));
        Assert.False(FuzzyMatch.TryMatch("", "a.txt", 0, out _));
        Assert.True(FuzzyQuery.Parse("  ").IsEmpty);
    }

    [Fact]
    public void Parse_SplitsOnSpacesAndDropsEmptyWords()
    {
        FuzzyQuery query = FuzzyQuery.Parse("  foo   Bar ");

        Assert.Equal(["foo", "Bar"], query.Words.Select(word => word.Text));
        Assert.Equal([false, true], query.Words.Select(word => word.CaseSensitive));
    }

    [Fact]
    public void SmartCase_LowerCaseWordIgnoresCase()
    {
        Assert.True(Matches("readme", "README.md"));
    }

    [Fact]
    public void SmartCase_WordWithAnUpperCaseLetterMatchesOnlyThatCase()
    {
        Assert.False(Matches("ReadMe", "readme.md"));
        Assert.True(Matches("ReadMe", "ReadMe.md"));
        Assert.False(Matches("ReadMe", "ReadMe.md".ToLowerInvariant()));
    }

    [Fact]
    public void Ranking_ConsecutiveBeatsScattered()
    {
        int consecutive = Score("foo", "foo.txt");
        int scattered = Score("foo", "f_o_o.txt");

        Assert.True(consecutive > scattered, $"foo.txt scored {consecutive}, f_o_o.txt scored {scattered}.");
    }

    [Fact]
    public void Ranking_StartOfASegmentBeatsTheMiddle()
    {
        int start = Score("bar", "x/bar.cs");
        int middle = Score("bar", "x/foobar.cs");

        Assert.True(start > middle, $"bar.cs scored {start}, foobar.cs scored {middle}.");
    }

    [Fact]
    public void Ranking_CamelCaseHumpBeatsAPlainLetter()
    {
        int hump = Score("fb", "FooBar.cs");
        int plain = Score("fb", "fxxb.cs");

        Assert.True(hump > plain, $"FooBar.cs scored {hump}, fxxb.cs scored {plain}.");
    }

    [Fact]
    public void Ranking_NameBeatsDirectories()
    {
        int name = Score("abc", "x/abc.txt");
        int folders = Score("abc", "a/b/c.txt");

        Assert.True(name > folders, $"x/abc.txt scored {name}, a/b/c.txt scored {folders}.");
    }

    [Fact]
    public void Ranking_FirstCharacterOnASegmentStartBeatsItsMiddle()
    {
        int segmentStart = Score("c", "x/c.txt");
        int middle = Score("c", "xc.txt");

        Assert.True(segmentStart > middle, $"x/c.txt scored {segmentStart}, xc.txt scored {middle}.");
    }

    [Fact]
    public void Positions_TheFirstMatchAtTheStartKeepsItsBoundaryBonus()
    {
        // fzf's rules: [0, 4] is the "a" at the start, 16 + 2 x 10 = 36, less 3 - 1 - 1 for the three skipped characters "_xa", plus 16
        // for the "b", which has no bonus after "a": 47. [3, 4] is the "a" without a bonus, 16, plus 16 + 4 for the run: 36.
        // So [0, 4] is the best alignment.
        FuzzyResult result = Match("ab", "a_xab");

        Assert.Equal([0, 4], result.Positions);
    }

    [Fact]
    public void Positions_ALaterRunWinsWhenItStartsAtASegment()
    {
        // Candidate "xa.....b/ab" (five dots), name "ab" at index 9.
        // The early alignment [1, 7]: "a" at 1 has no bonus, so 16. The gap of five characters costs -3 - 4 = -7. "b" at 7 follows
        // "." (bonus 8), so 16 + 8. Total 16 - 7 + 24 = 33.
        // The later alignment [9, 10]: "a" follows "/" (bonus 9, doubled to 18), so 16 + 18 = 34. "b" continues the run with its bonus
        // raised to the run's first bonus of 9, so 16 + 9 = 25. Total 59, which beats 33.
        FuzzyResult result = Match("ab", "xa.....b/ab");

        Assert.Equal([9, 10], result.Positions);
    }

    [Fact]
    public void Positions_ReportTheCamelCaseHumps()
    {
        FuzzyResult result = Match("fb", "FooBar.cs");

        Assert.Equal([0, 3], result.Positions);
    }

    [Fact]
    public void Positions_AreSortedAndDistinctAcrossWords()
    {
        FuzzyResult overlapping = Match("oo oo", "foo");
        Assert.Equal([1, 2], overlapping.Positions);

        FuzzyResult apart = Match("o r", "foo/bar");
        Assert.Equal([1, 6], apart.Positions);
    }

    [Fact]
    public void Score_IsTheSumOfTheWords()
    {
        int together = Score("foo bar", "foo/bar.txt");
        int foo = Score("foo", "foo/bar.txt");
        int bar = Score("bar", "foo/bar.txt");

        Assert.Equal(foo + bar, together);
    }

    [Fact]
    public void LongCandidate_UsesTheGreedyScanAndStillGivesPositions()
    {
        string candidate = new string('x', 1100) + "ab";

        FuzzyResult result = Match("ab", candidate);

        Assert.Equal([1100, 1101], result.Positions);
    }

    [Fact]
    public void LongCandidate_WithoutAMatch_IsNoMatch()
    {
        string candidate = new string('x', 1100) + "a";

        Assert.False(Matches("ab", candidate));
    }

    [Fact]
    public void LongCandidate_NameRuleStillApplies()
    {
        string candidate = new string('d', 1100) + "/abc.txt";

        FuzzyResult result = Match("abc", candidate);

        Assert.Equal([1101, 1102, 1103], result.Positions);
        Assert.True(result.Score > 0);
    }

    private static int NameStart(string candidate) => candidate.LastIndexOf('/') + 1;

    private static bool Matches(string query, string candidate) => FuzzyMatch.TryMatch(query, candidate, NameStart(candidate), out _);

    private static FuzzyResult Match(string query, string candidate)
    {
        Assert.True(FuzzyMatch.TryMatch(query, candidate, NameStart(candidate), out FuzzyResult? result), $"'{query}' should match '{candidate}'.");
        return result!;
    }

    private static int Score(string query, string candidate) => Match(query, candidate).Score;
}
