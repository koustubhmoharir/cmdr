using Terminal.Gui.Input;

namespace Mdedit.Tests;

public sealed partial class MainWindowTests
{
    [Fact]
    public void Deleting_a_word_or_last_letter_retains_the_styled_space_for_retyping()
    {
        Assert.Equal("**one x**\n", Keys("**one two¦**\n", false, "notes.md", Key.CursorLeft, Key.W.WithCtrl, Key.X));
        Assert.Equal("**one x**\n", Keys("**one t¦**\n", false, "notes.md", Key.CursorLeft, Key.Backspace, Key.X));
    }

    [Fact]
    public void Arrow_and_deletion_use_the_current_stop_on_a_whitespace_only_line()
    {
        Assert.Equal("ab\n\n x\n\n# h", Keys("ab\n\n  ¦\n\n# h", false, "notes.md",
            Key.CursorLeft, Key.Delete, Key.X));
        Assert.Equal("ab\n\nx \n\n# h", Keys("ab\n\n  ¦\n\n# h", false, "notes.md",
            Key.CursorLeft, Key.Backspace, Key.X));
    }

    [Fact]
    public void Moving_within_live_spaces_retains_the_style()
    {
        Assert.Equal("**abc x**  def\n", Keys("**abc¦** def\n", false, "notes.md",
            Key.CursorLeft, Key.Space, Key.Space, Key.CursorLeft, Key.X));
    }

    [Fact]
    public void Editing_preserves_authored_html_and_escapes_new_angle_brackets()
    {
        const string source = "<span>keep</span> **abc¦** def\n";
        Assert.Equal("<span>keep</span> **abc \\<x** def\n", Keys(source, false, "notes.md",
            Key.CursorLeft, Key.Space, new Key('<'), Key.X));
    }

    [Theory]
    [InlineData("**")]
    [InlineData("_")]
    [InlineData("~~")]
    public void Styled_spaces_keep_affinity_until_navigation(string mark)
    {
        string initial = mark + "abc¦" + mark + " def\n";
        Assert.Equal(mark + "abc  xy" + mark + " def\n",
            Keys(initial, false, "notes.md", Key.CursorLeft, Key.Space, Key.Space, Key.X, Key.Y));
        Assert.Equal(mark + "abc" + mark + " x def\n",
            Keys(initial, false, "notes.md", Key.CursorLeft, Key.Space, Key.CursorRight, Key.X));
        Assert.Equal(mark + "abcx" + mark + " def\n",
            Keys(initial, false, "notes.md", Key.CursorLeft, Key.Space, Key.Backspace, Key.X));
    }

    [Fact]
    public void Nested_spaces_extend_exactly_the_active_formats()
    {
        const string source = "***abc¦*** def\n";
        Assert.Equal("***abc  xy*** def\n", Keys(source, false, "notes.md",
            Key.CursorLeft, Key.CursorLeft, Key.Space, Key.Space, Key.X, Key.Y));
        Assert.Equal("***abc** xy* def\n", Keys(source, false, "notes.md",
            Key.CursorLeft, Key.Space, Key.X, Key.Y));
    }

    [Fact]
    public void Undo_restores_the_live_space_and_allows_another_word()
    {
        Assert.Equal("**abc y** def\n", Keys("**abc¦** def\n", false, "notes.md",
            Key.CursorLeft, Key.Space, Key.X, Key.Z.WithCtrl, Key.Y));
    }

    [Fact]
    public void Explicit_bold_can_be_changed_after_a_live_space()
    {
        Assert.Equal("**abc** x def\n", Keys("**abc¦** def\n", false, "notes.md",
            Key.CursorLeft, Key.Space, Key.B.WithCtrl, Key.X));
    }
}

public sealed partial class AsciidocSessionTests
{
    [Fact]
    public void Save_removes_only_redundant_generated_widening()
    {
        const string source = "one *a* **keep**\n";
        Run((session, window, _) =>
        [
            () => window.NewKeyDownEvent(Key.E),
            () =>
            {
                window.View.PlaceCaret(6, null);
                window.App!.Keyboard.RaiseKeyDownEvent(new Key(Key.X));
                Assert.Equal("one **a**x **keep**\n", window.Editor.Buffer.Text);
                window.App.Keyboard.RaiseKeyDownEvent(new Key(Key.Backspace));
                Assert.Equal("one **a** **keep**\n", window.Editor.Buffer.Text);
                bool saved = false;
                session.Save(ok => saved = ok);
                Assert.True(saved);
                Assert.Equal(source, File.ReadAllText(session.Path));
                Assert.Equal(source, window.Editor.Buffer.Text);
                Assert.Equal(7, window.View.InsertionOffset);
                window.App.Keyboard.RaiseKeyDownEvent(new Key(Key.Z.WithCtrl));
                Assert.Equal("one **a** **keep**\n", window.Editor.Buffer.Text);
                Assert.Equal(9, window.View.InsertionOffset);
                window.App.Keyboard.RaiseKeyDownEvent(new Key(Key.Y.WithCtrl));
                Assert.Equal(source, window.Editor.Buffer.Text);
                Assert.Equal(7, window.View.InsertionOffset);
            },
        ], text: source);
    }

    [Theory]
    [InlineData("*one¦*", "*one  xy*")]
    [InlineData("_one¦_", "_one  xy_")]
    [InlineData("[.red]#one¦#", "[.red]#one  xy#")]
    public void Formatted_spaces_extend_the_existing_role(string initial, string expected)
    {
        Assert.Equal(expected + "\n", Edit(initial + "\n", Key.CursorLeft, Key.Space, Key.Space, Key.X, Key.Y));
    }
}
