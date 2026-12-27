using Terminal.Gui.Input;

namespace Mdedit.Tests;

public sealed partial class MainWindowTests
{
    [Theory]
    [InlineData("notes.adoc", "one *x*¦", "one ")]
    [InlineData("notes.adoc", "* one `x`¦", "* one ")]
    [InlineData("notes.adoc", "== one *x*¦", "== one ")]
    [InlineData("notes.md", "one **x**¦", "one ")]
    [InlineData("notes.md", "one **x*¦*", "one ")]
    [InlineData("notes.md", "- one [z](u¦rl)", "- one ")]
    public void A_caret_in_markup_that_ends_a_block_stays_in_that_block(string name, string marked, string deleted)
    {
        const string next = "\n\nAfter.";
        string typed = Keys(marked + next, false, name, Key.Q);
        Assert.EndsWith(next, typed);
        Assert.Contains('q', typed);
        Assert.Equal(deleted + next, Keys(marked + next, false, name, Key.Backspace));
    }
}
