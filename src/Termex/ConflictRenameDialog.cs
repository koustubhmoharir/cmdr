using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

internal sealed class ConflictRenameDialog : Dialog<IReadOnlyDictionary<string, ConflictDecision>?>, IScopedDialog
{
    private readonly TextField _field;
    private readonly Label _error;
    private readonly ListView? _preview;
    private readonly ConflictBatch _batch;
    private readonly IReadOnlyList<FileConflict> _items;
    private readonly IReadOnlyDictionary<string, ConflictDecision> _assigned;
    private readonly bool _existing;
    private readonly bool _bulk;

    private ConflictRenameDialog(IApplication app, ConflictBatch batch, IReadOnlyList<FileConflict> items, bool existing, IReadOnlyDictionary<string, ConflictDecision> assigned, bool bulk)
    {
        _batch = batch;
        _items = items;
        _existing = existing;
        _assigned = assigned;
        _bulk = bulk;
        Title = existing ? "Rename existing" : "Rename new";
        Width = Dim.Func(_ => Math.Min(80, SuperView?.Viewport.Width ?? app.Screen.Width));
        Height = Dim.Func(_ => Math.Min(!bulk ? 9 : 18, (SuperView?.Viewport.Height ?? app.Screen.Height)));
        Add(new Label { Text = !bulk ? "New name:" : "Suffix:", X = 0, Y = 0, Width = Dim.Fill(), Height = 1 });
        _field = new TextField { X = 0, Y = 1, Width = Dim.Fill(), Text = !bulk ? ConflictNames.Suggest(batch, items[0], existing, assigned) : existing ? "_bkp" : "_new" };
        TextFieldCopy.SendToTerminal(_field);
        Add(_field);
        _error = new Label { X = 0, Y = 2, Width = Dim.Fill(), Height = 1 };
        Add(_error);
        if (bulk)
        {
            _preview = new ListView { X = 0, Y = 3, Width = Dim.Fill(), Height = Dim.Fill() };
            Add(_preview);
        }
        var accept = new Button { Text = "_Apply" };
        accept.Accepting += (_, e) => { e.Handled = true; Accept(); };
        var back = new Button { Text = "_Back" };
        back.Accepting += (_, e) => { e.Handled = true; RequestStop(); };
        AddButton(accept);
        AddButton(back);
        _field.TextChanged += (_, _) => RefreshPreview();
        RefreshPreview();
        Initialized += (_, _) =>
        {
            _field.SetFocus();
            if (bulk) _field.SelectAll();
            else
            {
                bool folder = existing ? items[0].TargetIsFolder : items[0].SourceIsFolder;
                string ext = folder || _field.Text.LastIndexOf('.') <= 0 ? "" : Path.GetExtension(_field.Text);
                _field.InsertionPoint = _field.Text.Length - ext.Length;
                _field.SelectedStart = 0;
            }
        };
        TabRing.Attach(this);
    }
    private string[] Names() => !_bulk ? [_field.Text] : _items.Select(i => ConflictNames.WithSuffix(Path.GetFileName(i.Target), _field.Text, _existing ? i.TargetIsFolder : i.SourceIsFolder)).ToArray();
    private void RefreshPreview()
    {
        string[] names = Names();
        _error.Text = _bulk && string.IsNullOrEmpty(_field.Text)
            ? "Enter a suffix."
            : ConflictNames.Validate(_batch, _items, _existing, _assigned, names, checkDisk: false) ?? "";
        if (_preview is not null) _preview.Source = DialogField.List(_items.Select((i, n) => new DialogField(Path.GetFileName(i.Target), names[n])).ToArray());
    }
    private void Accept()
    {
        string[] names = Names();
        string? error = _bulk && string.IsNullOrEmpty(_field.Text)
            ? "Enter a suffix."
            : ConflictNames.Validate(_batch, _items, _existing, _assigned, names);
        if (error is not null)
        {
            _error.Text = error;
            _field.SetFocus();
            return;
        }
        Result = _items.Select((item, i) => (item.Source, Decision: new ConflictDecision(_existing ? ConflictAction.RenameExisting : ConflictAction.RenameNew, names[i]))).ToDictionary(p => p.Source, p => p.Decision);
        RequestStop();
    }
    internal static void Ask(IApplication app, View from, ConflictBatch batch, IReadOnlyList<FileConflict> items, bool existing, IReadOnlyDictionary<string, ConflictDecision> assigned, Action<IReadOnlyDictionary<string, ConflictDecision>?> done, bool bulk = false)
    {
        var dialog = new ConflictRenameDialog(app, batch, items, existing, assigned, bulk);
        DialogScope.Show(app, from, dialog, d => done(d.Result));
    }

    public override void RequestStop()
    {
        if (!DialogScope.Stop(this)) base.RequestStop();
    }

    protected override bool OnAccepting(CommandEventArgs args)
    {
        Accept();
        return true;
    }

    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc) { RequestStop(); return true; }
        if (key == Key.Enter && _field.HasFocus) { Accept(); return true; }
        return base.OnKeyDown(key);
    }
}
