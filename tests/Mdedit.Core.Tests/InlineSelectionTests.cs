using Mdedit.Core.Tests.Editing;

namespace Mdedit.Core.Tests;

public sealed class InlineSelectionTests
{
    [Theory]
    [InlineData("a **bold** z", 4, 8, "a  z", 2)]
    [InlineData("a **bold** z", 4, 11, "a z", 2)]
    [InlineData("a *word* z", 3, 7, "a  z", 2)]
    [InlineData("a [word](url) z", 3, 7, "a  z", 2)]
    [InlineData("a **bold** z", 2, 11, "a z", 2)]
    public void Deleting_formatted_text_removes_empty_markup(string source, int start, int end, string expected, int caret) =>
        Assert.Equal(new EditCase.Outcome(expected, caret), EditCase.Replace(source, start, end, ""));

    [Theory]
    [InlineData("a **bold** z", 4, 8, "x", "a x z", 3)]
    [InlineData("a [word](url) z", 3, 7, "x", "a x z", 3)]
    [InlineData("**bold** tail", 3, 5, "x", "**bxd** tail", 4)]
    [InlineData("**ab**cd", 3, 7, "x", "**ax**d", 4)]
    public void Replacing_formatted_text_preserves_surrounding_text(string source, int start, int end, string typed, string expected, int caret) =>
        Assert.Equal(new EditCase.Outcome(expected, caret), EditCase.Replace(source, start, end, typed));
}
