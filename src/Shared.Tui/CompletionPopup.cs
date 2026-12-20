using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Shared.Tui;

/// <summary>One line of a completion list or its accompanying documentation.</summary>
public readonly record struct CompletionRow(string Text, string? Symbol = null, VisualRole Role = VisualRole.Normal);

/// <summary>A bordered list or documentation panel that leaves keyboard focus in the editor.</summary>
public sealed class CompletionPopup : View
{
    public CompletionRow[] Rows { get; set; } = [];
    public int Selected { get; set; } = -1;
    public bool Previous { get; set; }
    public bool More { get; set; }
    public event Action<int>? ItemClicked;
    public event Action<int>? Scrolled;

    public CompletionPopup()
    {
        CanFocus = false;
        Visible = false;
    }

    protected override bool OnDrawingContent(DrawContext? context)
    {
        int w = Viewport.Width, h = Viewport.Height;
        if (w < 4 || h < 3) return true;
        var normal = GetAttributeForRole(VisualRole.Normal);
        SetAttribute(normal);
        Move(0, 0);
        AddStr("┌" + new string('─', w - 2) + "┐");
        Move(0, h - 1);
        AddStr("└" + new string('─', w - 2) + "┘");
        if (Previous) { Move(w - 2, 0); AddStr("▲"); }
        if (More) { Move(w - 2, h - 1); AddStr("▼"); }
        string blank = "│" + new string(' ', w - 2) + "│";
        for (int i = 0; i < h - 2; i++)
        {
            SetAttribute(normal);
            Move(0, i + 1);
            AddStr(blank);
            if (i >= Rows.Length) continue;
            var row = Rows[i];
            var accent = normal with { Foreground = GetAttributeForRole(row.Role).Foreground };
            bool selected = i == Selected;
            int x = 1;
            Move(x, i + 1);
            if (row.Symbol != null && w >= 6)
            {
                AddStr(selected ? "▸" : " ");
                SetAttribute(accent);
                AddStr(row.Symbol);
                x += 3;
                Move(x, i + 1);
            }
            SetAttribute(selected
                ? SelectionColors.OnOwnColor(normal with { Style = TextStyle.Bold }, App?.Driver?.DefaultAttribute, dimmed: false)
                : row.Symbol == null ? accent : normal);
            AddStr(TextWidth.Truncate(TextWidth.Clean(row.Text), w - x - 1));
        }
        return true;
    }

    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (mouse.Flags.HasFlag(MouseFlags.WheeledDown) || mouse.Flags.HasFlag(MouseFlags.WheeledUp))
        {
            Scrolled?.Invoke(mouse.Flags.HasFlag(MouseFlags.WheeledDown) ? 3 : -3);
            return true;
        }
        if (mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked) && mouse.Position is { } p)
        {
            if (p.X > 0 && p.X < Viewport.Width - 1 && p.Y > 0 && p.Y <= Rows.Length)
                ItemClicked?.Invoke(p.Y - 1);
            return true;
        }
        return base.OnMouseEvent(mouse);
    }
}
