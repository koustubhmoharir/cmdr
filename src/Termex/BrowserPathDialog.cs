using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>A browser path with folder completion and an optional parent creation setting.</summary>
internal sealed class BrowserPathDialog : Dialog<BrowserPathDialog.Answer?>, IScopedDialog
{
    internal readonly record struct Answer(string Text, int Button, bool CreateParents = false);

    private readonly TextField _field;
    private readonly PathListAutocomplete _completion;
    private readonly ParentToggle _parents;

    private BrowserPathDialog(IApplication app, string title, string folder, string[] buttons, Answer initial)
    {
        Title = title;
        Width = Dim.Func(_ => Math.Max(1, Math.Min(50, SuperView?.Viewport.Width ?? app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(16, SuperView?.Viewport.Height ?? app.Screen.Height)));
        _field = new TextField { X = 0, Y = 0, Width = Dim.Fill(), Text = initial.Text };
        TextFieldCopy.SendToTerminal(_field);
        Add(_field);
        _parents = new ParentToggle(initial.CreateParents) { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill() };
        Add(_parents);
        _completion = new PathListAutocomplete(_field, this, () => folder, new FolderNameCache(), PathCompletionMode.Dialog);
        _field.Autocomplete = _completion;
        for (int i = 0; i < buttons.Length; i++)
        {
            int index = i;
            var button = new Button { Text = buttons[i] };
            button.Accepting += (_, e) => { e.Handled = true; Accept(index); };
            AddButton(button);
        }
        DefaultButtonIndex = initial.Button;
        _completion.AddPopup();
        _field.SelectAll();
        TabRing.Attach(this);
    }

    internal static void Ask(IApplication app, View from, string title, string folder, string[] buttons, Answer initial, Action<Answer?> done)
    {
        var dialog = new BrowserPathDialog(app, title, folder, buttons, initial);
        DialogScope.Show(app, from, dialog, closed => done(closed.Result));
    }

    private void Accept(int button)
    {
        Result = new Answer(_field.Text, button, _parents.Checked);
        RequestStop();
    }

    public override void RequestStop()
    {
        if (!DialogScope.Stop(this)) base.RequestStop();
    }

    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.I.WithAlt) { _parents.Toggle(); return true; }
        if (_field.HasFocus && _completion.Popup.Visible && (key == Key.Enter || key == Key.Esc))
        {
            _completion.ProcessKey(key);
            return true;
        }
        if (key == Key.Esc) { RequestStop(); return true; }
        if (key == Key.Enter)
        {
            int focused = Array.FindIndex(Buttons, button => button.HasFocus);
            Accept(focused >= 0 ? focused : DefaultButtonIndex ?? 0);
            return true;
        }
        return base.OnKeyDown(key);
    }

    private sealed class ParentToggle : View
    {
        internal bool Checked { get; private set; }

        internal ParentToggle(bool value)
        {
            Checked = value;
            Height = 1;
            CanFocus = true;
            TabStop = TabBehavior.TabStop;
        }

        internal void Toggle() { Checked = !Checked; SetNeedsDraw(); }

        protected override bool OnDrawingContent(DrawContext? context)
        {
            var normal = GetAttributeForRole(VisualRole.Normal);
            SetAttribute(HasFocus ? SelectionColors.OnOwnColor(normal with { Style = TextStyle.Bold }, App?.Driver?.DefaultAttribute, false) : normal);
            Move(0, 0);
            AddStr(TextWidth.Truncate($"[{(Checked ? 'x' : ' ')}]", Viewport.Width));
            SetAttribute(normal);
            if (Viewport.Width > 3)
                AddStr(TextWidth.Truncate(" Create intermediate directories (Alt+I)", Viewport.Width - 3));
            return true;
        }

        protected override bool OnKeyDown(Key key)
        {
            if (key == Key.Space) { Toggle(); return true; }
            return base.OnKeyDown(key);
        }

        protected override bool OnMouseEvent(Mouse mouse)
        {
            if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked)) return base.OnMouseEvent(mouse);
            SetFocus();
            Toggle();
            return true;
        }
    }
}
