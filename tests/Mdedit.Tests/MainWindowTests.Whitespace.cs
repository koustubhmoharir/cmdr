using Terminal.Gui.Input;

namespace Mdedit.Tests;

public sealed partial class MainWindowTests
{
    [Fact]
    public void Whitespace_at_paragraph_edges_survives_navigation_and_undo()
    {
        Assert.Equal("a Some text.\n", Keys(" ¦Some text.\n", false, "notes.md", Key.CursorLeft, Key.A));
        Assert.Equal("Some text. a\n", Keys("Some text.¦\n", false, "notes.md", Key.Space, Key.CursorLeft, Key.CursorRight, Key.A));
        Assert.Equal("Some text.\n", Keys("Some text. ¦\n", false, "notes.md", Key.Backspace));
        Assert.Equal("Some text. \n", Keys("Some text. ¦\n", false, "notes.md", Key.Backspace, Key.Z.WithCtrl));
        Assert.Equal("Some text.\n", Keys(" ¦Some text.\n", false, "notes.md", Key.Backspace));
    }

    [Theory]
    [InlineData("- ¦[ ] t\n", "- [ ] qt\n")]
    [InlineData("- [ ] ¦t\n", "- [ ] qt\n")]
    public void A_task_box_takes_no_caret_and_no_selection(string marked, string expected)
    {
        Assert.Equal(expected, Keys(marked, false, "notes.md", Key.CursorLeft, Key.Q));
        Assert.Equal(expected, Keys(marked, false, "notes.md", Key.Home, Key.Q));
        Assert.Equal(expected, Keys(marked, false, "notes.md", Key.CursorLeft.WithShift, Key.Q));
    }

    [Fact]
    public void Ctrl_W_in_a_narrow_wrapped_paragraph_keeps_the_viewport_stable()
    {
        string text = string.Join(' ', Enumerable.Repeat("word", 35)) + "\n";
        int before = -1, after = -1;
        Session session = Run(Opened("notes.md", text), 20, 8,
            (_, window) => window.View.PlaceCaret(text.Length - 1, null),
            (_, window) => before = window.View.TopLine,
            (_, window) => window.NewKeyDownEvent(Key.W.WithCtrl),
            (_, window) => after = window.View.TopLine);
        Assert.Equal(before, after);
        Assert.True(before > 0);
        Assert.Equal(string.Join(' ', Enumerable.Repeat("word", 34)) + " \n", session.Window.Editor.Buffer.Text);
    }
}
