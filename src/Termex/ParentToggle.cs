using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Termex;

/// <summary>The checkbox "Create intermediate directories (Alt+I)" of the path dialogs. Space and a click toggle it.</summary>
internal sealed class ParentToggle : View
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
