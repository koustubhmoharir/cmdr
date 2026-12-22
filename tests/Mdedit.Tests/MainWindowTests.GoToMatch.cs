using Mdedit.Core.Render;
using Mdedit.Tui;
using Shared.Core;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Mdedit.Tests;

/// <summary>
/// Going to a match of a search from outside the window (the browser's find in files), in view mode and edit mode, before and after the first layout: the
/// match is selected, its row is in the middle of the text, the search bar is open without the focus, and a place with no match goes to its line.
/// </summary>
public sealed partial class MainWindowTests
{
    // Thirty paragraphs, each with a blank line after it: paragraph n is on line 2n - 1. The window is 40 by 12, so with the search bar open the text has nine
    // rows, whose middle is the fifth, row 4.
    private static readonly string GoToParagraphs = string.Concat(Enumerable.Range(1, 30).Select(n => $"Paragraph {n:00} text.\n\n"));

    // The same paragraphs, with a link in paragraph 15 whose target holds the word "needle": the rendered text does not show the target.
    private static readonly string GoToLinked = string.Concat(Enumerable.Range(1, 30).Select(n =>
        n == 15 ? "Paragraph 15 has [the target](https://example.com/needle).\n\n" : $"Paragraph {n:00} text.\n\n"));

    // The matches of the paragraph 15 heading, which is on line 29.
    private const int FifteenLine = 29;
    private const string FifteenText = "Paragraph 15";
    private const int MiddleRow = 4;

    // The same row on the screen, where the search bar is above the text.
    private const int MiddleScreenRow = MiddleRow + 1;

    private static SearchQuery Query(string text) => new(text, false, false, false);

    [Fact]
    public void GoToMatch_in_view_mode_selects_the_match_with_its_row_in_the_middle_and_keeps_the_focus_in_the_view()
    {
        OpenedFile file = Opened("notes.md", GoToParagraphs);
        int start = Index(GoToParagraphs, FifteenText);

        bool viewFocus = false;
        bool fieldFocus = true;
        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.GoToMatch(Query(FifteenText), FifteenLine, 0),
            (_, window) =>
            {
                viewFocus = window.View.HasFocus;
                fieldFocus = window.Search.Bar.HasFieldFocus;
            });

