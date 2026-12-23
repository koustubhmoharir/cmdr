using System.Collections.ObjectModel;
using System.Data.Common;
using Dbx.Core.Config;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tui;

internal abstract class ManagementList : BuiltInTabView
{
    private readonly BuiltInTabContext _context;
    private readonly string _heading;
    private readonly string _createLabel;
    private readonly TextField _filter;
    private readonly ListView _list;
    private readonly ListView _details;
    private readonly Label _status;
    private IReadOnlyList<string> _labels = [];
    private Func<int, string> _detailFor = _ => string.Empty;
    private List<int> _shown = [];
    private CancellationTokenSource _load = new();
    private readonly CancellationTokenSource _commands = new();
    private int _detailWidth;
    private int _generation;
    private bool _shutdown;
    private bool _busy;
    private bool _loading;
    private bool _loaded;
    private string? _selectionToRestore;
    private bool _changed;
    private string _state = "";

    protected ManagementList(BuiltInTabContext context, string heading, string createLabel)
    {
        _context = context;
        _heading = heading;
        _createLabel = createLabel;
        _filter = new FilterField(HandleFieldKey) { X = 8, Y = 1, Width = Dim.Fill(), Height = 1 };
        _filter.ValueChanged += (_, _) => ApplyFilter();
        _list = new ListView { X = 0, Y = 2, Width = Dim.Percent(40), Height = Dim.Fill(1) };
        _list.ValueChanged += (_, _) => UpdateDetails();
        _list.Accepting += (_, e) => { e.Handled = true; OpenSelected(); };
        _details = new ListView { X = Pos.Percent(40) + 1, Y = 2, Width = Dim.Fill(), Height = Dim.Fill(1) };
        _details.ViewportChanged += (_, _) =>
        {
            if (_detailWidth != _details.Viewport.Width)
                UpdateDetails();
        };
        _status = LiteralLabel.Literal(new Label { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 });
        Add(LiteralLabel.Literal(new Label { X = 0, Y = 0, Width = Dim.Fill(), Height = 1, Text = heading }),
            new Label { X = 0, Y = 1, Text = "Filter:" }, _filter, _list,
            _details, _status);
        _list.SetFocus();
        UpdateStatus();
    }

