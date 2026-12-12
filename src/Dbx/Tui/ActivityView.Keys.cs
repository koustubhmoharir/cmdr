using System.Globalization;
using Dbx.Core.Activity;
using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.Views;
using Point = System.Drawing.Point;

namespace Dbx.Tui;

/// <summary>
/// The keys of the Sessions grid, its stop and copy menus, the go-to-tab, and the query's value viewer.
/// </summary>
/// <remarks>
/// Ctrl+C stops the selected session. On PostgreSQL a menu at the row offers Cancel query (the first entry, the default) and Kill session; a cancel
/// runs at once. A kill, and every stop on SQL Server, asks first, with Kill as the default; Esc or Cancel does nothing. The stop runs on
/// the stops' own token, and its outcome is the notice; a refresh follows at once. Ctrl+Y copies from a menu, Ctrl+G goes to
/// the query tab that owns the session, and Enter shows the full query in the value viewer. A key does nothing when there is no row to act on,
/// except that it says so in the notice.
/// </remarks>
internal sealed partial class ActivityView
{
    // The most characters of a query the kill question quotes.
    private const int SnippetLength = 60;

    // The grid's keys. Returns true for a key the grid takes.
    private bool OnGridKey(Key key)
    {
        if (key == Key.C.WithCtrl)
        {
            StopSelected();
            return true;
        }

        if (key == Key.Y.WithCtrl)
        {
            CopyMenu();
            return true;
        }

        if (key == Key.G.WithCtrl)
        {
            GoToSelected();
            return true;
        }

        if (key == Key.Enter)
        {
            ShowQuery();
            return true;
        }

        return false;
    }

    // Ctrl+C: on PostgreSQL the menu of the two stops at the row; elsewhere the kill, asked first.
    private void StopSelected()
    {
        if (SelectedRow() is not { } row)
        {
            Notice(NoSelection);
            return;
        }

        int id = row.Session.SessionId;
        if (_loader.CanCancelQuery(_connection.Spec))
        {
            CommandPalette.ShowContext(
                _app, new System.Drawing.Rectangle(MenuPosition(), new System.Drawing.Size(1, 1)),
                [
                    new PaletteCommand(name: "Cancel query", execute: () => Stop(id, cancel: true)),
                    new PaletteCommand(name: "Kill session", execute: () => ConfirmKill(row)),
                ]);
            return;
        }

        ConfirmKill(row);
    }

    // The question of a kill: the session, its user and database, and the start of its query. Kill is the default; Cancel and Esc do nothing.
    private void ConfirmKill(ActivityRow row)
    {
        SessionActivity session = row.Session;
        string who = $"user {session.User ?? "unknown"}, database {session.Database ?? "unknown"}";
        string snippet = ActivityRows.Snippet(session.Query, SnippetLength);
        string message = $"Kill session {session.SessionId} ({who})? The session ends and its connection closes."
            + (snippet.Length == 0 ? string.Empty : "\n\n" + snippet);
        if (Confirm.Choose(_app, "Kill session", message, "Kill", "Cancel") != 0)
        {
            return;
        }

        Stop(session.SessionId, cancel: false);
    }

    // Runs a stop off the UI thread. Its outcome is applied on the UI thread, and the view refreshes at once.
    private void Stop(int id, bool cancel)
    {
        Task<StopOutcome> task = cancel
            ? _loader.CancelQueryAsync(_connection.Spec, id, _stopping.Token)
            : _loader.KillSessionAsync(_connection.Spec, id, _stopping.Token);
        _ = task.ContinueWith(
            done => _app.Invoke(() => Stopped(id, cancel, done)),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // The outcome of a stop, on the UI thread: the notice says it, and the sessions are loaded again.
    private void Stopped(int id, bool cancel, Task<StopOutcome> done)
    {
        if (_shutdown || done.IsCanceled)
        {
            return;
        }

        _notice = done.IsFaulted
            ? $"Session {id}: {FailureMessage(done.Exception!)}"
            : OutcomeText(id, cancel, done.Result);
        RefreshNow();
    }

    // The notice of a stop's outcome: the server did it, refused it, or the session was gone.
    private static string OutcomeText(int id, bool cancel, StopOutcome outcome) => outcome.Kind switch
    {
        StopKind.Done => cancel ? $"Session {id}: query cancelled." : $"Session {id} killed.",
        StopKind.NotAllowed => $"Session {id}: not allowed: {outcome.Message ?? "refused"}",
        StopKind.Gone => $"Session {id} is gone.",
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome.Kind, "The outcome is not known."),
    };

    // Ctrl+Y: a menu of what to copy: the query text (when there is one), the cell under the cursor, the row, and the session id. The cell is the
    // logical column under the cursor (see CursorColumn); the session id is the bare id, without the owner's note.
    private void CopyMenu()
    {
        if (SelectedRow() is not { } row)
        {
            Notice(NoSelection);
            return;
        }

        SessionActivity session = row.Session;
        int column = CursorColumn();
        var items = new List<PaletteCommand>();
        if (session.Query is { Length: > 0 } query)
        {
            items.Add(new PaletteCommand(name: "Copy query text", execute: () => _copy(query)));
        }

        items.Add(new PaletteCommand(name: "Copy cell", execute: () => _copy(ActivityRows.FullText(row, column))));
        items.Add(new PaletteCommand(name: "Copy row", execute: () => _copy(string.Join('\t', ActivityRows.Cells(row).Select(cell => cell.Text)))));
        items.Add(new PaletteCommand(
            name: "Copy session id",
            execute: () => _copy(session.SessionId.ToString(CultureInfo.InvariantCulture))));
        CommandPalette.ShowContext(_app, new System.Drawing.Rectangle(MenuPosition(), new System.Drawing.Size(1, 1)), items);
    }

    // Ctrl+G: the query tab of this window that runs the session is selected; a session of no tab of dbx is said so.
    private void GoToSelected()
    {
        if (SelectedRow() is not { } row)
        {
            Notice(NoSelection);
            return;
        }

        int id = row.Session.SessionId;
        if (_findSessionTab(id) is not { } owner)
        {
            Notice($"Session {id} is not one of dbx's tabs.");
            return;
        }

        _goToTab(owner);
    }

    // Enter: the full query of the session, in the value viewer the results use, highlighted as the connection's SQL. Nothing when the session has
    // no query text. The query is the session's, not the cell under the cursor, so no column is read.
    private void ShowQuery()
    {
        if (SelectedRow() is not { } row || row.Session.Query is not { Length: > 0 } query)
        {
            return;
        }

        using var dialog = new ValueDialog(
            _app,
            $"Query of session {row.Session.SessionId}",
            query,
            _copy,
            SqlHighlighting.For(_connection.Spec.ProviderInfo));
        _app.Run(dialog);
    }

    // Anchor the menu at the left edge of the cursor's row.
    private Point MenuPosition()
    {
        int line = _model.Position.Row - _model.Position.FirstRow + 1;
        return _grid.ViewportToScreen(new Point(0, line));
    }

    // Shows a notice, which the next key clears.
    private void Notice(string text)
    {
        _notice = text;
        Rebuild();
    }

    private const string NoSelection = "No session is selected.";
}
