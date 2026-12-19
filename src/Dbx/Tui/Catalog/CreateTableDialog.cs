using System.Collections.ObjectModel;
using Dbx.Core;
using Dbx.Core.Catalog;
using Dbx.Core.Providers;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tui;

internal sealed class CreateTableDialog : Dialog<(string Name, string Sql)?>
{
    private readonly IApplication _app;
    private readonly ProviderInfo _provider;
    private readonly List<NewColumn> _columns = [];
    private readonly Label _error;
    internal TextField SchemaField { get; }
    internal TextField NameField { get; }
    internal ListView ColumnsList { get; }
    internal string ErrorText => _error.Text;
    internal IReadOnlyList<NewColumn> Columns => _columns;

    internal CreateTableDialog(IApplication app, ProviderInfo provider)
    {
        _app = app;
        _provider = provider;
        Title = "Create table";
        Width = Dim.Func(_ => Math.Max(1, Math.Min(76, app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(22, app.Screen.Height)));
        SchemaField = new TextField { X = 10, Y = 0, Width = Dim.Fill(), Height = 1 };
        NameField = new TextField { X = 10, Y = 1, Width = Dim.Fill(), Height = 1 };
        ColumnsList = new ColumnList(HandleListKey) { X = 0, Y = 4, Width = Dim.Fill(), Height = Dim.Fill(4) };
        _error = LiteralLabel.Literal(new Label { X = 0, Y = Pos.AnchorEnd(3), Width = Dim.Fill(), Height = 1 });
        var addColumn = new Button { X = 0, Y = 2, Text = "Add" };
        var editColumn = new Button { X = 12, Y = 2, Text = "Edit" };
        var removeColumn = new Button { X = 24, Y = 2, Text = "Remove" };
        addColumn.Accepting += (_, e) => { e.Handled = true; HandleListKey(Key.InsertChar); };
        editColumn.Accepting += (_, e) => { e.Handled = true; HandleListKey(Key.F2); };
        removeColumn.Accepting += (_, e) => { e.Handled = true; HandleListKey(Key.Delete); };
        Add(addColumn, editColumn, removeColumn);
        Add(new Label { X = 0, Y = 0, Text = "Schema:" }, SchemaField,
            new Label { X = 0, Y = 1, Text = "Table:" }, NameField,
            new Label { X = 0, Y = 3, Text = "Columns (Ins add, F2 edit, Del remove):" }, ColumnsList, _error);
        var cancel = new Button { Text = "Cancel" };
        cancel.Accepting += (_, e) => { e.Handled = true; Cancel(); };
        var preview = new Button { Text = "Preview SQL" };
        AddButton(cancel);
        AddButton(preview);
        preview.IsDefault = true;
        cancel.IsDefault = false;
        RefreshList(0);
        NameField.SetFocus();
        TabRing.Attach(this);
    }

    public static (string Name, string Sql)? Ask(IApplication app, ProviderInfo provider)
    {
        using var dialog = new CreateTableDialog(app, provider);
        app.Run(dialog);
        return dialog.Result;
    }

    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc)
        {
            Cancel();
            return true;
        }

        if (key == Key.InsertChar || key == Key.F2)
        {
            return HandleListKey(key);
        }

        return base.OnKeyDown(key);
    }

    protected override bool OnAccepting(CommandEventArgs args)
    {
        args.Handled = true;
        try
        {
            string sql = CreateTable.Script(_provider, SchemaField.Text, NameField.Text, _columns);
            Result = (NameField.Text, sql);
            _app.RequestStop(this);
        }
        catch (DbxException ex) { _error.Text = ex.Message; }
        return true;
    }

    private void Cancel() { Result = null; _app.RequestStop(this); }
    private bool HandleListKey(Key key)
    {
        int index = ColumnsList.SelectedItem ?? -1;
        if (key == Key.InsertChar || key == Key.F2)
        {
            bool edit = key == Key.F2;
            if (edit && (index < 0 || index >= _columns.Count)) return true;
            var column = ColumnDialog.Ask(_app, _provider, edit ? _columns[index] : null);
            if (column is not null)
            {
                if (edit) _columns[index] = column;
                else { _columns.Add(column); index = _columns.Count - 1; }
                RefreshList(index);
            }
            return true;
        }
        if (key == Key.Delete)
        {
            if (index >= 0 && index < _columns.Count) { _columns.RemoveAt(index); RefreshList(index); }
            return true;
        }
        return false;
    }

    private void RefreshList(int index)
    {
        var rows = _columns.Select(column =>
        {
            string nullability = column.Nullable && !column.PrimaryKey ? "NULL" : "NOT NULL";
            string key = column.PrimaryKey ? "  PRIMARY KEY" : "";
            return $"{column.Name}  {column.DataType}  {nullability}{key}";
        });
        ColumnsList.Source = new ListWrapper<string>(new ObservableCollection<string>(rows));
        ColumnsList.SelectedItem = _columns.Count == 0 ? null : Math.Clamp(index, 0, _columns.Count - 1);
        ColumnsList.EnsureSelectedItemVisible();
    }

    private sealed class ColumnList(Func<Key, bool> handle) : ListView
    {
        protected override bool OnKeyDown(Key key) => handle(key) || base.OnKeyDown(key);
    }
}

