using Dbx.Core.Catalog;
using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tui;

internal sealed partial class TableDesignerView : BuiltInTabView
{
    private readonly BuiltInTabContext _context;
    private readonly TableDraftTab _tab;
    private readonly Action _refresh;
    private readonly Action _created;
    private readonly TextField _schema;
    private readonly TextField _name;
    private readonly Label _status;
    private readonly Label _problem;
    private readonly Stack<TableDraft> _undo = new();
    private readonly Stack<TableDraft> _redo = new();
    private TableDraft? _baseline;
    private bool _updating;
    private bool _shutdown;
    private int _problemIndex = -1;
    private TableDraft Draft => _tab.Draft;
    private bool Busy => _tab.Busy;

    internal TableDesignerView(BuiltInTabContext context, TableDraftTab tab, Action refresh, Action created)
    {
        _context = context;
        _tab = tab;
        _refresh = refresh;
        _created = created;
        _baseline = tab.IsModified ? null : tab.Draft;
        _schema = new HeaderField(() => Busy, FocusName, FocusName) { X = 8, Y = 0, Width = 20, Text = Draft.Schema };
        _name = new HeaderField(() => Busy, () => FocusCell(0, 0), () => _schema.SetFocus()) { X = 36, Y = 0, Width = Dim.Fill(), Text = Draft.Name };
        _status = LiteralLabel.Literal(new Label { X = 0, Y = Pos.AnchorEnd(2), Width = Dim.Fill(), Height = 1 });
        _problem = LiteralLabel.Literal(new Label { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 });
        Add(new Label { X = 0, Y = 0, Text = "Schema:" }, _schema,
            new Label { X = 29, Y = 0, Text = "Table:" }, _name,
            new Label { X = 0, Y = 1, Width = Dim.Fill(), Text = "Enter ↓   Tab →   Space toggle   ^Space types   ^Enter open SQL" }, _status, _problem);
        _schema.ValueChanged += (_, _) => { if (!_updating && !Busy) Apply(Draft with { Schema = _schema.Text }); };
        _name.ValueChanged += (_, _) => { if (!_updating && !Busy) Apply(Draft with { Name = _name.Text }); };
        InitGrid();
        UpdateStatus();
        FocusName();
    }

    public override Hint? Hints => KeyHints.Join(
        KeyHints.Bound(Key.F6, "F6 SQL"),
        KeyHints.Bound(Key.F5, "F5 Create"),
        KeyHints.Bound(Key.F8, "F8 Problems"),
        KeyHints.Bound(Key.V.WithCtrl, "^V Paste"),
        KeyHints.Bound(Key.I.WithCtrl, "^I Insert"));
    public override IReadOnlyList<PaletteCommand> PaletteCommands =>
    [
        new("Preview SQL", Key.F6, "F6"),
        new("Open SQL in query", Key.Enter.WithCtrl, "^Enter"),
        new("Create table", Key.F5, "F5"),
        new("Next problem", Key.F8, "F8"),
        new("Previous problem", Key.F8.WithShift, "Shift+F8"),
        new("Paste", Key.V.WithCtrl, "^V"),
        new("Paste sample", Key.V.WithCtrl.WithShift, "^Shift+V"),
        new("Export CSV", Key.S.WithCtrl, "^S"),
        new("Insert row", Key.I.WithCtrl, "^I"),
        new("Insert row above", Key.I.WithCtrl.WithShift, "^Shift+I"),
        new("Remove rows", Key.Delete.WithAlt, "Alt+Del"),
        new("Move row up", Key.CursorUp.WithAlt, "Alt+Up"),
        new("Move row down", Key.CursorDown.WithAlt, "Alt+Down"),
        new("Undo", Key.Z.WithCtrl, "^Z"),
        new("Redo", Key.Y.WithCtrl, "^Y"),
        new("Type suggestions", Key.Space.WithCtrl, "^Space"),
        new("Fill missing types…", FillTypes),
        new("Column menu", Key.F10.WithShift, "Shift+F10"),
    ];
    private void FocusName() => _name.SetFocus();
    private void Copy(string text) => _context.Copy(text);
    private void Notice(string text)
    {
        _status.Text = text;
    }
    private void Apply(TableDraft draft)
    {
        if (Busy || SameDraft(draft, Draft))
            return;
        _undo.Push(Draft);
        _redo.Clear();
        SetDraft(draft);
    }

    private static bool SameDraft(TableDraft draft, TableDraft? other) =>
        other is not null && draft.Schema == other.Schema && draft.Name == other.Name
        && draft.Columns.SequenceEqual(other.Columns);

    private void SetDraft(TableDraft draft)
    {
        _tab.Update(draft, !SameDraft(draft, _baseline));
        _updating = true;
        if (_schema.Text != draft.Schema)
            _schema.Text = draft.Schema;
        if (_name.Text != draft.Name)
            _name.Text = draft.Name;
        _updating = false;
        _problemIndex = -1;
        RenderGrid();
        UpdateStatus();
        _refresh();
    }

    private void Restore(Stack<TableDraft> from, Stack<TableDraft> to)
    {
        if (Editing)
        {
            CancelCell();
            return;
        }
        if (!from.TryPop(out var draft))
            return;
        to.Push(Draft);
        Position.ClearRange();
        SetDraft(draft);
    }

