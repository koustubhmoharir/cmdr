using System.Collections.ObjectModel;
using Dbx.Core;
using Dbx.Core.Config;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tui;

/// <summary>
/// The connections dialog: the connections of the configuration in file order, one row each (see <see cref="ConnectionRows"/>), with a status
/// row for the results and errors, and a hints row. Enter opens the selected connection: the dialog closes with its spec when the test succeeds,
/// and stays with the error otherwise. A connection that needs a password its string does not give asks for it first, in the password prompt
/// (Cancel there is reported in the status row and starts no test); the spec the dialog closes with carries the typed password for the session.
/// A password is asked for once: one typed in the prompt, or in an add or edit that does not save it, is used by the next Enter and Ctrl+T while
/// the connection string is unchanged, and forgotten when an attempt with it fails. Ctrl+T tests it, with the same prompt. Ctrl+; adds a connection and F2 edits the selected one (<see cref="ConnectionEditDialog"/>),
/// Del removes it after a confirmation. Esc closes without a result.
/// </summary>
/// <remarks>
/// After every change the configuration the editor returns is the dialog's configuration: the list is rebuilt from it, the selection stays on the
/// changed row (or the next one after a removal), a new tester is made for it, and <see cref="ConfigChanged"/> reports it to the owner. Database work
/// runs in <see cref="ConnectingDialog"/>; a result that comes after the window has closed is dropped there.
/// </remarks>
internal sealed class ConnectionsDialog : Dialog<ConnectionSpec?>
{
    /// <summary>The hints row of the dialog.</summary>
    internal const string HintsText = "Enter Open  F2/^R Edit  ^;/^N Add  Del Remove  ^T Test  Esc Close";

    // The margin around the dialog in columns on each side, and in rows on each side.
    private const int HorizontalMargin = 2;
    private const int VerticalMargin = 1;

    private readonly IApplication _app;
    private readonly Func<DbxConfig, IConnectionTester> _testerFor;
    private readonly ConnectionList _list;
    private readonly Label _status;

    // The status as it was set; the row draws it cut to its width.
    private string _statusText = string.Empty;
    private readonly HintsLine _hints;
    private DbxConfig _config;
    private IConnectionTester _tester;
    private int _rowsWidth = -1;
    private bool _closing;

    // The passwords typed for connections that are saved without them, by connection name, with the connection string they were typed for: the
    // password of an add or an edit, and the one typed in the prompt. Enter and Ctrl+T use one while the string is unchanged, so the prompt does
    // not ask again; an attempt that fails with it forgets it, so that the next one asks. Held in memory for the dialog only.
    private readonly Dictionary<string, (string ConnectionString, SessionPassword Password)> _typed = new(StringComparer.Ordinal);

    /// <summary>Creates the dialog for a configuration. It is shown when it is run.</summary>
    /// <param name="app">The running application: the dialogs it opens run on it.</param>
    /// <param name="config">The configuration whose connections are listed.</param>
    /// <param name="testerFor">Makes the tester for a configuration. Called with the configuration at the start and after each change.</param>
    /// <param name="initialSelection">The index of the row selected at the start, clamped to the list. Zero for the first row.</param>
    /// <param name="initialStatus">The status row at the start, or <c>null</c> for an empty one. Used for the outcome of an attempt that came before the dialog.</param>
    /// <param name="typed">A connection with the password typed for it before the dialog (by the add dialog at startup, or its prompt), or <c>null</c>.
    /// Enter and Ctrl+T use the password as they use one typed in the dialog.</param>
    /// <exception cref="ArgumentNullException">An argument other than <paramref name="initialStatus"/> and <paramref name="typed"/> is <c>null</c>.</exception>
    public ConnectionsDialog(
        IApplication app,
        DbxConfig config,
        Func<DbxConfig, IConnectionTester> testerFor,
        int initialSelection = 0,
        string? initialStatus = null,
        ConnectionSpec? typed = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(testerFor);
        _app = app;
        _testerFor = testerFor;
        _config = config;
        _tester = testerFor(config);
        if (typed?.Password is { } password)
        {
            _typed[typed.Name] = (typed.ConnectionString, password);
        }

        Title = "Connections";
        Width = Dim.Func(_ => Math.Max(1, app.Screen.Width - 2 * HorizontalMargin));
        Height = Dim.Func(_ => Math.Max(1, app.Screen.Height - 2 * VerticalMargin));

        _list = new ConnectionList(HandleKey) { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(2) };
        _list.ViewportChanged += (_, _) =>
        {
            // The rows are cut to the width, so a change of width makes them again and keeps the selection.
            if (_list.Viewport.Width != _rowsWidth)
            {
                RebuildRows(SelectedIndex() ?? 0);
            }
        };

        _status = LiteralLabel.Literal(new Label { X = 0, Y = Pos.AnchorEnd(2), Width = Dim.Fill(), Height = 1 });

        // The status row is one row: a text longer than the row is cut with an ellipsis, and it is cut again when the width changes.
        _status.ViewportChanged += (_, _) => DrawStatus();
        _hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };
        _hints.Show(HintsText, message: false);

