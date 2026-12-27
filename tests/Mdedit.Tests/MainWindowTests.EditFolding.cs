using System.Drawing;
using System.Reflection;
using Mdedit.Core;
using Mdedit.Core.Render;
using Mdedit.Tui;
using Terminal.Gui.Editor;
using Terminal.Gui.Editor.Document.Folding;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Mdedit.Tests;

/// <summary>
/// The folds in edit mode, shared with the view: a section folded in the view is folded in the editor, a fold changed in the editor (as a
/// gutter click does) is what the view shows when it is shown again, a code block folds both ways, folds survive typing above them, and a search
/// in edit mode opens the folded section that hides its match.
/// </summary>
public sealed partial class MainWindowTests
{
    // A code block with no heading: its one folding is the code block.
    private const string CodeBlock = "Intro.\n\n```csharp\nint x = 1;\nint y = 2;\n```\n\nAfter.\n";

    [Fact]
    public void A_section_folded_in_the_view_is_folded_in_the_editor_after_Alt_E_and_shows_only_its_heading()
    {
        OpenedFile file = Opened("notes.md", Small);

        var foldings = new List<bool>();
        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.View.ToggleFold(window.View.Units[0]),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => foldings = window.Editor.FoldingManager!.AllFoldings.Select(folding => folding.IsFolded).ToList());

        Assert.Equal([true, false], foldings);

