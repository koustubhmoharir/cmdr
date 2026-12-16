using Cmdr.Core.Session;
using Shared.Processes;
using Shared.Tui;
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
/// An input whose values were listed (see <c>inputChoices</c>) is a pick field, made by <see cref="ChoicePicker.ForField"/>: typing
/// filters the listed values, a popup shows the matches below the field (above it when there is no room below), Up and Down move in
/// it, and Enter or Tab puts the highlighted
/// value into the field, as does a click on a value, with the cursor at its end (Down on an empty field shows all of them). The popup
/// shows up to <see cref="ChoicePicker.MaxRows"/> values and scrolls to the highlighted one;
/// the dialog is taller by as many rows as the popup needs, so the popup fits over blank rows and never covers the buttons. The
/// matching part of each value is underlined and bold, and the highlighted value is drawn in the focus colors although the popup never
/// has the focus. OK then accepts only a listed value, or an empty one when the input allows it. An input whose listing failed is
/// free text, and the failure is shown under the fields. A hidden input is always free text: its choices are not shown.
/// An input in suggest mode (see <c>inputChoices</c>) shows its values the same way, but nothing is highlighted until Down is pressed
/// (Up highlights the last value), Enter or Tab with nothing highlighted act as in a plain field, and OK accepts any value.
/// Tab and Shift+Tab move through the fields and then the buttons, and wrap from the last button to the first field and back.
/// </remarks>
internal sealed class InputDialog : Dialog<IReadOnlyDictionary<string, string>>, IScopedDialog
{
    private const int MinFieldWidth = 30;
    private const int MaxFieldWidth = 60;

    private readonly IApplication _app;
    private readonly IReadOnlyList<InputRequest> _requests;
    private readonly TextField[] _fields;
    private readonly Label[] _labels;
    private readonly View _form;
    private readonly int _widestLabelWidth;
    private readonly int _rowCount;

    // The blank rows added below the form for the popup: the longest listed list, up to ChoicePicker.MaxRows; 0 without a pick field.
    private readonly int _extraRows;

    // The listed values of each pick field, by request index, as shown; null for free text.
    private readonly IReadOnlyList<string>?[] _listed;

    // The listed values each pick field is checked against on OK, by request index. Null for free text, and for a suggest input,
    // which accepts any value.
    private readonly IReadOnlyList<string>?[] _enforced;

    // Whether each pick field is in suggest mode (see InputChoicesOutcome.Suggest), by request index.
    private readonly bool[] _suggest;

    // The picker of each pick field, by request index; null for free text. At most one popup is shown at a time: the one of the focused field.
    private readonly ChoicePicker?[] _pickers;