        Add(_list, _status, _hints);
        RebuildRows(initialSelection);
        if (initialStatus is not null)
        {
            SetStatus(initialStatus);
        }

        TabRing.Attach(this);
    }

    /// <summary>Raised after a change has been saved, with the configuration as saved. The owner replaces its configuration with it.</summary>
    public event Action<DbxConfig>? ConfigChanged;

    /// <summary>The configuration the dialog shows: the one it was made with, replaced by each saved change.</summary>
    public DbxConfig Config => _config;

    /// <summary>The status as it was set: a test's result, an error, or empty. The row shows it cut to its width.</summary>
    internal string Status => _statusText;

    /// <summary>The index of the selected row, or <c>null</c> when none is selected.</summary>
    internal int? Selection => SelectedIndex();

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key) => HandleKey(key) || base.OnKeyDown(key);

    // The dialog's keys, whichever of its views has the focus. Returns true when the key is one of them.
    private bool HandleKey(Key key)
    {
        if (_closing)
        {
            return true;
        }

        if (key == Key.Esc)
        {
            Close(null);
        }
        else if (key == Key.Enter)
        {
            Open();
        }
        else if (key == Key.F2 || key == Key.R.WithCtrl)
        {
            Edit();
        }
        else if (InsertKeys.Read(key) == InsertKeys.Entry || key == Key.N.WithCtrl)
        {
            Add();
        }
        else if (key == Key.Delete)
        {
            Remove();
        }
        else if (key == Key.T.WithCtrl)
        {
            Test();
        }
        else
        {
            return false;
        }

        return true;
    }

    // Enter: tests the selected connection, with the password typed for it, or after the password prompt when it needs a password that is not
    // saved. Success closes the dialog with the prepared spec, which carries the typed password for the connection the owner opens; a failure or a
    // cancel leaves it open.
    private void Open()
    {
        ConnectionSpec? spec = Selected();
        if (spec is null)
        {
            return;
        }

        ConnectionSpec? prepared = Prepare(spec);
        if (prepared is null)
        {
            ShowOutcome(ConnectingOutcome.Cancelled);
            return;
        }

        ConnectingOutcome outcome = Attempt(prepared);
        if (outcome.Result is not null)
        {
            Close(prepared);
            return;
        }

        ShowOutcome(outcome);
    }

    // Ctrl+T: tests the selected connection as Enter does, and shows the result in the status row.
    private void Test()
    {
        ConnectionSpec? spec = Selected();
        if (spec is null)
        {
            return;
        }

        ConnectionSpec? prepared = Prepare(spec);
        ShowOutcome(prepared is null ? ConnectingOutcome.Cancelled : Attempt(prepared));
    }

    // The spec to attempt: with the password typed for the connection while its string is unchanged, else through the password prompt. A password
    // typed in the prompt is kept for the next attempt. Null when the prompt was cancelled.
    private ConnectionSpec? Prepare(ConnectionSpec spec)
    {
        if (_typed.TryGetValue(spec.Name, out var typed) && typed.ConnectionString == spec.ConnectionString)
        {
            return spec with { Password = typed.Password };
        }

        ConnectionSpec? prepared = PasswordPrompt.Prepare(_app, spec);
        Remember(prepared);
        return prepared;
    }

    // Keeps the password a spec carries for its connection, or forgets the connection's password when it carries none.
    private void Remember(ConnectionSpec? spec)
    {
        if (spec is null)
        {
            return;
        }

        if (spec.Password is { } password)
        {
            _typed[spec.Name] = (spec.ConnectionString, password);
        }
        else
        {
            _typed.Remove(spec.Name);
        }
    }

    // F2: edits the selected connection; a saved edit replaces the configuration.
    private void Edit()
    {
        ConnectionSpec? spec = Selected();
        if (spec is null)
        {
            return;
        }

        ConnectionEditResult? saved = ConnectionEditDialog.Ask(_app, _config, spec, _tester);
        if (saved is null)
        {
            return;
        }

        // A password typed before the edit goes with the connection under its new name when the edit typed none; Saved forgets it when the edit
        // changed the connection string.
        if (_typed.Remove(spec.Name, out var before) && saved.Password is null)
        {
            _typed[saved.Name] = before;
        }

        Saved(saved);
    }

    // Ctrl+;: adds a connection; a saved add replaces the configuration and selects the new row.
    private void Add()
    {
        ConnectionEditResult? saved = ConnectionEditDialog.Ask(_app, _config, null, _tester);
        if (saved is not null)
        {
            Saved(saved);
        }
    }

    // A saved add or edit: the password typed in it and not saved is kept for the connection; with none typed, a password kept before stays only
    // while the connection string is the one it was typed for. The configuration is replaced with the connection's row selected.
    private void Saved(ConnectionEditResult saved)
    {
        ConnectionSpec stored = saved.Config.Connections.First(connection => connection.Name == saved.Name);
        if (saved.Password is not null)
        {
            Remember(stored with { Password = saved.Password });
        }
        else if (_typed.TryGetValue(saved.Name, out var kept) && kept.ConnectionString != stored.ConnectionString)
        {
            _typed.Remove(saved.Name);
        }

        Changed(saved.Config, NameIndex(saved.Config, saved.Name));
    }

    // Del: removes the selected connection after a confirmation that names the saved queries it takes with it. The row after it is selected.
    private void Remove()
    {
        ConnectionSpec? spec = Selected();
        int? index = SelectedIndex();
        if (spec is null || index is null)
        {
            return;
        }

        int queries = spec.Queries.Count;
        string message = $"Remove connection '{spec.Name}'?" + QueryNote(queries);
        if (Confirm.Choose(_app, "Remove connection", message, "Remove", "Cancel") != 0)
        {
            return;
        }

        try
        {
            DbxConfig config = new DbxConfigEditor(_config.Path).RemoveConnection(spec.Name);
            _typed.Remove(spec.Name);
            Changed(config, index.Value);
        }
        catch (DbxException ex)
        {
            SetStatus(ex.Message);
        }
    }

    // Runs an attempt for the connection in the connecting window, with the tester the dialog has now. A typed password that the attempt fails
    // with is forgotten, so that the next attempt asks for it again.
    private ConnectingOutcome Attempt(ConnectionSpec spec)
    {
        IConnectionTester tester = _tester;
        ConnectingOutcome outcome = ConnectingDialog.Run(_app, spec.Name, token => tester.TestAsync(spec, token));
        if (outcome.Error is not null && spec.Password is not null)
        {
            _typed.Remove(spec.Name);
        }

        return outcome;
    }

    /// <summary>
    /// The status text of an attempt: the description of its result, <c>Cancelled.</c> for a cancel, or the error. Shared by the status row and
    /// by the windows that show an attempt before this dialog.
    /// </summary>
    /// <param name="outcome">The outcome of the attempt.</param>
    internal static string OutcomeText(ConnectingOutcome outcome) =>
        outcome.Result is { } result
            ? ConnectingDialog.Describe(result)
            : outcome.IsCancelled ? "Cancelled." : outcome.Error!;

    // The status row for an attempt that did not open the connection.
    private void ShowOutcome(ConnectingOutcome outcome) => SetStatus(OutcomeText(outcome));

    // Sets the status text and draws it.
    private void SetStatus(string text)
    {
        _statusText = text;
        DrawStatus();
    }

    // Draws the status cut to the row's width with an ellipsis, so a cut is always marked.
    private void DrawStatus() => _status.Text = TextWidth.Truncate(_statusText, Math.Max(1, _status.Viewport.Width));

    // Takes a configuration that was saved: the tester is made for it, the status is cleared, the list is rebuilt with the selection and the owner is told.
    private void Changed(DbxConfig config, int index)
    {
        _config = config;
        _tester = _testerFor(config);
        SetStatus(string.Empty);
        RebuildRows(index);
        ConfigChanged?.Invoke(config);
    }

    // Rebuilds the list from the configuration: one row per connection (or the empty message), with the given row selected, clamped to the list.
    private void RebuildRows(int index)
    {
        int width = Math.Max(0, _list.Viewport.Width);
        _rowsWidth = width;
        _list.Source = new ListWrapper<string>(new ObservableCollection<string>(ConnectionRows.Lines(_config.Connections, width)));
        int count = _config.Connections.Count;
        _list.SelectedItem = count == 0 ? 0 : Math.Clamp(index, 0, count - 1);
        _list.EnsureSelectedItemVisible();
    }

    // The selected connection, or null when there is none (an empty list, or no selection).
    private ConnectionSpec? Selected()
    {
        int? index = SelectedIndex();
        return index is { } row ? _config.Connections[row] : null;
    }

    // The selected row as an index of the connections, or null.
    private int? SelectedIndex()
    {
        int? row = _list.SelectedItem;
        return row is { } index && index >= 0 && index < _config.Connections.Count ? index : null;
    }

    // The row of a connection by name in a configuration; the first row when the name is not there.
    private static int NameIndex(DbxConfig config, string name)
    {
        int index = config.Connections.ToList().FindIndex(connection => string.Equals(connection.Name, name, StringComparison.Ordinal));
        return Math.Max(0, index);
    }

    // The sentence about saved queries in the removal's confirmation: nothing when there are none.
    private static string QueryNote(int queries) => queries switch
    {
        0 => string.Empty,
        1 => " Its 1 saved query is removed too.",
        _ => $" Its {queries} saved queries are removed too.",
    };

    // Ends the dialog with a result. Later keys are ignored while it stops.
    private void Close(ConnectionSpec? spec)
    {
        _closing = true;
        Result = spec;
        _app.RequestStop(this);
    }

    // The list, which passes its keys to the dialog first, so that Enter, F2, Ctrl+;, Del, Ctrl+T and Esc are the dialog's whatever the list does with them.
    private sealed class ConnectionList : ListView
    {
        private readonly Func<Key, bool> _onKey;

        public ConnectionList(Func<Key, bool> onKey)
        {
            _onKey = onKey;
        }

        protected override bool OnKeyDown(Key key) => _onKey(key) || base.OnKeyDown(key);
    }
}
