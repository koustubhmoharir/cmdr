using Shared.Core;

namespace Shared.Core.Tests.Search;

/// <summary>
/// The required literal of a regex. Each expected value is written out from the rules in the design: the longest run of
/// literal characters at top level that is not optional, the first one on a tie, or null when the rules give up.
/// </summary>
public class RegexLiteralTests
{
    [Theory]
    [InlineData("abc", "abc")]
    [InlineData("a", "a")]
    [InlineData("ab", "ab")]
    [InlineData("", null)]
    [InlineData("[A-Z][a-z]+Exception", "Exception")]
    [InlineData(@"\w+_t\b", "_t")]
    [InlineData("foo|bar", null)]
    [InlineData("(a|b)c", null)]
    [InlineData("colou?r", "colo")]
    [InlineData("ab+c", "ab")]
    [InlineData("(?i)abc", null)]
    [InlineData("a(?-i:b)c", null)]
    [InlineData("(?#comment)abc", null)]
    [InlineData(@"a\.b", "a.b")]
    [InlineData(@"\d+px", "px")]
    [InlineData("x{2}y", "x")]
    [InlineData(@"^\s*public\s+class", "public")]
    [InlineData("a?", null)]
    [InlineData("a*b", "b")]
    [InlineData("ab*c", "a")]
    [InlineData("abc{0,2}", "ab")]
    [InlineData("abc{1,2}", "abc")]
    [InlineData("abc{1}d", "abc")]
    [InlineData("x{0}y", "y")]
    [InlineData("ab{2,}c", "ab")]
    [InlineData("abc{x", "ab")]
    [InlineData("a{,3}", ",3}")]
    [InlineData("(ab)c", "c")]
    [InlineData("(?:ab)c", "c")]
    [InlineData("a(?=b)c", "a")]
    [InlineData("[abc]x", "x")]
    [InlineData("[^a]bc", "bc")]
    [InlineData("[]x]y", null)]
    [InlineData("[a-z-[aeiou]]x", null)]
    [InlineData(@"\p{Lu}abc", "abc")]
    [InlineData(@"\x41bcd", "bcd")]
    [InlineData(@"\u0041xyz", "xyz")]
    [InlineData(@"\1abc", "abc")]
    [InlineData(@"\0xyz", "xyz")]
    [InlineData(@"\k<n>abc", "abc")]
    [InlineData(@"a\tbc", "bc")]
    [InlineData(@"\_x", null)]
    [InlineData("a# b", "a# b")]
    [InlineData(@"a\ b", "a b")]
    [InlineData(@"^\d{3}-\d{4}$", "-")]
    [InlineData(@"\s+#\s*TODO", "TODO")]
    [InlineData("x+?yz", "yz")]
    [InlineData("a*+", null)]
    [InlineData(@"\bfoo\b", "foo")]
    [InlineData("é+x", "é")]
    [InlineData(@"\é", null)]
    [InlineData(@"ab\", null)]
    [InlineData("(ab", null)]
    [InlineData("ab)", null)]
    [InlineData("a[b", null)]
    public void Required_literal_follows_the_rules(string pattern, string? expected)
    {
        Assert.Equal(expected, RegexLiteral.Required(pattern));
    }

    [Fact]
    public void A_null_pattern_throws()
    {
        Assert.Throws<ArgumentNullException>(() => RegexLiteral.Required(null!));
    }
}
