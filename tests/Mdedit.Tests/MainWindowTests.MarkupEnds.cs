using Mdedit.Tui;
using Terminal.Gui.Input;

namespace Mdedit.Tests;

/// <summary>Editing in view mode where the markup closes after the last shown character: a new line's text, and a pipe in a code of a cell.</summary>
public sealed partial class MainWindowTests
{
    [Theory]
    [InlineData("ab `c`\n")]
    [InlineData("ab **c**\n")]
    public void Text_typed_after_Enter_behind_closing_marks_starts_a_paragraph(string text)
    {
        var shown = new List<string>();
        Session session = Run(
            Opened("notes.md", text),
            40,
            12,
            (_, window) => window.View.PlaceCaret(Index(text, "c") + 1, null),
            (_, window) => window.NewKeyDownEvent(Key.Enter),
            (app, window) =>
            {
                app.Keyboard.RaiseKeyDownEvent(new Key('d'));
                Assert.Equal(text + "\nd\n", window.Editor.Buffer.Text);
                app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl);
                Assert.Equal(text + "\n\n", window.Editor.Buffer.Text);
                app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl);
                Assert.Equal(text, window.Editor.Buffer.Text);
            },
            (_, window) => window.View.PlaceCaret(Index(text, "c") + 1, null),
            (_, window) => window.NewKeyDownEvent(Key.Enter),
            (app, window) =>
            {
                AnswerInlineCode(app, "e", shown);
                Assert.Equal(text + "\n`e`\n", window.Editor.Buffer.Text);
                app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl);
                Assert.Equal(text + "\n\n", window.Editor.Buffer.Text);
                app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl);
            });

        Assert.Equal(text, session.Window.Editor.Buffer.Text);
    }

    [Fact]
    public void A_pipe_typed_in_a_code_of_a_cell_is_escaped_and_is_one_undo_step()
    {
        const string text = "| h |\n|---|\n| `ab` |\n";
        Run(
            Opened("notes.md", text),
            40,
            12,
            (_, window) => window.View.PlaceCaret(Index(text, "b"), null),
            (app, window) =>
            {
                app.Keyboard.RaiseKeyDownEvent(new Key('|'));
                Assert.Equal("| h |\n|---|\n| `a\\|b` |\n", window.Editor.Buffer.Text);
                app.Keyboard.RaiseKeyDownEvent(Key.Backspace);
                Assert.Equal(text, window.Editor.Buffer.Text);
                app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl);
                Assert.Equal("| h |\n|---|\n| `a\\|b` |\n", window.Editor.Buffer.Text);
                app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl);
                Assert.Equal(text, window.Editor.Buffer.Text);
            });
    }
}