    private void UpdateStatus()
    {
        var problems = Draft.Problems(_context.Connection.Spec.ProviderInfo);
        _status.Text = $"{Draft.Columns.Count} columns    {problems.Count} problems";
        _problem.Text = Draft.Columns.Count == 0
            ? "Enter column names or paste a block. Ctrl+F1 for Paste sample."
            : problems.Count == 0 ? "Ready" : problems[Math.Clamp(_problemIndex, 0, problems.Count - 1)].Message;
    }
    private void NextProblem(int direction)
    {
        var problems = Draft.Problems(_context.Connection.Spec.ProviderInfo);
        if (problems.Count == 0)
        {
            Notice("No problems.");
            return;
        }
        _problemIndex = _problemIndex < 0 && direction < 0 ? problems.Count - 1
            : (_problemIndex + direction + problems.Count) % problems.Count;
        var problem = problems[_problemIndex];
        _problem.Text = problem.Message;
        if (problem.Row >= 0)
            FocusCell(problem.Row, problem.Column);
        else if (problem.Column == 1)
            _schema.SetFocus();
        else
            FocusName();
    }
    protected override bool OnKeyDown(Key key)
    {
        if (Busy)
            return true;
        if (key == Key.F10.WithShift)
        {
            ShowCellMenu(Position.Row, Position.Column);
            return true;
        }
        if (key == Key.F8)
        {
            if (CommitCell())
                NextProblem(1);
            return true;
        }
        if (key == Key.F8.WithShift)
        {
            if (CommitCell())
                NextProblem(-1);
            return true;
        }
        if (key == Key.Z.WithCtrl)
        {
            Restore(_undo, _redo);
            return true;
        }
        if (key == Key.Y.WithCtrl)
        {
            Restore(_redo, _undo);
            return true;
        }
        if (key == Key.F6)
        {
            Preview(false);
            return true;
        }
        if (key == Key.Enter.WithCtrl)
        {
            Preview(true);
            return true;
        }
        if (key == Key.F5)
        {
            Create();
            return true;
        }
        if (key == Key.S.WithCtrl)
        {
            ExportCsv();
            return true;
        }
        if (key == Key.V.WithCtrl.WithShift)
        {
            PasteSample();
            return true;
        }
        if (key == Key.Space.WithCtrl && _grid.HasFocus)
        {
            if (Position.Column != 1)
            {
                if (!CommitCell())
                    return true;
                FocusCell(Position.Row, 1);
            }
            ShowChoices();
            return true;
        }
        if (key == Key.V.WithCtrl && _grid.HasFocus)
        {
            if (_context.App.Clipboard is { } clipboard && clipboard.TryGetClipboardData(out string text))
                Paste(text);
            else
                Notice("Clipboard unavailable; use terminal paste.");
            return true;
        }
        if (key == Key.Enter && _name.HasFocus)
        {
            FocusCell(0, 0);
            return true;
        }
        return (_grid.HasFocus && GridKey(key)) || base.OnKeyDown(key);
    }
    private void Preview(bool query)
    {
        if (!CommitCell())
            return;
        try
        {
            string sql = Draft.Sql(_context.Connection.Spec.ProviderInfo);
            if (query)
                _context.OpenQuery("Create " + Draft.Name, sql.Replace("{{", "\\{{", StringComparison.Ordinal));
            else
            {
                using var dialog = new ValueDialog(_context.App, "Create table SQL", sql, Copy);
                _context.App.Run(dialog);
            }
        }
        catch (Dbx.Core.DbxException ex) { Notice(ex.Message); }
    }
    private void Create()
    {
        if (!CommitCell())
            return;
        string sql;
        try
        {
            sql = Draft.Sql(_context.Connection.Spec.ProviderInfo);
        }
        catch (Dbx.Core.DbxException ex) { Notice(ex.Message); return; }
        var review = new List<DialogField> { new("Connection", _context.Connection.Title) };
        review.AddRange(sql.Split('\n').Select((line, i) => new DialogField(i == 0 ? "SQL" : " ", line)));
        if (Confirm.Choose(_context.App, "Create table", review, "_Cancel", "_Create") != 1)
            return;
        _tab.Busy = true;
        Notice("Creating table…");
        var task = Task.Run(async () =>
        {
            await using var opened = await _context.Opener.OpenAsync(_context.Connection.Spec, CancellationToken.None);
            await using var command = opened.Connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        });
        _ = task.ContinueWith(done =>
        {
            if (done.IsFaulted)
                _ = done.Exception;
            if (_shutdown)
                return;
            _context.App.Invoke(() =>
            {
                _tab.Busy = false;
                if (_shutdown)
                    return;
                if (done.IsFaulted)
                {
                    var cause = done.Exception!.InnerException;
                    Notice(cause is Dbx.Core.DbxException or System.Data.Common.DbException
                        ? "Create failed: " + TextWidth.Clean(cause.Message)
                        : "Table creation failed.");
                    return;
                }
                _baseline = Draft;
                _tab.Update(Draft, false);
                _undo.Clear();
                _redo.Clear();
                _refresh();
                _created();
                Notice("Table created.");
            });
        }, TaskScheduler.Default);
    }
    private sealed class HeaderField(Func<bool> busy, Action next, Action previous) : TextField
    {
        protected override bool OnKeyDown(Key key)
        {
            if (busy())
                return true;
            if (key == Key.Enter || key == Key.Tab)
            {
                next();
                return true;
            }
            if (key == Key.Tab.WithShift)
            {
                previous();
                return true;
            }
            return base.OnKeyDown(key);
        }
    }

    public override void Shutdown()
    {
        if (_shutdown)
            return;
        _shutdown = true;
        StopSuggestions();
    }
}
