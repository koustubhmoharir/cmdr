using Mdedit.Core.Render;
using Mdedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Point = System.Drawing.Point;

namespace Mdedit.Tests;

/// <summary>
/// The Fold and Unfold entries of the context menu: the entry is there for the unit at the mouse, labelled by the unit's state, and choosing
/// it folds or unfolds that unit. A position with no unit has no fold entry.
/// </summary>
public sealed partial class MainWindowTests
{
    // Source lines: 0 "# Title", 2 "First paragraph.", 4 "## Part", 6 "Part text.". Title's section holds Part, so it hides lines 1 to 6.
    private const string Sectioned = "# Title\n\nFirst paragraph.\n\n## Part\n\nPart text.\n";

    [Fact]
    public void A_right_click_on_an_unfolded_heading_offers_Fold()
    {
        List<string> labels = [];
        Run(Opened("notes.md", Sectioned), 40, 12, (app, window) => Context(app,
            () => window.View.HandleMouse(new Mouse { Flags = MouseFlags.RightButtonClicked, Position = new Point(3, 0), ScreenPosition = new Point(5, 0) }),
            dialog => labels.AddRange(dialog.Rows.Select(row => row.Label.Trim()))));
        Assert.Contains("Fold", labels);
        Assert.DoesNotContain("Unfold", labels);
    }

    [Fact]
    public void Choosing_Fold_in_the_menu_folds_the_unit_at_the_mouse()
    {
        Session session = Run(Opened("notes.md", Sectioned), 40, 12, (app, window) => Context(app,
            () => window.View.HandleMouse(new Mouse { Flags = MouseFlags.RightButtonClicked, Position = new Point(3, 0), ScreenPosition = new Point(5, 0) }),
            dialog => ChooseContext(app, dialog, "Fold")));
        Assert.Equal(Row("▸ Title … 6 lines"), session.Screens[^1].Line(0));
    }

    [Fact]
    public void Choosing_Unfold_in_the_menu_on_a_folded_heading_unfolds_it()
    {
        Session session = Run(Opened("notes.md", Sectioned), 40, 12, (app, window) =>
        {
            Context(app, () => window.View.HandleMouse(new Mouse { Flags = MouseFlags.RightButtonClicked, Position = new Point(3, 0), ScreenPosition = new Point(5, 0) }),
            dialog => ChooseContext(app, dialog, "Fold"));
            Context(app, () => window.View.HandleMouse(new Mouse { Flags = MouseFlags.RightButtonClicked, Position = new Point(3, 0), ScreenPosition = new Point(5, 0) }),
            dialog => ChooseContext(app, dialog, "Unfold"));
        });
        Assert.Equal(Row("▾ Title"), session.Screens[^1].Line(0));
    }

    [Fact]
    public void A_right_click_where_no_unit_is_has_no_fold_entry()
    {
        List<string> labels = [];
        Run(Opened("notes.md", "Just text, with no heading.\n"), 40, 12, (app, window) => Context(app,
            () => window.View.HandleMouse(new Mouse { Flags = MouseFlags.RightButtonClicked, Position = new Point(3, 0), ScreenPosition = new Point(5, 0) }),
            dialog => labels.AddRange(dialog.Rows.Select(row => row.Label.Trim()))));
        Assert.DoesNotContain(labels, label => label.Contains("Fold", StringComparison.Ordinal));
    }
}
