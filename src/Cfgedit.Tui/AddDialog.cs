using Cfgedit.Core.Model;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cfgedit.Tui;

/// <summary>
/// The Add dialog: a kind chosen from the kinds the place allows, then the key or name the kind takes and the text a comment takes.
/// The kind is a drop-down: Down or a click on it opens the list of the kinds, with the current one highlighted, and Enter, Tab or a
/// click on a row picks one; Esc closes the list and, with the list closed, cancels the dialog. OK passes the request to the apply
/// function; an error it returns is shown above the buttons and the dialog stays open with the values as typed. Cancel closes it. OK
/// is the default.
/// </summary>
/// <remarks>
/// The kind is a single row, not a list, so that the key field, the text field and the error all fit a 40 by 12 screen: the list
/// opens over the rows below the kind and is cut to the room the dialog has. The dialog is sized from the screen at every layout.
/// </remarks>
internal sealed class AddDialog : Dialog<bool>, IScopedDialog
{
    /// <summary>The width limit: the dialog is no wider than this, and no wider than the screen.</summary>
    internal const int MaxWidth = 60;

    /// <summary>The height the dialog asks for: the kind, the name, the text, a blank row and the error, above the buttons.</summary>
    internal const int WantedHeight = 9;

    private const int LabelWidth = 7;

    private readonly IApplication _app;
    private readonly DocNode _parent;
    private readonly Func<AddRequest, string?> _apply;
    private readonly IReadOnlyList<AddKind> _kinds;
    private readonly ChoiceBox _kind;
    private readonly Label _kindLabel;
    private readonly Label _nameLabel;
    private readonly TextField _name;
    private readonly Label _textLabel;
    private readonly TextField _text;
    private readonly Label _error;

