using System.Collections.ObjectModel;
using Cmdr.Core.Session;
using Shared.Processes;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cmdr.Tui;

/// <summary>
/// Asks for the values of the input placeholders of the commands about to start. One field per input, in order, all
/// empty. OK validates (errors are shown and the dialog stays open) and returns the values by name. Esc or Cancel returns
/// null and nothing starts.
/// </summary>
/// <remarks>
/// An input whose values were listed (see <c>inputChoices</c>) is a pick field: typing filters the listed values, a popup shows
/// the matches, Up and Down move in it, and Enter or Tab puts the highlighted value into the field (Down on an empty field shows
/// all of them). OK then accepts only a listed value, or an empty one when the input allows it. An input whose listing failed is
/// free text, and the failure is shown under the fields. A hidden input is always free text: its choices are not shown.
/// </remarks>
internal sealed class InputDialog : Dialog<IReadOnlyDictionary<string, string>>
{
    private const int MinFieldWidth = 30;
    private const int MaxFieldWidth = 60;
    private const int MaxPopupRows = 8;

    private readonly IApplication _app;
    private readonly IReadOnlyList<InputRequest> _requests;
    private readonly TextField[] _fields;
    private readonly Label[] _labels;
    private readonly View _form;
    private readonly int _widestLabelWidth;
    private readonly int _rowCount;

    // The listed values of each pick field, by request index; null for free text.
    private readonly IReadOnlyList<string>?[] _listed;

    // The popup of the listed values. One is shown at a time, below or above the pick field it belongs to (_popupField).
    private readonly ListView _popup;
    private IReadOnlyList<string> _popupValues = Array.Empty<string>();
    private int _popupField = -1;

    // True while a value is put into a field by the popup, so that the change does not reopen the popup.
    private bool _accepting;

    // The width and the x of the fields, as ResizeFields sets them.
    private int _fieldX;
    private int _fieldWidth;

    /// <param name="app">The application, for the message boxes and the screen size.</param>
    /// <param name="what">What is being started, shown in the title: a command name, a group path or "N commands".</param>
    /// <param name="requests">The inputs, in order. Must not be empty.</param>
    /// <param name="choices">The outcomes of listing the inputs' values, by input name, or null when none were listed (see <see cref="Ask"/>).</param>
    private InputDialog(
        IApplication app,
        string what,
        IReadOnlyList<InputRequest> requests,
        IReadOnlyDictionary<string, InputChoicesOutcome>? choices)
    {
        ArgumentNullException.ThrowIfNull(requests);
        if (requests.Count == 0)
        {
            throw new ArgumentException("At least one input is needed.", nameof(requests));
        }

        _app = app;
        _requests = requests;
        Title = "Inputs: " + what;

        // Labels are the names; optional inputs say so. The fields follow the longest label.
        List<string> labels = requests.Select(LabelOf).ToList();
        _widestLabelWidth = labels.Max(label => label.Length) + 1;
        int labelWidth = Math.Min(_widestLabelWidth, Math.Max(1, _app.Screen.Width - MinFieldWidth - 5));
        int fieldWidth = Math.Clamp(_app.Screen.Width - labelWidth - 6, 1, MaxFieldWidth);

        // A hidden input is never a pick field. A listing that failed is shown under the fields, one line each.
        _listed = new IReadOnlyList<string>?[requests.Count];
        var notes = new List<string>();
        for (int i = 0; i < requests.Count; i++)
        {
            if (requests[i].Hidden || choices is null || !choices.TryGetValue(requests[i].Name, out InputChoicesOutcome? outcome))
            {
                continue;
            }

            if (outcome.Succeeded)
            {
                _listed[i] = outcome.Choices;
            }
            else if (outcome.Failure is { } failure)
            {
                notes.Add($"{requests[i].Name}: {failure}");
            }
        }

        _rowCount = requests.Count + notes.Count;

        // Sized from the screen at every layout, so the dialog follows the terminal when it is resized.
        Width = Dim.Func(_ => DialogWidth(_app.Screen.Width));

        // Two border rows and the button area (a blank row, the buttons and their shadow).
        Height = Dim.Func(_ => Math.Max(1, Math.Min(_rowCount + 6, _app.Screen.Height)));

        _fields = new TextField[requests.Count];
        _labels = new Label[requests.Count];
        _form = new View
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            // As tall as the dialog's visible area (its Viewport), so every visible row is a field row.
            Height = Dim.Func(_ => Viewport.Height),
            ContentSizeTracksViewport = false,
            CanFocus = true,
            TabStop = TabBehavior.TabGroup,
        };
        _form.SetContentHeight(_rowCount);
        _form.ViewportSettings = ViewportSettingsFlags.ClipContentOnly;
        var views = new List<View>();
        for (int i = 0; i < requests.Count; i++)
        {
            _labels[i] = new Label { Text = labels[i], X = 0, Y = i, Width = labelWidth };
            views.Add(_labels[i]);
            // A hidden input is masked. TextField then refuses to copy or cut its text, and kills do not copy it.
            _fields[i] = new TextField { X = labelWidth, Y = i, Width = fieldWidth, TabStop = TabBehavior.TabStop, Secret = requests[i].Hidden };
            views.Add(_fields[i]);
            _fields[i].HasFocusChanged += (_, _) => RevealFocusedField();
            if (_listed[i] is not null)
            {
                AttachPicker(i);
            }
        }

