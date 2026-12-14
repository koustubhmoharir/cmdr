using Mdedit.Core.Render;
using Mdedit.Tui;
using Terminal.Gui.Input;

namespace Mdedit.Tests;

/// <summary>
/// The row scroll in the window: Ctrl+Down and Ctrl+Up in edit mode, where the editor's viewport moves by a row and the caret stays, including
/// a caret on a wrapped row, and the title bar's position in both modes after a row scroll.
/// </summary>
public sealed partial class MainWindowTests
{
    // Thirty numbered paragraphs, so that the view and the editor both scroll in the 40 by 12 window. Each line is its own paragraph: single
    // newlines would join the lines into one paragraph in the view.
    private static readonly string Numbered = string.Concat(Enumerable.Range(1, 30).Select(i => $"line {i}\n\n"));

    [Fact]
    public void Ctrl_Down_in_edit_mode_scrolls_the_editor_one_row_and_keeps_the_caret()
    {
        OpenedFile file = Opened("lines.md", Numbered);
        int caret = Index(Numbered, "line 3");
        var tops = new List<int>();
        var carets = new List<int>();

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithCtrl),
            (_, window) => window.Editor.PlaceCaret(caret, null),
            (_, window) => window.Editor.NewKeyDownEvent(SourceEditor.ScrollDownKey),
            (_, window) => Record(window, tops, carets),
            (_, window) => window.Editor.NewKeyDownEvent(SourceEditor.ScrollUpKey),
            (_, window) => Record(window, tops, carets));

        Assert.True(session.Window.InEditMode);
        Assert.Equal(new[] { 1, 0 }, tops);
        Assert.Equal(new[] { caret, caret }, carets);
    }

    private static void Record(MainWindow window, List<int> tops, List<int> carets)
    {
        tops.Add(window.Editor.Viewport.Y);
        carets.Add(window.Editor.CaretOffset);
    }

    [Fact]
    public void Ctrl_Down_in_edit_mode_on_the_top_row_does_nothing()
    {
        OpenedFile file = Opened("lines.md", Numbered);
        var tops = new List<int>();
        var carets = new List<int>();

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithCtrl),
            (_, window) => window.Editor.PlaceCaret(0, null),
            (_, window) => window.Editor.NewKeyDownEvent(SourceEditor.ScrollDownKey),
            (_, window) =>
            {
                tops.Add(window.Editor.Viewport.Y);
                carets.Add(window.Editor.CaretOffset);
            });

        Assert.True(session.Window.InEditMode);
        Assert.Equal(new[] { 0 }, tops);
        Assert.Equal(new[] { 0 }, carets);
    }

    [Fact]
    public void Ctrl_Up_in_edit_mode_on_the_bottom_row_does_nothing_when_the_editor_is_scrolled()
    {
        OpenedFile file = Opened("lines.md", Numbered);
        var tops = new List<int>();
        var carets = new List<int>();

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithCtrl),
            (_, window) => window.Editor.NewKeyDownEvent(Key.End.WithCtrl),
            (_, window) =>
            {
                tops.Add(window.Editor.Viewport.Y);
                carets.Add(window.Editor.CaretOffset);
            },
            (_, window) => window.Editor.NewKeyDownEvent(SourceEditor.ScrollUpKey),
            (_, window) =>
            {
                tops.Add(window.Editor.Viewport.Y);
                carets.Add(window.Editor.CaretOffset);
            });

        Assert.True(session.Window.InEditMode);
        Assert.True(tops[0] > 0);
        Assert.Equal(tops[0], tops[1]);
        Assert.Equal(carets[0], carets[1]);
    }

    [Fact]
    public void Ctrl_Down_in_edit_mode_at_the_end_of_the_document_does_nothing()
    {
        OpenedFile file = Opened("lines.md", Numbered);
        var tops = new List<int>();

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithCtrl),
            (_, window) => window.Editor.NewKeyDownEvent(Key.End.WithCtrl),
            (_, window) => tops.Add(window.Editor.Viewport.Y),
            (_, window) => window.Editor.NewKeyDownEvent(SourceEditor.ScrollDownKey),
            (_, window) => tops.Add(window.Editor.Viewport.Y));

        Assert.True(session.Window.InEditMode);
        Assert.True(tops[0] > 0);
        Assert.Equal(tops[0], tops[1]);
    }

    [Fact]
    public void Ctrl_Down_in_edit_mode_keeps_a_selection_and_the_caret_on_a_wrapped_row()
    {
        // A long paragraph wraps to several rows at 40 columns; the caret is on one of its later rows, and the selection is kept.
        string text = "line 1\n" + string.Concat(Enumerable.Repeat("word ", 60)) + "\nline 3\n";
        OpenedFile file = Opened("wrap.md", text);
        int caret = Index(text, "line 3") - 40;
        int anchor = caret - 10;
        var tops = new List<int>();
        var carets = new List<int>();
        var anchors = new List<int?>();

        Session session = Run(
            file,
            40,
            11,
            (_, window) => window.NewKeyDownEvent(Key.E.WithCtrl),
            (_, window) => window.Editor.PlaceCaret(caret, anchor),
            (_, window) => Record(window, tops, carets, anchors),
            (_, window) => window.Editor.NewKeyDownEvent(SourceEditor.ScrollDownKey),
            (_, window) => Record(window, tops, carets, anchors),
            (_, window) => window.Editor.NewKeyDownEvent(SourceEditor.ScrollDownKey),
            (_, window) => Record(window, tops, carets, anchors),
            (_, window) => window.Editor.NewKeyDownEvent(SourceEditor.ScrollDownKey),
            (_, window) => Record(window, tops, carets, anchors));

        Assert.True(session.Window.InEditMode);
        Assert.Equal(new[] { 0, 1, 2, 3 }, tops);
        Assert.Equal(new[] { caret, caret, caret, caret }, carets);
        Assert.Equal(new int?[] { anchor, anchor, anchor, anchor }, anchors);
    }

    private static void Record(MainWindow window, List<int> tops, List<int> carets, List<int?> anchors)
    {
        Record(window, tops, carets);
        anchors.Add(window.Editor.SelectionAnchor);
    }

    [Fact]
    public void The_edit_mode_title_position_is_the_caret_and_does_not_change_on_a_row_scroll()
    {
        OpenedFile file = Opened("lines.md", Numbered);

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithCtrl),
            (_, window) => window.Editor.PlaceCaret(Index(Numbered, "line 7"), null),
            (_, window) => window.Editor.NewKeyDownEvent(SourceEditor.ScrollDownKey));

        // The caret does not move, so the title keeps the caret's line and column, not a scroll percentage.
        Assert.Equal(session.Screens[^2].Text(MessageRow), session.Screens[^1].Text(MessageRow));
        Assert.DoesNotContain("%", session.Screens[^1].Text(MessageRow), StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_Down_in_view_mode_moves_the_title_percentage_off_Top()
    {
        OpenedFile file = Opened("lines.md", Numbered);

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.View.HandleKey(Key.CursorDown),
            (_, window) => window.View.HandleKey(Key.CursorDown),
            (_, window) => window.View.HandleKey(Key.CursorDown),
            (_, window) => window.View.NewKeyDownEvent(RenderedView.ScrollDownKey));

        // Before the scroll the top is line 0, so the title shows Top; the row scroll moves it to a percentage, and the caret stays.
        Assert.Contains("Top", session.Screens[^2].Text(MessageRow), StringComparison.Ordinal);
        Assert.Matches(@"\d+%", session.Screens[^1].Text(MessageRow));
    }
}
