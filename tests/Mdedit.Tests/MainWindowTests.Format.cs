using Mdedit.Core.Editing;
using Mdedit.Tui;
using Terminal.Gui.Input;

namespace Mdedit.Tests;

/// <summary>
/// Bold and italic (Ctrl+B, Ctrl+I) and deleting a word (Ctrl+Backspace, Ctrl+W, Ctrl+Delete), in view mode and edit mode. In the texts
/// <c>¦</c> is the caret and <c>«</c> the other end of a selection. The keys are raised on the application, so that the view and the editor
/// see them first.
/// </summary>
public sealed partial class MainWindowTests
{
    private string Keys(string marked, bool source, string name, params Key[] keys)
    {
        string result = string.Empty;
        string text = marked.Replace("¦", string.Empty).Replace("«", string.Empty);
        int caret = marked.Replace("«", string.Empty).IndexOf('¦');
        int anchor = marked.Replace("¦", string.Empty).IndexOf('«');
        Run(
            Opened(name, text),
            60,
            14,
            (_, window) =>
            {
                if (source)
                {
                    window.NewKeyDownEvent(MainWindow.ModeKey);
                    window.Editor.PlaceCaret(caret, anchor < 0 ? null : anchor);
                }
                else
                {
                    window.View.PlaceCaret(caret, anchor < 0 ? null : anchor);
                }
            },
            (app, window) =>
            {
                foreach (Key key in keys)
                {
                    app.Keyboard.RaiseKeyDownEvent(key);
                }

                result = window.Editor.Buffer.Text;
                if (source)
                {
                    int at = window.Editor.CaretOffset;
                    result = result.Insert(at, "¦");
                    if (window.Editor.HasSelection)
                    {
                        int other = window.Editor.SelectionStart == at ? window.Editor.SelectionEnd + 1 : window.Editor.SelectionStart;
                        result = result.Insert(other, "«");
                    }
                }
            });
        return result;
    }

    [Theory]
    [InlineData("one «two¦ three\n", "one **two** three\n")]
    [InlineData("one ¦two« three\n", "one **two** three\n")]
    [InlineData("one tw¦o three\n", "one **two** three\n")]
    [InlineData("one two¦\n", "one **two**\n")]
    [InlineData("one **two¦**\n", "one two\n")]
    [InlineData("| a   | b   |\n| --- | --- |\n| ¦one | x   |\n", "| a       | b   |\n| ------- | --- |\n| **one** | x   |\n")]
    public void Ctrl_B_in_the_view_formats_the_selection_or_the_word(string before, string after)
    {
        Assert.Equal(after, Keys(before, source: false, "notes.md", Key.B.WithCtrl));
    }

    [Theory]
    [InlineData("one «two¦ three\n")]
    [InlineData("one ¦two« three\n")]
    [InlineData("one t¦wo three\n")]
    public void The_text_stays_selected_in_the_view_for_the_next_key(string before)
    {
        string plain = before.Replace("¦", string.Empty).Replace("«", string.Empty);
        Assert.Equal("one ***two*** three\n", Keys(before, source: false, "notes.md", Key.B.WithCtrl, Key.I.WithCtrl));
        Assert.Equal("one *two* three\n", Keys(before, source: false, "notes.md", Key.B.WithCtrl, Key.I.WithCtrl, Key.B.WithCtrl));
        Assert.Equal(plain, Keys(before, source: false, "notes.md", Key.B.WithCtrl, Key.B.WithCtrl));
        Assert.Equal("one **two** three\n", Keys(before, source: false, "notes.md", Key.B.WithCtrl, Key.I.WithCtrl, Key.Z.WithCtrl));
    }

    [Theory]
    [InlineData("one «two¦ three\n", "one **«two¦** three\n")]
    [InlineData("one ¦two« three\n", "one **¦two«** three\n")]
    [InlineData("one ¦\n", "one **¦**\n")]
    public void Ctrl_B_in_the_source_keeps_the_selection_and_the_caret(string before, string after)
    {
        Assert.Equal(after, Keys(before, source: true, "notes.md", Key.B.WithCtrl));
    }

