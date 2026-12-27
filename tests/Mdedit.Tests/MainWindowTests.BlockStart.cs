using Terminal.Gui.Input;

namespace Mdedit.Tests;

public sealed partial class MainWindowTests
{
    [Theory]
    [InlineData("notes.md", "# ¦**bold**", "¦**bold**", "**qbold**")]
    [InlineData("notes.md", "# **¦bold**", "¦**bold**", "**qbold**")]
    [InlineData("notes.md", "## `¦code`", "¦`code`", "`qcode`")]
    [InlineData("notes.md", "- **¦bold**", "¦**bold**", "**qbold**")]
    public void Backspace_at_the_start_of_a_marked_block_takes_its_marker(string name, string marked, string expected, string typed)
    {
        Assert.Equal(expected.Replace("¦", ""), Keys(marked, false, name, Key.Backspace));
        Assert.Equal(typed, Keys(marked, false, name, Key.Backspace, Key.Q));
        Assert.Equal(marked.Replace("¦", ""), Keys(marked, false, name, Key.Backspace, Key.Z.WithCtrl));
    }

    [Fact]
    public void A_hard_break_in_an_empty_document_is_an_empty_line() =>
        Assert.Equal("\nx", Keys("¦", false, "notes.md", Key.Enter.WithShift, Key.X));

    [Fact]
    public void A_space_at_the_start_of_struck_text_goes_outside_its_marks() =>
        Assert.Equal("a  x~~old~~ b", Keys("a ~~¦old~~ b", false, "notes.md", Key.Space, Key.X));

    [Fact]
    public void Backspace_after_typing_a_list_marker_before_text_takes_the_marker() =>
        Assert.Equal("&", Keys("¦&", false, "notes.md", new Key('*'), Key.Space, Key.Backspace));
}
