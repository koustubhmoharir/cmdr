using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Csvedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Csvedit.Tests;

/// <summary>
/// The unsaved-changes flow of the window: Alt+L with a dirty document asks Save, Discard or Cancel (Save by default). Save saves and then goes on
/// only when the save succeeds; Discard goes on without writing; Cancel stays. Quitting and browsing are the host's: the window only asks the host,
/// and writes nothing. Read back from the file and the window's state, and the host's counts.
/// </summary>
[Collection("Terminal GUI")]
public sealed class UnsavedFlowTests : IDisposable
{
    private const string Text = "id,name\n1,Ann\n2,Bob\n3,Cy\n";

    // The second row's id is set to 9: the document is dirty.
    private const string Edited = "id,name\n1,Ann\n9,Bob\n3,Cy\n";

    private const string Title = "Unsaved changes";

    private readonly WindowFixture _fixture = new();

    [Fact]
    public void Ctrl_Q_with_changes_asks_the_host_to_quit_and_writes_nothing()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => EditSecondId(app),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Q.WithCtrl));

        Assert.Equal(Text, WindowFixture.Read(file.Path));
        Assert.Equal(1, session.Host.QuitCount);
        Assert.True(session.Window.Document.IsDirty);
        Assert.True(session.Editor.IsDirty);
    }

    [Fact]
    public void Ctrl_Q_without_changes_asks_the_host_to_quit()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Q.WithCtrl));

        Assert.Equal(1, session.Host.QuitCount);
    }

    [Fact]
    public void Alt_L_with_changes_and_Discard_reopens_with_the_new_layout_without_writing()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => EditSecondId(app),
            (app, window) =>
            {
                // The Layout dialog: one line to skip (the header line then reads as the first data row). OK asks the unsaved question.
                using var layout = new DialogWatch(app, "the Layout dialog", view => view is LayoutDialog, top =>
                {
                    ((LayoutDialog)top).SkipField.Text = "1";
                    DialogButtons.Press((LayoutDialog)top, "OK");
                });
                using var question = Question(app, "Discard");
                app.Keyboard.RaiseKeyDownEvent(MainWindow.LayoutKey);
                layout.Finish();
                question.Finish();
                queue.WaitUntil(() => window.Document.Index.Complete);
            });

        Assert.Equal(Text, WindowFixture.Read(file.Path));
        Assert.Equal(1, session.Window.Document.Layout.SkipLines);
        Assert.Equal(new[] { new[] { "2", "Bob" }, new[] { "3", "Cy" } }, WindowFixture.Rows(session.Window.Document));
        Assert.False(session.Window.Document.IsDirty);
    }

    [Fact]
    public void Alt_L_with_changes_and_Cancel_keeps_the_layout_and_the_edits()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => EditSecondId(app),
            (app, _) =>
            {
                using var layout = new DialogWatch(app, "the Layout dialog", view => view is LayoutDialog, top =>
                {
                    ((LayoutDialog)top).SkipField.Text = "1";
                    DialogButtons.Press((LayoutDialog)top, "OK");
                });
                using var question = Question(app, "Cancel");
                app.Keyboard.RaiseKeyDownEvent(MainWindow.LayoutKey);
                layout.Finish();
                question.Finish();
            });

        Assert.Equal(0, session.Window.Document.Layout.SkipLines);
        Assert.Equal("9", session.Window.Document.Rows.Fields(1)[0]);
        Assert.Equal(Text, WindowFixture.Read(file.Path));
    }

    // A watch for the unsaved-changes question that presses the button with the label.
    private static DialogWatch Question(IApplication app, string label) =>
        new(app, "the unsaved-changes question", view => view is Dialog { Title: Title }, top => DialogButtons.Press((Dialog)top, label));

    // Moves to the second row's id, and sets it to 9: a typed character replaces the value, and Enter commits.
    private static void EditSecondId(IApplication app)
    {
        app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
        app.Keyboard.RaiseKeyDownEvent(new Key('9'));
        app.Keyboard.RaiseKeyDownEvent(Key.Enter);
    }

    /// <inheritdoc/>
    public void Dispose() => _fixture.Dispose();
}
