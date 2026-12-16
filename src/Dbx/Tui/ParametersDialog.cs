using Dbx.Core;
using Dbx.Core.Config;
using Dbx.Core.Execution;
using Dbx.Core.Templates;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Dbx.Tui;

/// <summary>One parameter field as the parameters dialog holds it: the text in the field, and whether NULL is checked (the field is then disabled).</summary>
/// <param name="Text">The text of the field.</param>
/// <param name="IsNull">Whether the NULL box is checked.</param>
internal sealed record ParameterEntry(string Text, bool IsNull);

/// <summary>What OK of the parameters dialog gives back: the values for the run, and the entries to remember for the query tab.</summary>
/// <param name="Values">The values, made for the query text.</param>
/// <param name="Entered">The entries of the fields, by parameter name, as they were when OK was pressed.</param>
internal sealed record ParameterAnswer(ParameterValues Values, IReadOnlyDictionary<string, ParameterEntry> Entered);

/// <summary>
/// The first state of a parameter field: the last entry the query tab had for the name when there is one; else the declared default, written as
/// the dialog shows it (a null default is a checked NULL box for a nullable parameter); else empty. Pure.
/// </summary>
internal static class ParameterPrefill
{
    /// <summary>The state of a field before the user changes it.</summary>
    /// <param name="field">The field.</param>
    /// <param name="remembered">The entry the query tab last had for the field's name, or null.</param>
    public static ParameterEntry For(ParameterField field, ParameterEntry? remembered)
    {
        ArgumentNullException.ThrowIfNull(field);
        ParameterSpec spec = field.Spec;
        if (remembered is { } last)
        {
            // A NULL remembered for a parameter that is no longer nullable (its declaration changed) is an empty text.
            return last.IsNull && !spec.Nullable ? new ParameterEntry(string.Empty, false) : last;
        }

        if (!spec.HasDefault)
        {
            return new ParameterEntry(string.Empty, false);
        }

        return spec.Default is null
            ? new ParameterEntry(string.Empty, spec.Nullable)
            : new ParameterEntry(ParameterInput.Format(spec.Type, spec.Default), false);
    }

    /// <summary>The type's name as the dialog shows it, in the spelling of the configuration file.</summary>
    /// <param name="type">The type.</param>
    public static string TypeName(ParameterType type) => type switch
    {
        ParameterType.Text => "text",
        ParameterType.Int => "int",
        ParameterType.Decimal => "decimal",
        ParameterType.Bool => "bool",
        ParameterType.Date => "date",
        ParameterType.DateTime => "datetime",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "not a known parameter type"),
    };
}

/// <summary>
/// The Parameters dialog, shown before a run of a query with parameters: one row per field with its name, its type in dim text, its text box
/// and, for a nullable parameter, a NULL box that disables the text box. OK (also Enter in a field) parses every field with
/// <see cref="ParameterInput.Parse"/> and binds the values with the query's text; a problem is named in the message line and the dialog stays
/// open with the field of the problem focused. Esc and Cancel run nothing.
/// </summary>
/// <remarks>
/// The rows scroll: the dialog is no taller than the screen, and the focused row is always in view. The values are never kept in the dialog
/// after it closes, except as the entries that the caller remembers for the query tab.
/// </remarks>
internal sealed class ParametersDialog : Dialog<ParameterAnswer?>
{
    /// <summary>The title of the dialog.</summary>
    internal const string DialogTitle = "Parameters";

    // The width limit in columns, the width of a name column at most, and the width of the NULL box.
    private const int MaxWidth = 72;
    private const int MaxNameWidth = 20;
    private const int NullWidth = 8;

    // The rows the dialog takes besides its fields and the message: the two borders, the button area (a blank row and the buttons) and a blank row above it.
    private const int MessageRows = 1;
    private const int ChromeRows = 5;

    private readonly IApplication _app;
    private readonly Func<IReadOnlyList<(string Name, object? Value)>, ParameterValues> _bind;
    private readonly List<Row> _rows = [];
    private readonly View _body;
    private readonly Label _message;
    private readonly int _nameWidth;
    private readonly int _typeWidth;
    private int _top;
    private bool _closing;

