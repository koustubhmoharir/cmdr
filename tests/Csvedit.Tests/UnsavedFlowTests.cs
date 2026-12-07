using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Csvedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Csvedit.Tests;

/// <summary>
/// The unsaved-changes flow of the window: Ctrl+Q, Ctrl+O and Alt+L with a dirty document ask Save, Discard or Cancel (Save by default). Save saves
/// and then goes on only when the save succeeds; Discard goes on without writing; Cancel stays. Read back from the file, the window's state and the
/// picker's count.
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
    public void Ctrl_Q_with_changes_asks_and_Save_saves_then_quits()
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
                using var question = Question(app, "Save");
                app.Keyboard.RaiseKeyDownEvent(Key.Q.WithCtrl);
                question.Finish();
            },
            (_, window) => queue.WaitUntil(() => window.Stopped));

        Assert.Equal(Edited, WindowFixture.Read(file.Path));
        Assert.True(session.Window.Stopped);
    }

    [Fact]
    public void Ctrl_Q_with_changes_and_Discard_quits_without_writing()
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
                using var question = Question(app, "Discard");
                app.Keyboard.RaiseKeyDownEvent(Key.Q.WithCtrl);
                question.Finish();
            });

        Assert.Equal(Text, WindowFixture.Read(file.Path));
        Assert.True(session.Window.Stopped);
    }

    [Fact]
    public void Ctrl_Q_with_changes_and_Cancel_stays_with_the_edits()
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
                using var question = Question(app, "Cancel");
                app.Keyboard.RaiseKeyDownEvent(Key.Q.WithCtrl);
                question.Finish();
            });

        Assert.Equal(Text, WindowFixture.Read(file.Path));
        Assert.False(session.Window.Stopped);
        Assert.True(session.Window.Document.IsDirty);
        Assert.Equal("9", session.Window.Document.Rows.Fields(1)[0]);
    }

    [Fact]
    public void Ctrl_Q_without_changes_quits_without_a_question()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Q.WithCtrl));

        Assert.True(session.Window.Stopped);
    }

    [Fact]
    public void Ctrl_O_with_changes_and_Cancel_does_not_show_the_picker()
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
                using var question = Question(app, "Cancel");
                app.Keyboard.RaiseKeyDownEvent(Key.O.WithCtrl);
                question.Finish();
            });

        Assert.Equal(0, _fixture.PickerShown);
        Assert.True(session.Window.Document.IsDirty);
    }

    [Fact]
    public void Ctrl_O_with_changes_and_Save_saves_and_then_shows_the_picker()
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
                using var question = Question(app, "Save");
                app.Keyboard.RaiseKeyDownEvent(Key.O.WithCtrl);
                question.Finish();
            },
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy && window.Document.Index.Complete));

        Assert.Equal(Edited, WindowFixture.Read(file.Path));
        Assert.Equal(1, _fixture.PickerShown);
        Assert.False(session.Window.Document.IsDirty);
    }

    [Fact]
    public void Ctrl_O_with_changes_and_Discard_shows_the_picker_without_writing()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => EditSecondId(app),
            (app, _) =>
            {
                using var question = Question(app, "Discard");
                app.Keyboard.RaiseKeyDownEvent(Key.O.WithCtrl);
                question.Finish();
            });

        Assert.Equal(Text, WindowFixture.Read(file.Path));
        Assert.Equal(1, _fixture.PickerShown);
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