internal sealed class ColumnDialog : Dialog<NewColumn?>
{
    private readonly IApplication _app;
    private readonly Label _error;
    private readonly ChoicePicker _picker;
    private readonly PickerOutsideClick _outsideClick;
    private readonly ProviderInfo _provider;
    internal TextField NameField { get; }
    internal TextField TypeField { get; }
    internal CheckBox NullableBox { get; }
    internal CheckBox PrimaryKeyBox { get; }
    internal string ErrorText => _error.Text;

    internal ColumnDialog(IApplication app, ProviderInfo provider, NewColumn? column)
    {
        _app = app;
        _provider = provider;
        Title = column is null ? "Add column" : "Edit column";
        Width = Dim.Func(_ => Math.Max(1, Math.Min(60, app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(16, app.Screen.Height)));
        NameField = new TextField { X = 10, Y = 0, Width = Dim.Fill(), Height = 1, Text = column?.Name ?? "" };
        TypeField = new TextField { X = 10, Y = 1, Width = Dim.Fill(), Height = 1, Text = column?.DataType ?? "" };
        NullableBox = new CheckBox { X = 0, Y = 3, Text = "Nullable", Value = column?.Nullable != false ? CheckState.Checked : CheckState.UnChecked };
        PrimaryKeyBox = new CheckBox { X = 18, Y = 3, Text = "Primary key", Value = column?.PrimaryKey == true ? CheckState.Checked : CheckState.UnChecked };
        _error = LiteralLabel.Literal(new Label { X = 0, Y = Pos.AnchorEnd(3), Width = Dim.Fill(), Height = 1 });
        Add(new Label { X = 0, Y = 0, Text = "Name:" }, NameField, new Label { X = 0, Y = 1, Text = "Type:" }, TypeField, NullableBox, PrimaryKeyBox, _error);
        _picker = ChoicePicker.ForField(this, TypeField, CreateTable.Types(provider), suggest: true);
        _outsideClick = new PickerOutsideClick(app, this, TypeField, _picker);
        var cancel = new Button { Text = "Cancel" };
        cancel.Accepting += (_, e) => { e.Handled = true; Cancel(); };
        var ok = new Button { Text = "OK" };
        AddButton(cancel);
        AddButton(ok);
        ok.IsDefault = true;
        cancel.IsDefault = false;
        NameField.SetFocus();
        TabRing.Attach(this);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _outsideClick.Dispose();
        base.Dispose(disposing);
    }

    internal static NewColumn? Ask(IApplication app, ProviderInfo provider, NewColumn? column)
    {
        using var dialog = new ColumnDialog(app, provider, column);
        app.Run(dialog);
        return dialog.Result;
    }

    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc && !_picker.IsOpen) { Cancel(); return true; }
        return base.OnKeyDown(key);
    }

    protected override bool OnAccepting(CommandEventArgs args)
    {
        args.Handled = true;
        if (string.IsNullOrWhiteSpace(NameField.Text)) { _error.Text = "Enter a column name."; return true; }
        if (string.IsNullOrWhiteSpace(TypeField.Text)) { _error.Text = "Enter a column type."; return true; }
        var column = new NewColumn(NameField.Text, TypeField.Text, NullableBox.Value == CheckState.Checked, PrimaryKeyBox.Value == CheckState.Checked);
        try
        {
            CreateTable.Script(_provider, "", "placeholder", [column]);
        }
        catch (DbxException ex)
        {
            _error.Text = ex.Message;
            return true;
        }

        Result = column;
        _app.RequestStop(this);
        return true;
    }

    private void Cancel() { Result = null; _app.RequestStop(this); }
}