    [Fact]
    public void Text_can_be_typed_between_the_marks_and_after_them()
    {
        Assert.Equal(
            "one **two** three¦\n",
            Keys("one ¦\n", source: true, "notes.md", [Key.B.WithCtrl, Key.T, Key.W, Key.O, Key.B.WithCtrl, Key.Space, .. "three".Select(c => new Key(c))]));
    }

    [Fact]
    public void A_place_without_a_word_is_refused_in_the_view()
    {
        Session session = Run(Opened("notes.md", "a  - b\n"), 60, 12,
            (_, window) => window.View.PlaceCaret(3, null),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.B.WithCtrl));
        Assert.Equal(InlineFormatter.NothingToFormat, MessageLeft(session.Screens[^1]));
        Assert.Equal("a  - b\n", session.Window.Editor.Buffer.Text);
    }

    [Theory]
    [InlineData("one two¦ three\n", "one  three\n")]
    [InlineData("one two ¦three\n", "one three\n")]
    [InlineData("one tw¦o\n", "one o\n")]
    [InlineData("one two¦\n", "one\n")]
    [InlineData("one **two¦**\n", "one\n")]
    [InlineData("one\ntwo ¦three\n", "one\nthree\n")]
    [InlineData("one «two¦ three\n", "one  three\n")]
    [InlineData("one\n\n¦two\n", "onetwo\n")]
    [InlineData("```\none\n¦two\n```\n", "```\nonetwo\n```\n")]
    [InlineData("| a | b |\n|---|---|\n| one | ¦x |\n", "| a | b |\n|---|---|\n| one | x |\n")]
    public void Ctrl_Backspace_and_Ctrl_W_in_the_view_delete_the_word_before(string before, string after)
    {
        Assert.Equal(after, Keys(before, source: false, "notes.md", Key.Backspace.WithCtrl));
        Assert.Equal(after, Keys(before, source: false, "notes.md", Key.W.WithCtrl));
    }

    [Theory]
    [InlineData("one ¦two three\n", "one three\n")]
    [InlineData("one ¦two\n", "one\n")]
    [InlineData("one¦\n\ntwo\n", "onetwo\n")]
    public void Ctrl_Delete_in_the_view_deletes_the_word_after(string before, string after)
    {
        Assert.Equal(after, Keys(before, source: false, "notes.md", Key.Delete.WithCtrl));
    }

    [Fact]
    public void Each_deleted_word_is_an_undo_step()
    {
        Assert.Equal("one\n", Keys("one two three¦\n", source: false, "notes.md", Key.W.WithCtrl, Key.W.WithCtrl));

        Assert.Equal("one two\n", Keys("one two three¦\n", source: false, "notes.md", Key.W.WithCtrl, Key.W.WithCtrl, Key.Z.WithCtrl));
    }

    [Theory]
    [InlineData("one two¦\n", "one x\n")]
    [InlineData("one **two¦**\n", "one x\n")]
    [InlineData("two¦\n", "x\n")]
    [InlineData("- two¦\n", "- x\n")]
    [InlineData("one two¦ three\n", "one x three\n")]
    public void A_word_typed_after_a_deleted_one_stands_apart(string before, string after)
    {
        Assert.Equal(after, Keys(before, source: false, "notes.md", Key.W.WithCtrl, Key.X));
    }

    [Fact]
    public void Read_mode_refuses_the_formats_and_Ctrl_W()
    {
        foreach (Key key in new[] { Key.B.WithCtrl, Key.I.WithCtrl, Key.W.WithCtrl })
        {
            Assert.Equal("one two\n", Keys("one two¦\n", source: false, "notes.md", MainWindow.ReadKey, key));
        }
    }
}
