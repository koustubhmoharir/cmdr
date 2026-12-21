using System.Text;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// A row of tabs: the titles of the tabs, the selected one highlighted, and a modified tab marked with <c>*</c>. The
/// row is laid out by <see cref="TabBarLayout"/> and drawn on the bar background (<see cref="BarColors.Background"/>). The selected tab is drawn
/// in bold dark text on the yellow <see cref="SelectedBackground"/>; the other tabs, the separators and the scroll marks in the muted
/// <see cref="MutedText"/>.
/// </summary>
/// <remarks>
/// A left click (a click, not a press) on a tab's title raises <see cref="TabSelected"/> with the tab's index. The row cannot take the focus.
/// Clicks on the separators and the scroll marks do nothing.
/// </remarks>
public sealed class TabBar : View
{
    /// <summary>The background of the selected tab: the Nord yellow, which marks the tab that is shown.</summary>
    public static readonly Color SelectedBackground = new(0xEB, 0xCB, 0x8B);

    /// <summary>The text of the selected tab: the dark Nord background, so the title reads on the yellow.</summary>
    public static readonly Color SelectedText = new(0x2E, 0x34, 0x40);

    /// <summary>The text of the unselected tabs, the separators and the scroll marks: a muted grey, quieter than the selector's text.</summary>
    public static readonly Color MutedText = new(0xA3, 0xAB, 0xBA);

    private static readonly Attribute Normal = new(MutedText, BarColors.Background);
    private static readonly Attribute Selected = new(SelectedText, SelectedBackground, TextStyle.Bold);

    private IReadOnlyList<TabBarItem> _tabs = [];
    private int _selected = -1;

    /// <summary>Creates an empty row. It shows no tabs until <see cref="Show"/> is called.</summary>
    public TabBar()
    {
        CanFocus = false;
    }

    /// <summary>Raised when a left click lands on a tab's title, with the index of the tab.</summary>
    public event Action<int>? TabSelected;

    /// <summary>Raised on a middle click with the index of the tab to close, without selecting it first.</summary>
    public event Action<int>? TabCloseRequested;

    /// <summary>Raised on a right click with the tab index and its visible range.</summary>
    public event Action<TabBarRange>? TabContextRequested;

    /// <summary>Shows the tabs, replacing the ones shown.</summary>
    /// <param name="tabs">The tabs, in order.</param>
    /// <param name="selected">The index of the selected tab, or -1 for none.</param>
    /// <exception cref="ArgumentNullException"><paramref name="tabs"/> is <c>null</c>.</exception>
    public void Show(IReadOnlyList<TabBarItem> tabs, int selected)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        _tabs = tabs;
        _selected = selected;
        SetNeedsDraw();
    }

    /// <summary>The layout of the row at a width, as it is drawn. Used by the drawing and by the clicks.</summary>
    /// <param name="width">The width of the row in columns.</param>
    internal TabBarLayoutResult LayoutAt(int width) => TabBarLayout.Layout(_tabs, width, _selected);

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        // The cells of a run share one attribute: a run is the consecutive cells of the selected tab, or of the others.
        var run = new StringBuilder();
        bool? runSelected = null;
        Move(0, 0);
        foreach (TabBarCell cell in LayoutAt(Viewport.Width).Cells)
        {
            bool selected = cell.Tab >= 0 && cell.Tab == _selected;
            if (runSelected is { } previous && previous != selected)
            {
                DrawRun(run, previous);
            }

            runSelected = selected;
            run.Append(cell.Text);
        }

        if (runSelected is { } last)
        {
            DrawRun(run, last);
        }

        return true;
    }

    /// <summary>Draws a run of cells in the selected or the normal attribute, at the cursor, and clears the run.</summary>
    private void DrawRun(StringBuilder run, bool selected)
    {
        SetAttribute(selected ? Selected : Normal);
        AddStr(run.ToString());
        run.Clear();
    }

    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse)
    {
        const MouseFlags clicks = MouseFlags.LeftButtonClicked | MouseFlags.MiddleButtonClicked | MouseFlags.RightButtonClicked;
        if ((mouse.Flags & clicks) == 0 || mouse.Position is not { } position)
        {
            return base.OnMouseEvent(mouse);
        }

        foreach (TabBarRange range in LayoutAt(Viewport.Width).Ranges)
        {
            if (position.X >= range.Start && position.X < range.End)
            {
                if (mouse.Flags.HasFlag(MouseFlags.RightButtonClicked))
                {
                    TabContextRequested?.Invoke(range);
                }
                else if (mouse.Flags.HasFlag(MouseFlags.MiddleButtonClicked))
                {
                    TabCloseRequested?.Invoke(range.Tab);
                }
                else
                {
                    TabSelected?.Invoke(range.Tab);
                }
                break;
            }
        }

        return true;
    }
}