    /// <param name="app">The application, for the error boxes and the screen size.</param>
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
        _enforced = new IReadOnlyList<string>?[requests.Count];
        _suggest = new bool[requests.Count];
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
                _enforced[i] = outcome.Suggest ? null : outcome.Choices;
                _suggest[i] = outcome.Suggest;
            }
            else if (outcome.Failure is { } failure)
            {
                notes.Add($"{requests[i].Name}: {failure}");
            }
        }

        _rowCount = requests.Count + notes.Count;
        _extraRows = Math.Min(ChoicePicker.MaxRows, _listed.Where(listed => listed is not null).Select(listed => listed!.Count).DefaultIfEmpty(0).Max());

        // Sized from the screen at every layout, so the dialog follows the terminal when it is resized.
        Width = Dim.Func(_ => DialogWidth(_app.Screen.Width));

        // Two border rows and the button area (a blank row and the buttons), and the blank rows the popup needs.
        Height = Dim.Func(_ => Math.Max(1, Math.Min(_rowCount + 4 + _extraRows, _app.Screen.Height)));

        _fields = new TextField[requests.Count];
        _labels = new Label[requests.Count];
        _pickers = new ChoicePicker?[requests.Count];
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
            RequestStop();
        };
        AddButton(ok);
        AddButton(cancel);

        // Terminal.Gui makes the last button added the default; Enter must mean OK.
        ok.IsDefault = true;
        cancel.IsDefault = false;

        // Each popup is added last, so that it is drawn over the fields and the buttons. It never has the focus: its pick field keeps it.
        for (int i = 0; i < requests.Count; i++)
        {
            if (_listed[i] is not null)
            {
                _pickers[i] = ChoicePicker.ForField(this, _fields[i], _listed[i]!, _suggest[i]);
            }
        }

        _form.ViewportChanged += (_, _) => ResizeFields();
        ResizeFields();
    }

    /// <summary>
    /// Shows the dialog in the scope of <paramref name="from"/> (see <see cref="DialogScope.Show{TDialog}"/>) and gives the values by input
    /// name to <paramref name="done"/> when it closes, or null when it was cancelled. Nothing starts before that.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that opens the dialog: the controller's window. May be <c>null</c> (application-modal).</param>
    /// <param name="what">What is being started, shown in the title.</param>
    /// <param name="requests">The inputs, in order. Must not be empty.</param>
    /// <param name="choices">
    /// The outcomes of listing the inputs' values (see <see cref="Cmdr.Core.Session.Session.RunInputChoicesAsync"/>), by input name. An
    /// input without an outcome is free text. Null when nothing was listed.
    /// </param>
    /// <param name="done">Receives the values, or null when cancelled.</param>
    public static void Ask(
        IApplication app,
        View? from,
        string what,
        IReadOnlyList<InputRequest> requests,
        IReadOnlyDictionary<string, InputChoicesOutcome>? choices,
        Action<IReadOnlyDictionary<string, string>?> done)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(done);
        var dialog = new InputDialog(app, what, requests, choices);
        DialogScope.Show(app, from, dialog, closed => done(closed.Result));
    }

    /// <inheritdoc/>
    public override void RequestStop()
    {
        if (!DialogScope.Stop(this))
        {
            base.RequestStop();
        }
    }

    /// <summary>The listed values the popup shows now, in order: empty when it is closed. For the tests.</summary>
    internal IReadOnlyList<string> PopupValues => OpenPicker()?.Shown ?? Array.Empty<string>();

    /// <summary>The highlighted value of the popup, or null when it is closed. For the tests.</summary>
    internal string? PopupHighlighted => OpenPicker()?.Highlighted;

    /// <summary>The picker whose popup is open, or null when none is.</summary>
    private ChoicePicker? OpenPicker() => _pickers.FirstOrDefault(picker => picker is { IsOpen: true });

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

    /// <summary>
    /// Tab and Shift+Tab (<see cref="TabBehavior.TabStop"/>) move focus along one ring: the fields in order, then the buttons (OK, Cancel),
    /// wrapping at both ends. The fields sit in a tab group and the buttons in the dialog's button area, and each of those wraps among its
    /// own views, so the dialog moves the focus itself. Other navigation (F6, the tab group) is left to the base class.
    /// </summary>
    protected override bool OnAdvancingFocus(NavigationDirection direction, TabBehavior? behavior)
    {
        if (behavior != TabBehavior.TabStop)
        {
            return base.OnAdvancingFocus(direction, behavior);
        }

        List<View> ring = _fields.Cast<View>().Concat(Buttons).Where(view => view.Visible && view.Enabled && view.CanFocus).ToList();
        if (ring.Count == 0)
        {
            return base.OnAdvancingFocus(direction, behavior);
        }

        int current = ring.FindIndex(view => view.HasFocus);
        int target = current switch
        {
            < 0 when direction == NavigationDirection.Forward => 0,
            < 0 => ring.Count - 1,
            _ => (current + (direction == NavigationDirection.Forward ? 1 : ring.Count - 1)) % ring.Count,
        };
        return ring[target].SetFocus();
    }

    /// <summary>OK, or Enter in a field: validate, and close only when the values are accepted.</summary>
    protected override bool OnAccepting(CommandEventArgs args)
    {
        args.Handled = true;
        foreach (ChoicePicker? picker in _pickers)
        {
            picker?.Close();
        }

        if (TryAccept())
        {
            RequestStop();
        }

        return true;
    }

    /// <summary>Validates the fields. Returns true, with <see cref="Dialog{TResult}.Result"/> set, when they are accepted.</summary>
    private bool TryAccept()
    {
        IReadOnlyList<string> values = _fields.Select(field => field.Text).ToList();
        IReadOnlyList<string> errors = InputForm.Validate(_requests, values)
            .Concat(InputForm.ValidateChoices(_requests, values, _enforced))
            .ToList();
        if (errors.Count > 0)
        {
            Confirm.Error(_app, this, "Inputs", string.Join("\n", errors));
            return false;
        }

        Result = InputForm.Values(_requests, values);
        return true;
    }
}