        for (int note = 0; note < notes.Count; note++)
        {
            views.Add(new Label { Text = notes[note], X = 0, Y = requests.Count + note, Width = Dim.Fill() });
        }

        _form.Add(views.ToArray());
        Add(_form);

        // OK and Enter in a text field both reach OnAccepting. Cancel ends the dialog without a result.
        var ok = new Button { Text = "_OK" };
        var cancel = new Button { Text = "_Cancel" };
        cancel.Accepting += (_, e) =>
        {
            e.Handled = true;
            _app.RequestStop(this);
        };
        AddButton(ok);
        AddButton(cancel);

        // Terminal.Gui makes the last button added the default; Enter must mean OK.
        ok.IsDefault = true;
        cancel.IsDefault = false;

        // Added last, so that it is drawn over the fields and the buttons. It never has the focus: the pick field keeps it.
        _popup = new ListView { X = 0, Y = 0, Width = 1, Height = 1, CanFocus = false, Visible = false };
        Add(_popup);

        _form.ViewportChanged += (_, _) => ResizeFields();
        ResizeFields();
    }

    /// <summary>
    /// Shows the dialog and returns the values by input name, or null when it was cancelled.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="what">What is being started, shown in the title.</param>
    /// <param name="requests">The inputs, in order. Must not be empty.</param>
    /// <param name="choices">
    /// The outcomes of listing the inputs' values (see <see cref="Cmdr.Core.Session.Session.RunInputChoicesAsync"/>), by input name. An
    /// input without an outcome is free text. Null when nothing was listed.
    /// </param>
    public static IReadOnlyDictionary<string, string>? Ask(
        IApplication app,
        string what,
        IReadOnlyList<InputRequest> requests,
        IReadOnlyDictionary<string, InputChoicesOutcome>? choices = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        using var dialog = new InputDialog(app, what, requests, choices);
        app.Run(dialog);
        return dialog.Result;
    }

    /// <summary>The listed values the popup shows now, in order: empty when it is closed. For the tests.</summary>
    internal IReadOnlyList<string> PopupValues => _popup.Visible ? _popupValues : Array.Empty<string>();

    /// <summary>The highlighted value of the popup, or null when it is closed. For the tests.</summary>
    internal string? PopupHighlighted => _popup.Visible && _popup.SelectedItem is int position && position < _popupValues.Count
        ? _popupValues[position]
        : null;

    private static string LabelOf(InputRequest request) =>
        request.AllowEmpty ? request.Name + " (optional)" : request.Name;

    /// <summary>The dialog's width on a screen this wide: room for the longest label and a field, within the screen.</summary>
    private int DialogWidth(int screenWidth)
    {
        int labelWidth = Math.Min(_widestLabelWidth, Math.Max(1, screenWidth - MinFieldWidth - 5));
        int fieldWidth = Math.Clamp(screenWidth - labelWidth - 6, 1, MaxFieldWidth);
        return Math.Max(1, Math.Min(labelWidth + fieldWidth + 4, screenWidth));
    }

    private void ResizeFields()
    {
        int labelWidth = Math.Min(_widestLabelWidth, Math.Max(1, _form.Viewport.Width - MinFieldWidth - 1));
        int fieldWidth = Math.Max(1, Math.Min(MaxFieldWidth, _form.Viewport.Width - labelWidth - 1));
        _fieldX = labelWidth;
        _fieldWidth = fieldWidth;
        for (int i = 0; i < _fields.Length; i++)
        {
            _labels[i].Width = labelWidth;
            _fields[i].X = labelWidth;
            _fields[i].Width = fieldWidth;
        }
        RevealFocusedField();
    }

    private void RevealFocusedField()
    {
        TextField? focused = _fields.FirstOrDefault(field => field.HasFocus);
        if (focused is null || _form.Viewport.Height <= 0)
        {
            return;
        }

        int focusedRow = Array.IndexOf(_fields, focused);
        int top = _form.Viewport.Y;
        if (focusedRow < top)
        {
            _form.Viewport = new System.Drawing.Rectangle(_form.Viewport.X, focusedRow, _form.Viewport.Width, _form.Viewport.Height);
        }
        else if (focusedRow >= top + _form.Viewport.Height)
        {
            _form.Viewport = new System.Drawing.Rectangle(_form.Viewport.X, focusedRow - _form.Viewport.Height + 1, _form.Viewport.Width, _form.Viewport.Height);
        }
    }

    /// <summary>Makes the field of a listed input a pick field: its text filters the popup, and its keys go to the popup first.</summary>
    private void AttachPicker(int index)
    {
        TextField field = _fields[index];
        field.TextChanged += (_, _) =>
        {
            if (!_accepting)
            {
                ShowChoices(index);
            }
        };
        field.HasFocusChanged += (_, _) =>
        {
            if (!field.HasFocus && _popupField == index)
            {
                ClosePopup();
            }
        };

        // Handled here, before the field's own bindings: a key the popup takes is not typed, and Enter or Tab is not OK or the next field.
        field.KeyDown += (_, key) =>
        {
            if (key is not null && HandlePickerKey(index, key))
            {
                key.Handled = true;
            }
        };
    }

    /// <summary>The keys of a pick field. Returns true when the key is taken: Down opens the popup, and with the popup open Up and Down move, Enter and Tab accept, Esc closes it.</summary>
    private bool HandlePickerKey(int index, Key key)
    {
        bool open = _popup.Visible && _popupField == index;
        if (!open)
        {
            return key == Key.CursorDown && ShowChoices(index);
        }

        if (key == Key.CursorDown)
        {
            _popup.MoveDown();
            return true;
        }

        if (key == Key.CursorUp)
        {
            _popup.MoveUp();
            return true;
        }

        if (key == Key.Enter || key == Key.Tab)
        {
            AcceptHighlighted(index);
            return true;
        }

        if (key == Key.Esc)
        {
            ClosePopup();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Opens the popup with the listed values that match the field's text, or refreshes it when it is open, with the first match
    /// highlighted. Closes it when nothing matches. True when the popup is open afterwards.
    /// </summary>
    private bool ShowChoices(int index)
    {
        IReadOnlyList<string>? listed = _listed[index];
        if (listed is null)
        {
            return false;
        }

        IReadOnlyList<string> matches = InputForm.Matching(listed, _fields[index].Text ?? string.Empty);
        if (matches.Count == 0)
        {
            ClosePopup();
            return false;
        }

        _popupField = index;
        _popupValues = matches;
        _popup.Source = new ListWrapper<string>(new ObservableCollection<string>(matches));
        _popup.SelectedItem = 0;
        PlacePopup(index, matches.Count);
        _popup.Visible = true;
        _popup.SetNeedsDraw();
        return true;
    }

    /// <summary>Puts the popup under the field's row, or above it when the dialog has no room below, over the field's width.</summary>
    private void PlacePopup(int index, int count)
    {
        int height = Math.Min(count, MaxPopupRows);
        int row = index - _form.Viewport.Y;
        int below = row + 1;
        int top = below + height <= Viewport.Height ? below : Math.Max(0, row - height);
        _popup.X = _fieldX;
        _popup.Y = top;
        _popup.Width = _fieldWidth;
        _popup.Height = height;
    }

    private void ClosePopup()
    {
        _popup.Visible = false;
        _popupField = -1;
        _popupValues = Array.Empty<string>();
    }

    /// <summary>Puts the highlighted value into the field and closes the popup. The field keeps the focus.</summary>
    private void AcceptHighlighted(int index)
    {
        string? value = PopupHighlighted;
        ClosePopup();
        if (value is null)
        {
            return;
        }

        _accepting = true;
        try
        {
            _fields[index].Text = value;
        }
        finally
        {
            _accepting = false;
        }
    }

    /// <summary>OK, or Enter in a field: validate, and close only when the values are accepted.</summary>
    protected override bool OnAccepting(CommandEventArgs args)
    {
        args.Handled = true;
        ClosePopup();
        if (TryAccept())
        {
            _app.RequestStop(this);
        }

        return true;
    }

    /// <summary>Validates the fields. Returns true, with <see cref="Dialog{TResult}.Result"/> set, when they are accepted.</summary>
    private bool TryAccept()
    {
        IReadOnlyList<string> values = _fields.Select(field => field.Text).ToList();
        IReadOnlyList<string> errors = InputForm.Validate(_requests, values)
            .Concat(InputForm.ValidateChoices(_requests, values, _listed))
            .ToList();
        if (errors.Count > 0)
        {
            MessageBox.ErrorQuery(_app, "Inputs", string.Join("\n", errors), "_OK");
            return false;
        }

        Result = InputForm.Values(_requests, values);
        return true;
    }
}
