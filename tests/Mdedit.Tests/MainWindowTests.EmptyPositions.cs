using Terminal.Gui.Input;

namespace Mdedit.Tests;

public sealed partial class MainWindowTests
{
    private const string CommentLine = "**Comment:**";
    private const string EmptyParagraphMarkdown = CommentLine + "\n\n### 5. A suggested empty text gives different blanks\n\n**Workbook:**\n";

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void EmptyParagraph_placement_source_and_typing(string nl)
    {
        string source = EmptyParagraphMarkdown.Replace("\n", nl);
        Session session = Run(Opened("notes.md", source), 80, 12,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key(Key.End)),
            (_, w) => w.NewKeyDownEvent(Key.Enter),
            (_, w) => Assert.Equal(source.Insert(CommentLine.Length, nl + nl), w.Editor.Buffer.Text),
            (_, w) => w.NewKeyDownEvent(Key.E.WithAlt));
        Assert.Equal(CommentLine.Length + 2 * nl.Length, session.Window.Editor.CaretOffset);
        Assert.Contains("Comment:", session.Screens[2].Line(0));
        Assert.DoesNotContain("5.", session.Screens[2].Line(1));
        Assert.Contains("5.", session.Screens[2].Line(3));

        Session typed = Run(Opened("notes.md", source), 80, 12,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key(Key.End)),
            (_, w) => w.NewKeyDownEvent(Key.Enter),
            (_, w) => w.NewKeyDownEvent(new Key('x')));
        Assert.Equal(source.Insert(CommentLine.Length, nl + nl + "x"), typed.Window.Editor.Buffer.Text);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void EmptyParagraph_movement_and_revert(string nl)
    {
        string source = EmptyParagraphMarkdown.Replace("\n", nl);
        foreach (var key in new[] { Key.CursorUp, Key.CursorDown, Key.Backspace, Key.Z.WithCtrl })
        {
            Session session = Run(Opened("notes.md", source), 80, 12,
                (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key(Key.End)),
                (_, w) => w.NewKeyDownEvent(Key.Enter),
                (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key(key)));
            if (key == Key.Backspace || key == Key.Z.WithCtrl)
            {
                Assert.Equal(source, session.Window.Editor.Buffer.Text);
                Assert.Equal(CommentLine.Length, session.Window.View.InsertionOffset);
            }
            else
            {
                Assert.Null(session.Window.View.Pending);
                string changed = source.Insert(CommentLine.Length, nl + nl);
                Assert.Equal(changed, session.Window.Editor.Buffer.Text);
                if (key == Key.CursorUp)
                    Assert.Equal(CommentLine.Length, session.Window.View.InsertionOffset);
                else
                    Assert.InRange(session.Window.View.CursorOffset, changed.IndexOf("5.", StringComparison.Ordinal),
                        changed.IndexOf("blanks", StringComparison.Ordinal) + "blanks".Length);
            }
        }
    }
}