        Assert.Equal(new SourceRange(start, start + FifteenText.Length), session.Window.View.SelectionRange);
        Assert.Equal(0, session.Window.Search.ActiveIndex);
        Assert.True(viewFocus);
        Assert.False(fieldFocus);
        Assert.True(session.Window.Search.IsOpen);
        Assert.Equal(MiddleScreenRow, session.Screens[^1].RowOf(FifteenText));
        Assert.Equal(ActiveBackground, AttributeOf(session.Screens[^1], FifteenText).Background);
    }

    [Fact]
    public void GoToMatch_before_the_first_layout_is_taken_by_the_first_layout_with_its_row_in_the_middle_in_view_mode()
    {
        OpenedFile file = Opened("notes.md", GoToParagraphs);
        int start = Index(GoToParagraphs, FifteenText);
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(40, 12);
        var host = new FakeEditorHost(app);
        using var window = new MainWindow(file, host, (_, _) => () => { }, display: NoLineNumbers());
        host.Window = window;
        window.ShowEditableView();
        window.ActivateSession();

        // The window has no width yet, so the view has no layout: the match waits for the first one.
        Assert.Equal(0, window.View.Viewport.Width);
        window.GoToMatch(Query(FifteenText), FifteenLine, 0);
        List<TerminalScreen> screens = TerminalHarness.RunWindow(app, window, 40, 12, () => { });

        Assert.Equal(new SourceRange(start, start + FifteenText.Length), window.View.SelectionRange);
        Assert.Equal(MiddleScreenRow, screens[^1].RowOf(FifteenText));
    }

    [Fact]
    public void GoToMatch_in_edit_mode_selects_the_match_in_the_editor_with_its_row_in_the_middle()
    {
        OpenedFile file = Opened("notes.md", GoToParagraphs);
        int start = Index(GoToParagraphs, FifteenText);

        // The editor's selection is read inside a step, as the editor drops it once the steps are over.
        (int Start, int End, string Text, int Row, bool InEdit) state = default;
        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.GoToMatch(Query(FifteenText), FifteenLine, 0),
            (_, window) => state = (
                window.Editor.SelectionStart,
                window.Editor.SelectionEnd,
                window.Editor.SelectedText,
                window.Editor.CaretVisibleRow - window.Editor.Viewport.Y,
                window.InEditMode));

        Assert.True(state.InEdit);
        Assert.Equal(start, state.Start);
        Assert.Equal(start + FifteenText.Length, state.End);
        Assert.Equal(FifteenText, state.Text);
        Assert.Equal(MiddleRow, state.Row);
        Assert.Equal(MiddleScreenRow, session.Screens[^1].RowOf(FifteenText));
    }

    [Fact]
    public void GoToMatch_in_edit_mode_before_the_first_layout_is_taken_by_the_first_layout_with_its_row_in_the_middle()
    {
        OpenedFile file = Opened("notes.md", GoToParagraphs);
        int start = Index(GoToParagraphs, FifteenText);
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(40, 12);
        var host = new FakeEditorHost(app);
        using var window = new MainWindow(file, host, (_, _) => () => { }, display: NoLineNumbers());
        host.Window = window;
        window.ShowEditableView();
        window.ActivateSession();
        window.NewKeyDownEvent(Key.E.WithAlt);
        Assert.True(window.InEditMode);

        // The editor has no width or height until the first layout, so the match waits for it.
        Assert.Equal(0, window.Editor.Viewport.Height);
        window.GoToMatch(Query(FifteenText), FifteenLine, 0);
        List<TerminalScreen> screens = TerminalHarness.RunWindow(app, window, 40, 12, () => { });

        Assert.Equal(start, window.Editor.SelectionStart);
        Assert.Equal(MiddleRow, window.Editor.CaretVisibleRow - window.Editor.Viewport.Y);
        Assert.Equal(MiddleScreenRow, screens[^1].RowOf(FifteenText));
    }

    [Fact]
    public void GoToMatch_in_view_mode_for_a_match_the_view_does_not_show_goes_to_its_line_with_the_row_in_the_middle()
    {
        OpenedFile file = Opened("notes.md", GoToLinked);
        int line = Index(GoToLinked, "Paragraph 15");

        Session session = Run(file, 40, 12, (_, window) => window.GoToMatch(Query("needle"), FifteenLine, 0));

        Assert.Null(session.Window.View.SelectionRange);
        Assert.Equal(line, session.Window.View.CursorOffset);
        Assert.Equal(MiddleScreenRow, session.Screens[^1].RowOf(FifteenText));
    }

    [Fact]
    public void GoToMatch_in_edit_mode_for_a_place_with_no_match_goes_to_the_line_with_the_row_in_the_middle()
    {
        OpenedFile file = Opened("notes.md", GoToParagraphs);
        int line = Index(GoToParagraphs, FifteenText);

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.GoToMatch(Query("absent"), FifteenLine, 3));

        Assert.False(session.Window.Editor.HasSelection);
        Assert.Equal(line, session.Window.Editor.CaretOffset);
        Assert.Equal(MiddleRow, session.Window.Editor.CaretVisibleRow - session.Window.Editor.Viewport.Y);
    }

    [Fact]
    public void GoToMatch_in_edit_mode_unfolds_the_folded_section_that_holds_the_match()
    {
        const string text = "# Title\n\n## Folded\n\nhidden needle here\n\n## Open\n\nText.\n";
        OpenedFile file = Opened("notes.md", text);
        int start = Index(text, "needle");

        bool foldedBefore = false;
        bool foldedAfter = true;
        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.Editor.CaretOffset = Index(text, "## Folded"),
            (_, window) => window.NewKeyDownEvent(SourceEditor.FoldKey),
            (_, window) => foldedBefore = window.Editor.FoldingManager!.AllFoldings.Any(folding => folding.IsFolded),
            (_, window) => window.GoToMatch(Query("needle"), 5, 7),
            (_, window) =>
            {
                foldedAfter = window.Editor.FoldingManager!.AllFoldings.Any(folding => folding.IsFolded);
                Assert.Equal(start, window.Editor.SelectionStart);
            });

        Assert.True(foldedBefore);
        Assert.False(foldedAfter);
        Assert.NotEqual(-1, session.Screens[^1].RowOf("hidden needle here"));
    }
}
