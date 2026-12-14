using Csvedit.Core.Document;
using Csvedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Csvedit.Tests;

/// <summary>
/// The consolidation that makes room for more edits, with a tiny overlay budget so that every edit needs one: the message while it runs, the
/// rows after it, and a save that writes the same bytes as it would without a consolidation.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ConsolidationTests : IDisposable
{
    private const string Text = "id,name\n1,Ann\n2,Bob\n3,Cy\n";

    // A budget of one byte: any overlay is over it, so each edit asks for a consolidation.
    private static readonly DocumentOptions TinyBudget = new() { OverlayBudgetBytes = 1 };

    private readonly WindowFixture _fixture = new();

    [Fact]
    public void Edits_consolidate_the_document_and_the_saved_file_has_the_same_bytes_as_without_it()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        // The steps drain the queue themselves, so that the consolidation is seen running after its edit.
        WindowFixture.Session session = _fixture.RunWith(
            file,
            file.Guess.Layout!,
            queue,
            TinyBudget,
            null,
            waitForIndex: true,
            drain: false,
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
                app.Keyboard.RaiseKeyDownEvent(new Key('9'));
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            },
            (_, window) =>
            {
                // The edit started a consolidation; the next step waits for it, and the document then holds the edit.
                Assert.True(window.Document.IsBusy);
                queue.WaitUntil(() => !window.Document.IsBusy && window.Document.Index.Complete);
            },
            (app, window) =>
            {
                app.Keyboard.RaiseKeyDownEvent(new Key('x'));
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                queue.WaitUntil(() => !window.Document.IsBusy && window.Document.Index.Complete);
            },
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.SaveKey),
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy && window.Document.Index.Complete));

        Assert.Equal(new[] { new[] { "1", "Ann" }, new[] { "9", "Bob" }, new[] { "x", "Cy" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal("id,name\n1,Ann\n9,Bob\nx,Cy\n", WindowFixture.Read(file.Path));
        Assert.False(session.Window.Document.IsDirty);
    }

    [Fact]
    public void The_consolidation_message_is_shown_while_it_runs_and_an_edit_is_refused_meanwhile()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        // The steps drain nothing after the first edit, so the consolidation's completion stays queued.
        WindowFixture.Session session = _fixture.RunWith(
            file,
            file.Guess.Layout!,
            queue,
            TinyBudget,
            null,
            waitForIndex: true,
            drain: false,
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
                app.Keyboard.RaiseKeyDownEvent(new Key('9'));
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            },
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
                app.Keyboard.RaiseKeyDownEvent(new Key('x'));
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            },
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy && window.Document.Index.Complete));

        Assert.Equal("Making room for more edits…", WindowFixture.MessageLeft(session.Screens[1].Line(WindowFixture.MessageRow)));
        Assert.Equal("Please wait: making room for more edi…", WindowFixture.MessageLeft(session.Screens[2].Line(WindowFixture.MessageRow)));
        Assert.Equal(new[] { new[] { "1", "Ann" }, new[] { "9", "Bob" }, new[] { "3", "Cy" } }, WindowFixture.Rows(session.Window.Document));
    }

    /// <inheritdoc/>
    public void Dispose() => _fixture.Dispose();
}