    private AddDialog(
        IApplication app, string title, IReadOnlyList<AddKind> kinds, DocNode parent, Func<AddRequest, string?> apply, string? name, AddKind? initial)
    {
        _app = app;
        _parent = parent;
        _apply = apply;
        _kinds = kinds;
        Title = title;

        // Sized at every layout, so the dialog follows the terminal (or its tab, when hosted in one) when it is resized.
        Width = Dim.Func(_ => Math.Max(1, Math.Min(MaxWidth, SuperView?.Viewport.Width ?? _app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(WantedHeight, SuperView?.Viewport.Height ?? _app.Screen.Height)));

        int initialIndex = initial is null ? 0 : kinds.ToList().IndexOf(initial.Value);
        _kindLabel = new Label { X = 0, Y = 0, Width = LabelWidth, Height = 1, Text = "Kind:" };
        _kind = new ChoiceBox(kinds.Select(AddKinds.Label).ToList(), initialIndex) { X = LabelWidth, Y = 0, Width = Dim.Fill() };
        _nameLabel = new Label { X = 0, Y = 1, Width = LabelWidth, Height = 1 };
        _name = new TextField { X = LabelWidth, Y = 1, Width = Dim.Fill(), Height = 1, Text = name ?? string.Empty };
        _textLabel = new Label { X = 0, Y = 2, Width = LabelWidth, Height = 1, Text = "Text:" };
        _text = new TextField { X = LabelWidth, Y = 2, Width = Dim.Fill(), Height = 1 };
        _error = new Label { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1, Text = string.Empty };
        Add(_kindLabel, _kind, _nameLabel, _name, _textLabel, _text, _error);

        var cancel = new Button { Text = "_Cancel" };
        var ok = new Button { Text = "_OK" };
        cancel.Accepting += (_, e) =>
        {
            e.Handled = true;
            Cancel();
        };
        AddButton(cancel);
        AddButton(ok);

        // Terminal.Gui makes the last button added the default; Enter means OK.
        ok.IsDefault = true;
        cancel.IsDefault = false;

        // Attached last, so that the list is drawn over the rows below the kind. Accepting a kind changes the box, which raises Changed.
        _kind.Attach(this);

        _kind.Changed += ShowFieldsForKind;
        ShowFieldsForKind();

        // The key or name comes first when the kind takes one; otherwise the kind is chosen first.
        if (_name.Visible)
        {
            _name.SetFocus();
        }
        else
        {
            _kind.SetFocus();
        }

        TabRing.Attach(this);
    }

    /// <summary>The kind the dialog has chosen, for the tests.</summary>
    internal AddKind Kind => _kinds[_kind.Index];

    /// <summary>The error shown above the buttons, or empty when there is none. For the tests.</summary>
    internal string ErrorText => _error.Text;

    /// <summary>The key or name field, for the tests.</summary>
    internal TextField NameField => _name;

    /// <summary>The text field, for the tests.</summary>
    internal TextField TextField => _text;

    /// <summary>The kind box, for the tests.</summary>
    internal View KindView => _kind;

    /// <summary>The picker of the kind's drop-down: its popup is open between Down and the pick, for the tests.</summary>
    internal ChoicePicker KindPicker => _kind.Picker!;

    /// <summary>
    /// Shows the dialog in the scope of <paramref name="from"/> (its tab) and calls <paramref name="done"/> when it closes, with true when the
    /// apply function accepted the request and false when the dialog was cancelled. Without a usable scope it runs application-modally first.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that opens the dialog, such as the window. May be <c>null</c>.</param>
    /// <param name="title">The title, such as "Add after $.items[1]".</param>
    /// <param name="kinds">The kinds the place allows, in the order they are offered. Must not be empty.</param>
    /// <param name="parent">The node the new node goes into. Its kind decides whether the kind takes a key.</param>
    /// <param name="apply">Applies the request. Returns the error to show, or null when it was applied.</param>
    /// <param name="done">Receives true when the request was accepted, false when cancelled.</param>
    /// <param name="name">The key or name the name field starts with (empty when null). Used when the key was chosen before the dialog.</param>
    /// <param name="initial">The kind the dialog starts on (the first kind when null). Must be one of <paramref name="kinds"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="kinds"/> is empty, or <paramref name="initial"/> is not one of them.</exception>
    public static void Ask(
        IApplication app,
        View? from,
        string title,
        IReadOnlyList<AddKind> kinds,
        DocNode parent,
        Func<AddRequest, string?> apply,
        Action<bool> done,
        string? name = null,
        AddKind? initial = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(kinds);
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(apply);
        ArgumentNullException.ThrowIfNull(done);
        if (kinds.Count == 0)
        {
            throw new ArgumentException("At least one kind is needed.", nameof(kinds));
        }

        if (initial is { } start && !kinds.Contains(start))
        {
            throw new ArgumentException("The starting kind is not one of the kinds offered.", nameof(initial));
        }

        DialogScope.Show(app, from, new AddDialog(app, title, kinds, parent, apply, name, initial), dialog => done(dialog.Result == true));
    }

    /// <summary>
    /// The application-modal form, for the callers that run without a tab (the tests): it runs the dialog with <c>app.Run</c> and returns true
    /// when the request was accepted.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="kinds"/> is empty, or <paramref name="initial"/> is not one of them.</exception>
    public static bool Ask(
        IApplication app, string title, IReadOnlyList<AddKind> kinds, DocNode parent, Func<AddRequest, string?> apply, string? name = null, AddKind? initial = null)
    {
        bool accepted = false;
        Ask(app, null, title, kinds, parent, apply, result => accepted = result, name, initial);
        return accepted;
    }

    /// <inheritdoc/>
    public override void RequestStop()
    {
        if (!DialogScope.Stop(this))
        {
            base.RequestStop();
        }
    }

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc)
        {
            Cancel();
            return true;
        }

        return base.OnKeyDown(key);
    }

    /// <summary>OK, or Enter in a field: apply the request, and close only when it is accepted.</summary>
    protected override bool OnAccepting(CommandEventArgs args)
    {
        args.Handled = true;
        TryAccept();
        return true;
    }

    private void TryAccept()
    {
        string? error = _apply(new AddRequest(Kind, _name.Text, _text.Text));
        if (error is null)
        {
            Result = true;
            RequestStop();
            return;
        }

        _error.Text = error;
    }

    private void Cancel()
    {
        Result = false;
        RequestStop();
    }

    // The name and text rows follow the kind. A row that a kind does not take is hidden, and the focus moves off a hidden field.
    private void ShowFieldsForKind()
    {
        string? nameLabel = AddKinds.NameLabel(_parent, Kind);
        _nameLabel.Text = nameLabel is null ? string.Empty : nameLabel + ":";
        _nameLabel.Visible = nameLabel is not null;
        _name.Visible = nameLabel is not null;
        bool takesText = AddKinds.TakesText(Kind);
        _textLabel.Text = AddKinds.TextLabel(Kind) + ":";
        _textLabel.Visible = takesText;
        _text.Visible = takesText;
        _error.Text = string.Empty;
        if ((!_name.Visible && _name.HasFocus) || (!_text.Visible && _text.HasFocus))
        {
            _kind.SetFocus();
        }

        SetNeedsDraw();
    }
}