    /// <summary>Creates the dialog for the fields. It is shown when it is run.</summary>
    /// <param name="app">The running application: the dialog is sized from its screen.</param>
    /// <param name="fields">The fields, in the order they are asked for.</param>
    /// <param name="remembered">The entries the query tab had from its last dialog, by name.</param>
    /// <param name="bind">Makes the values of a run from the parsed values of the fields, by name. It throws <see cref="DbxException"/> for a value that does not fit the query.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public ParametersDialog(
        IApplication app,
        IReadOnlyList<ParameterField> fields,
        IReadOnlyDictionary<string, ParameterEntry> remembered,
        Func<IReadOnlyList<(string Name, object? Value)>, ParameterValues> bind)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(remembered);
        ArgumentNullException.ThrowIfNull(bind);
        if (fields.Count == 0)
        {
            throw new ArgumentException("A parameters dialog needs at least one field.", nameof(fields));
        }

        _app = app;
        _bind = bind;
        Title = DialogTitle;

        // Sized from the screen at every layout: the rows that fit are shown, and the rest scroll.
        Width = Dim.Func(_ => Math.Max(1, Math.Min(MaxWidth, app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(VisibleRows(app.Screen.Height) + MessageRows + ChromeRows, app.Screen.Height)));

        _nameWidth = Math.Clamp(fields.Max(field => TextWidth.Columns(field.Name)), 1, MaxNameWidth);
        _typeWidth = fields.Max(field => ParameterPrefill.TypeName(field.Spec.Type).Length);

        _body = new View
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Func(_ => VisibleRows(app.Screen.Height)),
            CanFocus = true,
        };
        for (int index = 0; index < fields.Count; index++)
        {
            AddRow(index, fields[index], remembered.GetValueOrDefault(fields[index].Name));
        }

        _message = LiteralLabel.Literal(new Label { X = 0, Y = Pos.Bottom(_body), Width = Dim.Fill(), Height = MessageRows, Text = string.Empty });
        Add(_body, _message);

        // Buttons in the order Cancel, OK, with no mnemonic: a letter typed in a field must reach the field.
        var cancel = new Button { Text = "Cancel" };
        var ok = new Button { Text = "OK" };
        cancel.Accepting += (_, e) =>
        {
            e.Handled = true;
            Cancel();
        };
        AddButton(cancel);
        AddButton(ok);

        // Terminal.Gui makes the last button the default; Enter means OK.
        ok.IsDefault = true;
        cancel.IsDefault = false;

        FocusFirstEnabled();
        TabRing.Attach(this);
    }

    /// <summary>The number of fields of the dialog, in order.</summary>
    internal int FieldCount => _rows.Count;

    /// <summary>The index of the first row shown in the dialog's body. Rows before it are scrolled out of view.</summary>
    internal int Top => _top;

    /// <summary>The message line: the problem with the values, or empty.</summary>
    internal string Message => _message.Text;

    /// <summary>The text box of a field, by name, for the tests. Null when there is no such field.</summary>
    /// <param name="name">The parameter's name.</param>
    internal TextField? FieldOf(string name) => _rows.FirstOrDefault(row => row.Field.Name == name)?.Text;

    /// <summary>The NULL box of a field, by name, or null when the field has none (it is not nullable) or there is no such field.</summary>
    /// <param name="name">The parameter's name.</param>
    internal CheckBox? NullOf(string name) => _rows.FirstOrDefault(row => row.Field.Name == name)?.Null;

    /// <summary>The type text shown for a field, by name, for the tests.</summary>
    /// <param name="name">The parameter's name.</param>
    internal string? TypeOf(string name) => _rows.FirstOrDefault(row => row.Field.Name == name)?.Type.Shown;

    /// <summary>
    /// Shows the dialog and returns its answer, or <c>null</c> when it was cancelled.
    /// </summary>
    /// <param name="app">The running application.</param>
    /// <param name="fields">The fields, in order.</param>
    /// <param name="remembered">The entries the query tab had from its last dialog, by name.</param>
    /// <param name="bind">Makes the values of a run from the parsed values of the fields.</param>
    public static ParameterAnswer? Ask(
        IApplication app,
        IReadOnlyList<ParameterField> fields,
        IReadOnlyDictionary<string, ParameterEntry> remembered,
        Func<IReadOnlyList<(string Name, object? Value)>, ParameterValues> bind)
    {
        using var dialog = new ParametersDialog(app, fields, remembered, bind);
        app.Run(dialog);
        return dialog.Result;
    }

    /// <summary>Esc cancels as Cancel does.</summary>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc)
        {
            Cancel();
            return true;
        }

        return base.OnKeyDown(key);
    }

    /// <summary>OK, or Enter in a field: validate and run, and close only when the values are made.</summary>
    protected override bool OnAccepting(CommandEventArgs args)
    {
        args.Handled = true;
        Accept();
        return true;
    }

    // The rows of the fields: a caption, the type in dim text, the text box, and the NULL box for a nullable field. Row i sits at its index less the
    // scroll offset; the focus of a row brings it into view.
    private void AddRow(int index, ParameterField field, ParameterEntry? remembered)
    {
        ParameterEntry start = ParameterPrefill.For(field, remembered);
        bool nullable = field.Spec.Nullable;
        var caption = LiteralLabel.Literal(new Label
        {
            X = 0,
            Y = index,
            Width = _nameWidth,
            Height = 1,
            Text = TextWidth.Truncate(field.Name, _nameWidth),
        });
        var type = new DimText(ParameterPrefill.TypeName(field.Spec.Type))
        {
            X = _nameWidth + 1,
            Y = index,
            Width = _typeWidth,
            Height = 1,
        };
        var text = new TextField
        {
            X = _nameWidth + _typeWidth + 2,
            Y = index,
            Width = nullable ? Dim.Fill(NullWidth) : Dim.Fill(),
            Height = 1,
            Text = start.Text,
            Enabled = !start.IsNull,
        };
        CheckBox? nullBox = null;
        if (nullable)
        {
            nullBox = new CheckBox
            {
                X = Pos.AnchorEnd(NullWidth),
                Y = index,
                Width = NullWidth,
                Height = 1,
                Text = "NULL",
                Value = start.IsNull ? CheckState.Checked : CheckState.UnChecked,
            };
            CheckBox box = nullBox;
            box.ValueChanged += (_, _) => text.Enabled = box.Value != CheckState.Checked;
            box.HasFocusChanged += (_, _) => FocusChanged(box, index);
            _body.Add(box);
        }

        text.HasFocusChanged += (_, _) => FocusChanged(text, index);
        _body.Add(caption, type, text);
        _rows.Add(new Row(field, index, caption, text, type, nullBox));
    }

    // Brings a row into view when one of its views takes the focus.
    private void FocusChanged(View view, int index)
    {
        if (view.HasFocus)
        {
            Reveal(index);
        }
    }

    // Moves the scroll so that the row is in view, and places every row at its position.
    private void Reveal(int index)
    {
        int visible = Math.Max(1, _body.Viewport.Height > 0 ? _body.Viewport.Height : VisibleRows(_app.Screen.Height));
        if (index < _top)
        {
            _top = index;
        }
        else if (index >= _top + visible)
        {
            _top = index - visible + 1;
        }

        PlaceRows();
    }

    // Sets the position of every row's views from the scroll offset: a row sits at its index less the offset, and out of the body it is clipped.
    private void PlaceRows()
    {
        foreach (Row row in _rows)
        {
            int y = row.Index - _top;
            row.Caption.Y = y;
            row.Type.Y = y;
            row.Text.Y = y;
            if (row.Null is { } box)
            {
                box.Y = y;
            }
        }
    }

    // The rows that fit in the body: at most the fields, at least one, and as many as the screen has rows for the dialog.
    private int VisibleRows(int screenHeight) => Math.Max(1, Math.Min(_rows.Count, screenHeight - MessageRows - ChromeRows));

    // Focuses the first row whose text box is enabled, which is the first row when none is disabled.
    private void FocusFirstEnabled()
    {
        Row? first = _rows.FirstOrDefault(row => row.Text.Enabled) ?? _rows.FirstOrDefault();
        first?.Text.SetFocus();
    }

    // OK: every field is parsed; a problem names the parameter and focuses its field. The values are bound with the query's text; a problem of the
    // binding is shown in the message line.
    private void Accept()
    {
        if (_closing)
        {
            return;
        }

        var entries = new Dictionary<string, ParameterEntry>(StringComparer.Ordinal);
        var bound = new List<(string Name, object? Value)>();
        foreach (Row row in _rows)
        {
            string name = row.Field.Name;
            bool isNull = row.Null is { Value: CheckState.Checked };
            entries[name] = new ParameterEntry(row.Text.Text, isNull);
            try
            {
                bound.Add((name, isNull ? null : ParameterInput.Parse(row.Field.Spec.Type, row.Text.Text)));
            }
            catch (DbxException ex)
            {
                _message.Text = $"Parameter '{name}': {ex.Message}";
                row.Text.SetFocus();
                return;
            }
        }

        try
        {
            ParameterValues values = _bind(bound);
            _closing = true;
            Result = new ParameterAnswer(values, entries);
            _app.RequestStop(this);
        }
        catch (DbxException ex)
        {
            _message.Text = ex.Message;
        }
    }

    // Ends without an answer.
    private void Cancel()
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        Result = null;
        _app.RequestStop(this);
    }

    // One field's views, as the dialog keeps them, and the field's index.
    private sealed record Row(ParameterField Field, int Index, Label Caption, TextField Text, DimText Type, CheckBox? Null);

    // A line of dim text: the type of a field. Its grey is the grid's dim colour.
    private sealed class DimText : View
    {
        private static readonly Color DimColor = new(0x80, 0x80, 0x80);

        private readonly string _text;

        public DimText(string text)
        {
            _text = text;
            CanFocus = false;
        }

        public string Shown => _text;

        protected override bool OnDrawingContent(DrawContext? context)
        {
            Attribute normal = GetAttributeForRole(VisualRole.Normal);
            Move(0, 0);
            SetAttribute(new Attribute(DimColor, normal.Background));
            AddStr(TextWidth.Truncate(_text, Viewport.Width));
            return true;
        }
    }
}