    private ConnectionSpec Spec => _context.Connection.Spec;
    private IApplication Application => _context.App;
    protected abstract Task<Action> LoadAsync(DbConnection connection, CancellationToken token);
    protected abstract void OpenRow(int index);
    protected abstract void CreateNew();
    public override Hint? Hints => KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Open"),
        KeyHints.Bound(InsertKeys.Entry, "^; " + _createLabel),
        KeyHints.Bound(Key.R.WithAlt, "Alt+R Refresh"),
        KeyHints.Bound(Key.F.WithCtrl, "Ctrl+F Filter"));
    public override IReadOnlyList<PaletteCommand> PaletteCommands =>
    [
        new("Open", Key.Enter, "Enter"),
        new(_createLabel, InsertKeys.Entry, "Ctrl+;"),
        new("Refresh", Key.R.WithAlt, "Alt+R"),
        new("Filter", Key.F.WithCtrl, "Ctrl+F")
    ];

    protected void ShowRows(IReadOnlyList<string> labels, Func<int, string> details)
    {
        string? selected = _selectionToRestore ?? (Selected() is int old ? _labels[old] : null);
        _labels = labels;
        _loaded = true;
        _detailFor = details;
        ApplyFilter();
        int restored = selected is null ? -1 : _shown.FindIndex(i => _labels[i] == selected);
        if (restored >= 0)
            _list.SelectedItem = restored;
        _selectionToRestore = null;
        UpdateDetails();
    }

    private void ApplyFilter()
    {
        int? selected = Selected();
        _shown = Enumerable.Range(0, _labels.Count).Where(i => _labels[i].Contains(_filter.Text, StringComparison.OrdinalIgnoreCase)).ToList();
        _list.Source = new ListWrapper<string>(new ObservableCollection<string>(_shown.Select(i => _labels[i])));
        int index = selected is int item ? _shown.IndexOf(item) : -1;
        _list.SelectedItem = _shown.Count == 0 ? null : Math.Max(0, index);
        UpdateDetails();
        UpdateStatus();
    }

    private int? Selected() => _list.SelectedItem is int i && i >= 0 && i < _shown.Count ? _shown[i] : null;
    private void OpenSelected()
    {
        if (_loaded && !_busy && !_loading && Selected() is int index)
            OpenRow(index);
    }

    private void UpdateDetails()
    {
        string text = Selected() is int index ? _detailFor(index) : string.Empty;
        _detailWidth = _details.Viewport.Width;
        var lines = text.Replace("\r\n", "\n").Split('\n')
            .SelectMany(line => TextWidth.Wrap(line, Math.Max(1, _detailWidth - 1)));
        _details.Source = new ListWrapper<string>(new ObservableCollection<string>(lines));
    }

    private void UpdateStatus() => _status.Text = $"{_state}  {_heading}  {_shown.Count}/{_labels.Count}";
    protected void Notice(string text)
    {
        if (!_shutdown)
        {
            _state = text;
            UpdateStatus();
        }
    }

    protected string? Prompt(string title, string label, string initial = "")
    {
        string? result = null;
        NamePromptDialog.Ask(Application, title, label, initial, value =>
        {
            if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl))
                return "Enter a nonempty name without control characters.";
            result = value;
            return null;
        });
        return result;
    }

    protected string? Password(string title) => AccessPasswordDialog.Ask(Application, title);
    protected int? Pick(string title, IReadOnlyList<string> choices)
    {
        if (choices.Count == 0)
        {
            Notice("No choices available.");
            return null;
        }
        using var dialog = new Picker(Application, title, choices);
        Application.Run(dialog);
        return dialog.Result;
    }

    private sealed class Picker : FilterListDialog
    {
        public Picker(IApplication app, string title, IReadOnlyList<string> choices) : base(app, title, 70, choices.Count, 0,
            (filter, _) => choices.Select((label, index) => new FilterRow(index, label)).Where(row => row.Label.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList())
        {
        }
    }

    public override void RefreshData()
    {
        if (_shutdown || _busy)
            return;
        _selectionToRestore = Selected() is int selected ? _labels[selected] : _selectionToRestore;
        var previous = _load;
        previous.Cancel();
        previous.Dispose();
        _load = new CancellationTokenSource();
        var token = _load.Token;
        int generation = ++_generation;
        _loading = true;
        Notice("Loading…");
        var task = Task.Run(async () =>
        {
            await using var opened = await _context.Opener.OpenAsync(Spec, token);
            return await LoadAsync(opened.Connection, token);
        }, token);
        _ = task.ContinueWith(done =>
        {
            if (done.IsFaulted)
                _ = done.Exception;
            if (_shutdown)
                return;
            Application.Invoke(() =>
            {
                if (_shutdown || generation != _generation || done.IsCanceled)
                    return;
                _loading = false;
                if (done.IsFaulted)
                {
                    _loaded = false;
                    _labels = [];
                    _detailFor = _ => string.Empty;
                    ApplyFilter();
                    Notice((_changed ? "Change completed. Refresh failed. " : "") + Failure(done.Exception!, false));
                    return;
                }
                done.Result();
                Notice(_changed ? "Change completed." : "Ready");
                _changed = false;
            });
        }, TaskScheduler.Default);
    }

    protected void Change(string confirmation, Func<DbConnection, CancellationToken, Task> apply, bool sensitive = false)
    {
        if (_shutdown || _busy || _loading || !_loaded)
            return;
        _busy = true;
        if (Confirm.Choose(Application, _heading, confirmation, "_No", "_Yes") != 1 || _shutdown)
        {
            _busy = false;
            return;
        }
        Notice("Working…");
        var token = _commands.Token;
        var task = Task.Run(async () =>
        {
            await using var opened = await _context.Opener.OpenAsync(Spec, token);
            await apply(opened.Connection, token);
        }, token);
        _ = task.ContinueWith(done =>
        {
            if (done.IsFaulted)
                _ = done.Exception;
            if (_shutdown)
                return;
            Application.Invoke(() =>
            {
                if (_shutdown)
                    return;
                _busy = false;
                if (done.IsCanceled)
                    return;
                if (done.IsFaulted)
                {
                    Notice(Failure(done.Exception!, sensitive));
                    return;
                }
                _changed = true;
                RefreshData();
            });
        }, TaskScheduler.Default);
    }

    public override void Shutdown()
    {
        if (_shutdown)
            return;
        _shutdown = true;
        _load.Cancel();
        _commands.Cancel();
        _generation++;
        _load.Dispose();
        _commands.Dispose();
    }

    protected override bool OnKeyDown(Key key)
    {
        if (InsertKeys.Read(key) == InsertKeys.Entry)
        {
            if (_loaded && !_busy && !_loading)
                CreateNew();
            return true;
        }
        if (key == Key.F.WithCtrl)
        {
            _filter.SetFocus();
            return true;
        }
        if (key == Key.R.WithAlt)
        {
            RefreshData();
            return true;
        }
        return base.OnKeyDown(key);
    }

    private bool HandleFieldKey(Key key)
    {
        if (key == Key.Enter)
        {
            OpenSelected();
            return true;
        }
        if (key == Key.CursorDown)
        {
            _list.SetFocus();
            return true;
        }
        if (InsertKeys.Read(key) == InsertKeys.Entry)
        {
            if (_loaded && !_busy && !_loading)
                CreateNew();
            return true;
        }
        if (key == Key.Esc && _filter.Text.Length > 0)
        {
            _filter.Text = string.Empty;
            return true;
        }
        return false;
    }

    private static string Failure(AggregateException exception, bool sensitive)
    {
        Exception error = exception.GetBaseException();
        if (error is Npgsql.PostgresException pg)
            return pg.SqlState == "42501" ? $"Permission denied (SQLSTATE {pg.SqlState})." : $"Operation failed (SQLSTATE {pg.SqlState}).";
        if (error is Oracle.ManagedDataAccess.Client.OracleException oracle)
            return oracle.Number == 1031 ? $"Permission denied (Oracle {oracle.Number})." : $"Operation failed (Oracle {oracle.Number}).";
        if (error is Microsoft.Data.SqlClient.SqlException sql)
            return sql.Number is 229 or 15151 or 15247 ? $"Permission denied (SQL Server {sql.Number})." : $"Operation failed (SQL Server {sql.Number}).";
        if (error is DbException db)
            return $"Operation failed (provider code {db.ErrorCode}).";
        return sensitive ? "Operation failed." : $"Operation failed ({error.GetType().Name}).";
    }

    private sealed class FilterField(Func<Key, bool> handle) : TextField
    {
        protected override bool OnKeyDown(Key key) => handle(key) || base.OnKeyDown(key);
    }
}
