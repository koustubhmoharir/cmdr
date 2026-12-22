using Mdedit.Core;
using Mdedit.Core.Render;
using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Point = System.Drawing.Point;

namespace Mdedit.Tests;

/// <summary>
/// The context menu of the view: a right-click opens it at the mouse with the copy entries, and choosing an entry copies as the copy keys
/// do. The entries are chosen with the keyboard, which the menu takes while it is open.
/// </summary>
public sealed partial class MainWindowTests
{
    [Fact]
    public void A_right_click_opens_the_menu_at_the_mouse_with_the_copy_entries()
    {
        List<string> labels = [];
        Run(Opened("notes.md", Copyable), 40, 12, (app, window) =>
            Context(app, () => window.View.HandleMouse(new Mouse { Flags = MouseFlags.RightButtonClicked, Position = new Point(3, 2), ScreenPosition = new Point(5, 3) }),
                dialog =>
                {
                    labels.AddRange(dialog.Rows.Select(row => row.Label.Trim()));
                    TerminalScreen screen = TerminalHarness.Snapshot(app, dialog, 40, 12);
                    var frame = dialog.FrameToScreen();
                    Assert.Equal(MenuAnchor.Place(new System.Drawing.Rectangle(5, 3, 1, 1), 40, 12, frame.Width, frame.Height), frame.Location);
                    var filter = dialog.Filter.FrameToScreen();
                    Assert.Contains("X", screen.Text(filter.Top));
                    app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new Point(filter.Right, filter.Top) });
                }));
        Assert.Contains("Copy text", labels);
        Assert.Contains("Copy Markdown", labels);
    }

    [Fact]
    public void Choosing_Copy_Markdown_in_the_menu_copies_the_selection_as_Markdown()
    {
        var written = new List<string>();
        int bold = Copyable.IndexOf("bold", StringComparison.Ordinal);
        Session session = Run(Opened("notes.md", Copyable), 40, 12, (app, window) =>
        {
            window.WriteRaw = written.Add;
            window.View.SelectRange(new SourceRange(bold, bold + 4));
            Context(app, () => window.View.HandleMouse(new Mouse { Flags = MouseFlags.RightButtonClicked, Position = new Point(8, 2), ScreenPosition = new Point(5, 3) }),
                dialog => ChooseContext(app, dialog, "Copy Markdown"));
        });
        Assert.Equal(new[] { Osc52.Build("**bold**") }, written);
        Assert.Equal(MainWindow.CopiedSource(MarkdownSyntax.Instance), MessageLeft(session.Screens[^1]));
    }

    [Fact]
    public void The_menu_key_opens_the_menu_at_the_cursor()
    {
        List<string> labels = [];
        Run(Opened("notes.md", Copyable), 40, 12, (app, window) =>
            Context(app, () => window.NewKeyDownEvent(Key.F10.WithShift), dialog => labels.AddRange(dialog.Rows.Select(row => row.Label.Trim()))));
        Assert.Contains("Copy text", labels);
        Assert.Contains("Copy Markdown", labels);
    }

    [Fact]
    public void A_right_click_outside_the_selection_clears_it_and_places_the_cursor()
    {
        int bold = Copyable.IndexOf("bold", StringComparison.Ordinal);
        Session session = Run(Opened("notes.md", Copyable), 40, 12, (app, window) =>
        {
            window.View.SelectRange(new SourceRange(bold, bold + 4));
            Context(app, () => window.View.HandleMouse(new Mouse { Flags = MouseFlags.RightButtonClicked, Position = new Point(0, 0), ScreenPosition = new Point(5, 3) }), _ => { });
        });
        Assert.Null(session.Window.View.SelectionRange);
        Assert.Equal(Copyable.IndexOf("Title", StringComparison.Ordinal), session.Window.View.CursorOffset);
    }

    [Fact]
    public void A_right_click_on_a_heading_offers_Unfold_all_inside_and_Fold_section_after_Fold()
    {
        List<string> labels = [];
        Run(Opened("notes.md", Small), 40, 12, (app, window) =>
            Context(app, () => window.View.HandleMouse(new Mouse { Flags = MouseFlags.RightButtonClicked, Position = new Point(3, 0), ScreenPosition = new Point(5, 3) }),
                dialog => labels.AddRange(dialog.Rows.Select(row => row.Label.Trim()))));
        Assert.True(labels.IndexOf("Fold") < labels.IndexOf("Unfold all inside"));
        Assert.True(labels.IndexOf("Unfold all inside") < labels.IndexOf("Fold section"));
    }

    [Fact]
    public void Choosing_Fold_section_folds_the_section_around_the_caret()
    {
        Session session = Run(Opened("notes.md", Small), 40, 12, (app, window) =>
            Context(app, () => window.View.HandleMouse(new Mouse { Flags = MouseFlags.RightButtonClicked, Position = new Point(3, 0), ScreenPosition = new Point(5, 3) }),
                dialog => ChooseContext(app, dialog, "Fold section")));
        Assert.True(session.Window.View.IsFolded(session.Window.View.Units[0]));
    }

    [Fact]
    public void Choosing_Unfold_all_inside_unfolds_the_unit_under_the_click_and_what_is_inside_it()
    {
        Session session = Run(Opened("notes.md", Small), 40, 12, (app, window) =>
        {
            window.View.ToggleFold(window.View.Units[0]);
            Context(app, () => window.View.HandleMouse(new Mouse { Flags = MouseFlags.RightButtonClicked, Position = new Point(3, 0), ScreenPosition = window.View.ViewportToScreen(new Point(3, 0)) }),
                dialog => ChooseContext(app, dialog, "Unfold all inside"));
        });
        Assert.False(session.Window.View.IsFolded(session.Window.View.Units[0]));
    }

    private static void Context(IApplication app, Action open, Action<CommandPaletteDialog> inspect)
    {
        using var watch = WatchPalette(app, inspect);
        open();
        watch.Finish();
    }

    private static void ChooseContext(IApplication app, CommandPaletteDialog dialog, string name)
    {
        dialog.Filter.Text = name;
        Assert.Contains(dialog.Rows, row => row.Label.Trim() == name);
        app.Keyboard.RaiseKeyDownEvent(Key.Enter);
    }
}