        TerminalScreen screen = session.Screens[^1];
        Assert.Contains("# Install", screen.Text(0), StringComparison.Ordinal);
        Assert.DoesNotContain(Enumerable.Range(0, screen.Cells.Count), row => screen.Text(row).Contains("Intro text.", StringComparison.Ordinal));
    }

    [Fact]
    public void A_section_unfolded_in_the_editor_is_unfolded_in_the_view_when_it_is_shown_again()
    {
        OpenedFile file = Opened("notes.md", Small);

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.View.ToggleFold(window.View.Units[0]),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.Editor.FoldingManager!.AllFoldings.First().IsFolded = false,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt));

        Assert.Contains("Intro text.", session.Screens[^1].Text(2), StringComparison.Ordinal);
        Assert.False(session.Window.View.IsFolded(session.Window.View.Units[0]));
    }

    [Fact]
    public void A_code_block_folded_in_the_editor_is_folded_in_the_view_when_it_is_shown_again()
    {
        OpenedFile file = Opened("notes.md", CodeBlock);

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.Editor.FoldingManager!.AllFoldings.Single().IsFolded = true,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt));

        Assert.Equal(FoldUnitKind.Code, session.Window.View.Units[0].Kind);
        Assert.True(session.Window.View.IsFolded(session.Window.View.Units[0]));
        Assert.Contains(Enumerable.Range(0, session.Screens[^1].Cells.Count), row => session.Screens[^1].Text(row).Contains("2 lines", StringComparison.Ordinal));
    }

    [Fact]
    public void Folds_survive_typing_above_them_in_edit_mode()
    {
        const string text = "Intro line.\n\n## Linux\n\n- step one\n";
        OpenedFile file = Opened("notes.md", text);

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.View.ToggleFold(window.View.Units[0]),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.Editor.CaretOffset = 0,
            (_, window) => Type(window, "Hi there. "),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt));

        Assert.Single(session.Window.View.Units);
        Assert.True(session.Window.View.IsFolded(session.Window.View.Units[0]));
        Assert.Equal("Hi there. Intro line.\n\n## Linux\n\n- step one\n", session.Window.Editor.Buffer.Text);
    }

    [Fact]
    public void A_search_in_edit_mode_opens_the_folded_section_that_hides_its_match()
    {
        OpenedFile file = Opened("notes.md", Small);

        (bool Folded, int Start, bool ViewFolded) state = default;
        Run(
            file,
            40,
            12,
            (_, window) => window.View.ToggleFold(window.View.Units[0]),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.NewKeyDownEvent(Key.F.WithCtrl),
            (_, window) => Type(window, "Intro"),
            (_, window) => window.NewKeyDownEvent(Key.Enter),
            (_, window) => state = (
                window.Editor.FoldingManager!.AllFoldings.First().IsFolded,
                window.Editor.SelectionStart,
                window.View.IsFolded(window.View.Units[0])));

        Assert.Equal((false, Index(Small, "Intro"), false), state);
    }

    [Fact]
    public void Space_in_edit_mode_types_a_space_and_folds_nothing()
    {
        OpenedFile file = Opened("notes.md", Small);

        (string Text, bool Folded) state = default;
        Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.Editor.CaretOffset = 0,
            (_, window) => window.NewKeyDownEvent(Key.Space),
            (_, window) => state = (window.Editor.Buffer.Text, window.Editor.FoldingManager!.AllFoldings.Any(folding => folding.IsFolded)));

        Assert.Equal((" " + Small, false), state);
    }

    [Fact]
    public void The_fold_gutter_is_two_columns_so_the_text_starts_at_column_2_and_the_heading_has_the_open_glyph()
    {
        OpenedFile file = Opened("notes.md", Small);

        Session session = Run(file, 40, 12, (_, window) => window.NewKeyDownEvent(Key.E.WithAlt));

        TerminalScreen screen = session.Screens[^1];
        Assert.Contains(Enumerable.Range(0, screen.Cells.Count), row => screen.Text(row).Contains("\u25BE\u258C# Install", StringComparison.Ordinal));
        Assert.Contains(Enumerable.Range(0, screen.Cells.Count), row => screen.Text(row).Contains("\u2502 Intro text.", StringComparison.Ordinal));
    }

    [Fact]
    public void A_folded_section_shows_its_summary_after_the_heading_with_the_count_the_view_shows()
    {
        OpenedFile file = Opened("notes.md", Small);

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.View.ToggleFold(window.View.Units[0]),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt));

        string viewSummary = SummaryIn(session.Screens[1]);
        Assert.Equal($"\u2026 {session.Window.View.Units[0].HiddenLines} lines", viewSummary);
        Assert.Contains(Enumerable.Range(0, session.Screens[^1].Cells.Count), row => session.Screens[^1].Text(row).Contains("# Install " + viewSummary, StringComparison.Ordinal));
    }

    [Fact]
    public void A_folded_code_block_shows_its_summary_on_the_fence_line_with_the_count_the_view_shows()
    {
        OpenedFile file = Opened("notes.md", CodeBlock);

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.View.ToggleFold(window.View.Units[0]),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt));

        string viewSummary = SummaryIn(session.Screens[1]);
        Assert.Equal("\u2026 2 lines", viewSummary);
        Assert.Contains(Enumerable.Range(0, session.Screens[^1].Cells.Count), row => session.Screens[^1].Text(row).Contains("```csharp " + viewSummary, StringComparison.Ordinal));
        Assert.DoesNotContain(Enumerable.Range(0, session.Screens[^1].Cells.Count), row => session.Screens[^1].Text(row).Contains("int x = 1;", StringComparison.Ordinal));
    }

    [Fact]
    public void A_folded_heading_that_wraps_shows_its_summary_once_on_the_last_segment()
    {
        const string text = "# A heading long enough to wrap onto a second visual line of the window\n\nIntro text.\n";
        OpenedFile file = Opened("notes.md", text);

        // At 38 columns the heading wraps where it did with the old border (38 columns of text inside it), and the summary fits on its last row.
        Session session = Run(
            file,
            38,
            14,
            (_, window) => window.View.ToggleFold(window.View.Units[0]),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt));

        TerminalScreen screen = session.Screens[^1];
        int[] rows = Enumerable.Range(0, screen.Cells.Count).Where(row => screen.Text(row).Contains(" \u2026 ", StringComparison.Ordinal)).ToArray();
        Assert.Single(rows);
        Assert.DoesNotContain("\u2026", screen.Text(rows[0] - 1), StringComparison.Ordinal);
        Assert.Contains("window \u2026 2 lines", screen.Text(rows[0]), StringComparison.Ordinal);
    }

    [Fact]
    public void A_folded_setext_heading_shows_the_count_the_view_shows_not_the_editor_lines_it_hides()
    {
        // The underline is the heading's second line: the editor hides it, the view counts the body's lines only.
        OpenedFile file = Opened("notes.md", "Title\n=====\n\nBody text.\n");

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.View.ToggleFold(window.View.Units[0]),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt));

        string viewSummary = SummaryIn(session.Screens[1]);
        Assert.Equal("\u2026 2 lines", viewSummary);
        Assert.Contains(Enumerable.Range(0, session.Screens[^1].Cells.Count), row => session.Screens[^1].Text(row).Contains("Title " + viewSummary, StringComparison.Ordinal));
    }

    [Fact]
    public void A_folded_heading_that_hides_one_line_says_1_line()
    {
        OpenedFile file = Opened("notes.md", "# One\nText.\n");

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.View.ToggleFold(window.View.Units[0]),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt));

        Assert.Equal("\u2026 1 line", SummaryIn(session.Screens[1]));
        Assert.Equal("\u2026 1 line", SummaryIn(session.Screens[^1]));
    }

    [Fact]
    public void The_summary_in_edit_mode_is_drawn_in_the_view_s_dimmed_fold_colour()
    {
        OpenedFile file = Opened("notes.md", Small);

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.View.ToggleFold(window.View.Units[0]),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt));

        TerminalScreen screen = session.Screens[^1];
        int row = Enumerable.Range(0, screen.Cells.Count).First(r => screen.Text(r).Contains(" \u2026 ", StringComparison.Ordinal));
        int column = screen.Text(row).IndexOf('\u2026', StringComparison.Ordinal);
        Assert.Equal(MdColors.Dim, screen.Cells[row][column].Attribute.Foreground);
    }

    [Fact]
    public void The_edit_hints_at_80_columns_include_Alt_R_Read_after_Alt_E_View_and_Alt_W_Wrap()
    {
        OpenedFile file = Opened("notes.md", Small);

        // Read mode is the second hint, so at 80 columns the row is cut inside Alt+Z Fold.
        Session session = Run(
            file,
            80,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt));

        Assert.Contains("Alt+E View  Alt+R Read  ^S Save  ^F Find  Alt+W Wrap", session.Screens[^1].Text(11), StringComparison.Ordinal);
    }

    [Fact]
    public void Alt_Z_in_edit_mode_folds_the_section_under_the_caret_and_the_view_follows_and_a_second_Alt_Z_unfolds_it()
    {
        OpenedFile file = Opened("notes.md", Small);

        var states = new List<bool>();
        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.Editor.CaretOffset = Index(Small, "Intro"),
            (_, window) => window.NewKeyDownEvent(SourceEditor.FoldKey),
            (_, window) => states.Add(window.Editor.FoldingManager!.AllFoldings.First().IsFolded),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => states.Add(window.View.IsFolded(window.View.Units[0])),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.NewKeyDownEvent(SourceEditor.FoldKey),
            (_, window) => states.Add(window.Editor.FoldingManager!.AllFoldings.First().IsFolded));

        Assert.Equal([true, true, false], states);
        Assert.Equal(Small, session.Window.Editor.Buffer.Text);
    }

    // A title whose section holds every section: Alt+Z on a caret in a section must fold that section, not the title's (the outermost).
    private const string Nested = "# Title\n\nintro\n\n## A\n\na text\n\n## B\n\nb text\n";

    [Fact]
    public void Alt_Z_in_edit_mode_with_the_caret_in_a_section_folds_that_section_and_not_the_outermost_title()
    {
        OpenedFile file = Opened("notes.md", Nested);

        (List<bool> Folds, int Caret) state = default;
        Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.Editor.CaretOffset = Index(Nested, "a text"),
            (_, window) => window.NewKeyDownEvent(SourceEditor.FoldKey),
            (_, window) => state = (window.Editor.FoldingManager!.AllFoldings.Select(folding => folding.IsFolded).ToList(), window.Editor.CaretOffset));

        Assert.Equal([false, true, false], state.Folds);
        AssertCaretOnLine(Nested, "## A", state.Caret);
    }

    // The caret is on the line that starts with the given text: the editor's fold anchor is the end of the head line, so the caret is
    // anywhere from its start to its end.
    private static void AssertCaretOnLine(string text, string lineStart, int caret)
    {
        int start = Index(text, lineStart);
        int end = text.IndexOf('\n', start);
        Assert.InRange(caret, start, end < 0 ? text.Length : end);
    }

    [Fact]
    public void Alt_0_in_edit_mode_folds_every_folding_and_a_second_Alt_0_unfolds_them_all()
    {
        OpenedFile file = Opened("notes.md", Small);
        bool foldedAll = false;
        bool unfoldedAll = false;

        Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.NewKeyDownEvent(Key.D0.WithAlt),
            (_, window) => foldedAll = window.Editor.FoldingManager!.AllFoldings.Any() && window.Editor.FoldingManager.AllFoldings.All(f => f.IsFolded),
            (_, window) => window.NewKeyDownEvent(Key.D0.WithAlt),
            (_, window) => unfoldedAll = window.Editor.FoldingManager!.AllFoldings.All(f => !f.IsFolded));

        Assert.True(foldedAll);
        Assert.True(unfoldedAll);
    }

    [Fact]
    public void Alt_F_in_edit_mode_does_not_fold()
    {
        OpenedFile file = Opened("notes.md", Small);
        bool folded = true;

        Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.NewKeyDownEvent(Key.F.WithAlt),
            (_, window) => folded = window.Editor.FoldingManager!.AllFoldings.Any(f => f.IsFolded));

        Assert.False(folded);
    }

    [Fact]
    public void Alt_Z_in_edit_mode_with_the_caret_on_a_heading_line_folds_the_heading_it_is_on()
    {
        OpenedFile file = Opened("notes.md", Nested);

        (List<bool> Folds, int Caret) state = default;
        Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.Editor.CaretOffset = Index(Nested, "# Title") + 3,
            (_, window) => window.NewKeyDownEvent(SourceEditor.FoldKey),
            (_, window) => state = (window.Editor.FoldingManager!.AllFoldings.Select(folding => folding.IsFolded).ToList(), window.Editor.CaretOffset));

        Assert.Equal([true, false, false], state.Folds);
        AssertCaretOnLine(Nested, "# Title", state.Caret);
    }

    [Fact]
    public void Alt_F_in_edit_mode_inside_a_code_block_of_a_section_folds_the_code_block_and_not_the_section()
    {
        const string text = "# Title\n\nintro\n\n## A\n\na text\n\n## B\n\nb text\n\n```csharp\nint x = 1;\nint y = 2;\n```\n";
        OpenedFile file = Opened("notes.md", text);

        (List<bool> Folds, int Caret) state = default;
        Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.Editor.CaretOffset = Index(text, "int y"),
            (_, window) => window.NewKeyDownEvent(SourceEditor.FoldKey),
            (_, window) => state = (window.Editor.FoldingManager!.AllFoldings.Select(folding => folding.IsFolded).ToList(), window.Editor.CaretOffset));

        Assert.Equal([false, false, false, true], state.Folds);
        AssertCaretOnLine(text, "```csharp", state.Caret);
    }

    [Fact]
    public void Alt_F_again_on_a_folded_section_head_in_edit_mode_unfolds_it()
    {
        OpenedFile file = Opened("notes.md", Nested);

        var states = new List<bool>();
        Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.Editor.CaretOffset = Index(Nested, "a text"),
            (_, window) => window.NewKeyDownEvent(SourceEditor.FoldKey),
            (_, window) => window.NewKeyDownEvent(SourceEditor.FoldKey),
            (_, window) => states = window.Editor.FoldingManager!.AllFoldings.Select(folding => folding.IsFolded).ToList());

        Assert.Equal([false, false, false], states);
    }

    [Fact]
    public void Enter_in_edit_mode_inserts_a_line_break_and_does_not_toggle_a_fold()
    {
        OpenedFile file = Opened("notes.md", Small);

        (string Text, bool Folded) state = default;
        Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.Editor.CaretOffset = 0,
            (_, window) => window.NewKeyDownEvent(Key.Enter),
            (_, window) => state = (window.Editor.Buffer.Text, window.Editor.FoldingManager!.AllFoldings.Any(folding => folding.IsFolded)));

        Assert.Equal(("\n" + Small, false), state);
    }

    [Fact]
    public void A_click_on_the_fold_gutter_of_a_heading_in_edit_mode_folds_it_and_the_view_follows()
    {
        OpenedFile file = Opened("notes.md", Small);

        var states = new List<bool>();
        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => ClickGutter(window, row: 0),
            (_, window) => states.Add(window.Editor.FoldingManager!.AllFoldings.First().IsFolded),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => states.Add(window.View.IsFolded(window.View.Units[0])));

        Assert.Equal([true, true], states);
        string summary = $"Install \u2026 {session.Window.View.Units[0].HiddenLines} lines";
        Assert.Contains(Enumerable.Range(0, session.Screens[^1].Cells.Count), row => session.Screens[^1].Text(row).Contains(summary, StringComparison.Ordinal));
    }

    [Fact]
    public void Entering_edit_mode_makes_the_folds_of_a_document_of_2000_sections()
    {
        // Each section is a heading, two lines of prose and a three-line code block: a folding for each section and each code block.
        string text = string.Concat(Enumerable.Range(1, 2000).Select(i => $"# Section {i}\n\nFirst line {i}.\nSecond line {i}.\n\n```csharp\nint a = {i};\nint b = {i};\nint c = {i};\n```\n\n"));
        OpenedFile file = Opened("big.md", text);

        bool inEditMode = false;
        int folds = 0;

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) =>
            {
                inEditMode = window.InEditMode;
                folds = window.Editor.FoldingManager!.AllFoldings.Count();
            });

        Assert.True(inEditMode);
        Assert.Equal(4000, folds);
    }

    [Fact]
    public void Update_detaches_the_editor_while_the_foldings_change_and_reattaches_it_after_them()
    {
        var editor = new SourceEditor();
        editor.Text = Sections(50);
        var folds = new EditorFolds(editor, new RenderedView(RenderDocument.Parse(editor.Text)), MarkdownSyntax.Instance);

        AssertBulkChangeDetachesEditor(editor, folds.Update);
    }

    [Fact]
    public void TakeViewState_detaches_the_editor_while_the_foldings_change_and_reattaches_it_after_them()
    {
        var editor = new SourceEditor();
        editor.Text = Sections(50);
        var view = new RenderedView(RenderDocument.Parse(editor.Text));
        var folds = new EditorFolds(editor, view, MarkdownSyntax.Instance);
        folds.Update();

        // The view folds every section, by the offset of each heading (the unit's start), so taking its state folds each folding: each one
        // raises a folding change, during which the editor must be detached.
        view.SetFoldedStarts(Enumerable.Range(1, 50).Select(i => editor.Text.IndexOf($"# Part {i}\n", StringComparison.Ordinal)).ToList());

        AssertBulkChangeDetachesEditor(editor, folds.TakeViewState);

        Assert.All(editor.FoldingManager!.AllFoldings, folding => Assert.True(folding.IsFolded));
    }

    // A document of many sections: a heading, a paragraph and a list each.
    private static string Sections(int count) => string.Concat(Enumerable.Range(1, count).Select(i => $"# Part {i}\n\nText {i}.\n\n- item {i}\n\n"));

    // The editor's folding-change handler is private to Terminal.Gui.Editor, so the test finds it in the manager's invocation list. A bulk
    // change raises the manager's event once per folding; the editor must be detached for every one of those events and attached once after.
    private static void AssertBulkChangeDetachesEditor(SourceEditor editor, Action change)
    {
        FoldingManager manager = editor.FoldingManager!;
        var attachedDuringEvents = new List<bool>();
        manager.FoldingChanged += (_, _) => attachedDuringEvents.Add(EditorHandlerCount(editor, manager) > 0);

        change();

        Assert.Equal(50, attachedDuringEvents.Count);
        Assert.DoesNotContain(true, attachedDuringEvents);
        Assert.Equal(1, EditorHandlerCount(editor, manager));
    }

    // The number of subscriptions to the manager's event that are the editor's folding-change handler. An event can be read only inside its
    // class, so the manager's event field is read by reflection; the test fails if the package renames the field.
    private static int EditorHandlerCount(SourceEditor editor, FoldingManager manager)
    {
        FieldInfo field = typeof(FoldingManager).GetField("FoldingChanged", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("Terminal.Gui.Editor no longer has the backing field of FoldingManager.FoldingChanged.");
        var handlers = field.GetValue(manager) as Delegate;
        return handlers?.GetInvocationList().Count(handler => handler.Target == editor && handler.Method.Name == "OnFoldingChanged") ?? 0;
    }

    // The summary the view draws on the heading line: the text from the ellipsis to the frame's edge.
    private static string SummaryIn(TerminalScreen screen)
    {
        // The summary runs from the ellipsis to the end of its row: the document area has no border after it.
        string row = Enumerable.Range(0, screen.Cells.Count).Select(screen.Text).First(text => text.Contains(" \u2026 ", StringComparison.Ordinal));
        return row[row.IndexOf('\u2026', StringComparison.Ordinal)..].TrimEnd();
    }

    // A left click on the fold gutter of the editor, on the given row of its viewport. The gutter's folding view is internal to the editor, so
    // its mouse handler is invoked by reflection, as the other tests do for internal views.
    private static void ClickGutter(MainWindow window, int row)
    {
        View foldingGutter = window.Editor.Padding!.GetOrCreateView().SubViews.OfType<Gutter>().Single().SubViews.Single();
        var mouse = new Mouse { Flags = MouseFlags.LeftButtonClicked, Position = new Point(0, row), ScreenPosition = new Point(0, row) };
        foldingGutter.GetType().GetMethod("OnMouseEvent", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(foldingGutter, [mouse]);
    }
}
