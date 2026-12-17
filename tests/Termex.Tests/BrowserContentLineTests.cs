using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Termex;

namespace Termex.Tests;

/// <summary>
/// The line rows of the browser's find in files: Right on a line row shows the file's preview at the match, with the query in its find bar, and Enter
/// opens the file at the line (see <see cref="IBrowserHost.OpenFileAt"/>).
/// </summary>
public sealed partial class BrowserViewTests
{
    // "needle" is on line 3, after a line of 4,500 characters that the preview cuts into two pieces, and on line 5. Line 1 has no match.
    private static void NeedleTree(string root) =>
        File.WriteAllText(Path.Combine(root, "log.txt"), "no match here\n" + new string('x', 4500) + "\nthe needle sits here\nnothing\nanother needle\n");

    // A file whose only match is on line 1,100, beyond the first 1 MB that a preview shows.
    private static void LongTree(string root) =>
        File.WriteAllText(Path.Combine(root, "big.txt"), string.Concat(Enumerable.Repeat(new string('.', 1000) + "\n", 1099)) + "the needle is last\n");

    // Shows the content find's matches, then moves the focus from the find's field to the list, and the cursor to the first line row of the file.
    private static IEnumerable<bool> ToFirstLineRow(Harness h, int lines)
    {
        foreach (bool tick in TypeContent(h, "needle", lines)) yield return tick;
        Press(h, Key.CursorDown);
        yield return true;
        Press(h, Key.CursorDown);
        yield return true;
    }

    // Waits until the preview of the active pane is shown, which is when its read has been applied.
    private static IEnumerable<bool> WaitForPreview(Harness h)
    {
        foreach (bool tick in WaitFor(() => h.Browser.Active.IsPreviewing, "The preview")) yield return tick;
    }

    [Fact]
    public void Right_on_a_line_row_shows_the_file_with_the_caret_on_the_match_and_the_query_in_the_find_bar_unfocused()
    {
        Scenario(NeedleTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in ToFirstLineRow(h, lines: 2)) yield return tick;
            Press(h, Key.CursorRight);
            foreach (bool tick in WaitForPreview(h)) yield return tick;
            yield return true;

            FilePreview preview = h.Browser.Active.Preview;

            // Line 3 starts at 4,516 in the shown text, after the 4,000 and 500 characters of line 2 in their pieces and the breaks between them. Its
            // match is at column 4, so the selection is 4,520 to 4,526, and the caret is at the end of the match, as the find bar leaves it.
            Assert.Equal(4520, preview.Area.SelectionStart);
            Assert.Equal(4526, preview.Area.CaretOffset);
            Assert.True(preview.ShowsCursor);
            Assert.True(preview.Area.HasFocus);
            Assert.True(preview.FindOpen);
            Assert.Equal("needle", preview.FindBar.Query.Text);
            Assert.False(preview.FindBar.HasFieldFocus);
            // The status counts the columns from 1, so the caret after the match's end at column 10 of its line is 3:11.
            Assert.Contains("3:11", preview.StatusText());
        }
    }

    [Fact]
    public void F3_and_Shift_F3_step_from_the_match_to_the_next_and_the_previous_one_in_the_preview()
    {
        Scenario(NeedleTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in ToFirstLineRow(h, lines: 2)) yield return tick;
            Press(h, Key.CursorRight);
            foreach (bool tick in WaitForPreview(h)) yield return tick;
            yield return true;

            FilePreview preview = h.Browser.Active.Preview;
            Press(h, Key.F3);
            yield return true;

            // Line 5 starts at 4,545 and its match is at column 8, so F3 selects 4,553 to 4,559.
            Assert.Equal(4553, preview.Area.SelectionStart);
            Assert.Equal(4559, preview.Area.CaretOffset);

            Press(h, Key.F3.WithShift);
            yield return true;
            Assert.Equal(4520, preview.Area.SelectionStart);
            Assert.Equal(4526, preview.Area.CaretOffset);
        }
    }

    [Fact]
    public void Esc_closes_the_preview_find_bar_then_the_preview_and_the_find_area_is_back()
    {
        Scenario(NeedleTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in ToFirstLineRow(h, lines: 2)) yield return tick;
            Press(h, Key.CursorRight);
            foreach (bool tick in WaitForPreview(h)) yield return tick;
            yield return true;

            FilePreview preview = h.Browser.Active.Preview;
            Press(h, Key.Esc);
            yield return true;
            Assert.True(h.Browser.Active.IsPreviewing);
            Assert.False(preview.FindOpen);

            Press(h, Key.Esc);
            yield return true;
            Assert.False(h.Browser.Active.IsPreviewing);
            Assert.True(h.Browser.Active.ContentFind.Visible);
            Assert.Equal("needle", h.Browser.Active.ContentFind.SearchText);
            Assert.True(h.List.Visible);
        }
    }

    [Fact]
    public void A_match_beyond_the_first_megabyte_shows_the_end_of_the_preview_and_says_so()
    {
        Scenario(LongTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in ToFirstLineRow(h, lines: 1)) yield return tick;
            Press(h, Key.CursorRight);
            foreach (bool tick in WaitForPreview(h)) yield return tick;
            yield return true;

            FilePreview preview = h.Browser.Active.Preview;
            Assert.Contains("Line 1,100 is beyond the first 1 MB shown.", h.Host.Info);
            Assert.False(preview.Area.HasSelection);
            Assert.False(preview.FindOpen);
            Assert.True(preview.Area.Viewport.Y > 0);
        }
    }

    [Fact]
    public void Enter_on_a_line_row_asks_the_host_to_open_the_file_at_the_line_and_the_column_of_its_first_match()
    {
        Scenario(NeedleTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in ToFirstLineRow(h, lines: 2)) yield return tick;
            Press(h, Key.Enter);
            yield return true;

            var opened = Assert.Single(h.Host.OpenedAt);
            Assert.Equal(Path.Combine(h.Root, "log.txt"), opened.Path);
            Assert.Equal(3, opened.Line);
            Assert.Equal(4, opened.Column);
            Assert.Empty(h.Host.Opened);
        }
    }
}

/// <summary>Enter on a line row in the workspace: the text editor opens the file with its caret on the match, and another editor opens it as usual.</summary>
public sealed class BrowserContentLineWorkspaceTests
{
    // The notes file: "needle" is on line 3, at column 4, after a line of 4,500 characters. Its offset is 14 for line 2, 4,515 for line 3, and 4,519
    // for the match.
    private const int NeedleOffset = 4519;
    private static readonly string NotesText = "no match here\n" + new string('x', 4500) + "\nthe needle sits here\n";

    // A file type that this test editor does not navigate: it only opens.
    private sealed class PlainFactory : IEditorFactory
    {
        public string Id => "plain";
        public string Name => "Plain";
        public bool Matches(string path) => Path.GetExtension(path) == ".csv";
        public IEditorSession? Open(IEditorHost host, string path, FileCreation creation) => new PlainSession(path);
    }

    private sealed class PlainSession(string path) : IEditorSession
    {
        public View View { get; } = new TextField();
        public string Path => path;
        public bool IsDirty => false;
        public bool IsBusy => false;
        public long Revision => 0;
        public string? LossWarning => null;

        // The session never changes, so nothing is ever raised.
        public event Action? Changed { add { } remove { } }
        public bool PrepareToLeave() => true;
        public void Activate() { }
        public void Deactivate() { }
        public void Save(Action<bool> completed) => completed(true);
        public void Dispose() => View.Dispose();
    }

    // The workspace of a test, with the folder it shows.
    private sealed record Context(IApplication App, Workspace Workspace, string Folder);

    [Fact]
    public void Enter_on_a_line_row_opens_the_text_file_with_the_caret_on_the_match()
    {
        Run(
            folder => File.WriteAllText(Path.Combine(folder, "notes.txt"), NotesText),
            context => Body(context));

        IEnumerable<bool> Body(Context context)
        {
            context.Workspace.Browse();
            BrowserView browser = Browser(context.Workspace);
            foreach (bool tick in UiScenario.Until(() => !browser.Active.List.IsLoading && browser.Active.List.Folder.Length > 0, "The folder")) yield return tick;
            Press(context.App, Key.F.WithAlt);
            Type(context.App, "needle");
            Press(context.App, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => browser.Active.List.ContentQuery is not null && !browser.Active.List.IsSearchRunning && browser.Active.List.MatchCount == 1, "The search")) yield return tick;

            // Enter searched and kept the focus in the field: Down goes to the list, on the file's row, and Down again to its line.
            Press(context.App, Key.CursorDown);
            Press(context.App, Key.CursorDown);
            yield return true;
            Press(context.App, Key.Enter);
            yield return true;

            var session = Assert.IsType<TextEditorSession>(context.Workspace.Active);
            Assert.Equal(Path.Combine(context.Folder, "notes.txt"), session.Path);
            Assert.Equal(NeedleOffset, Assert.IsType<TextEditorView>(session.View).Area.CaretOffset);
        }
    }

    [Fact]
    public void OpenFileAt_selects_the_tab_of_a_file_that_is_open_and_moves_its_caret()
    {
        Run(
            folder =>
            {
                File.WriteAllText(Path.Combine(folder, "notes.txt"), NotesText);
                File.WriteAllText(Path.Combine(folder, "other.txt"), "other\n");
            },
            context => Body(context));

        IEnumerable<bool> Body(Context context)
        {
            string notes = Path.Combine(context.Folder, "notes.txt");
            Assert.True(context.Workspace.Open(notes));
            Assert.True(context.Workspace.Open(Path.Combine(context.Folder, "other.txt")));
            Assert.True(((IBrowserHost)context.Workspace).OpenFileAt(notes, 3, 4));

            var session = Assert.IsType<TextEditorSession>(context.Workspace.Active);
            Assert.Equal(notes, session.Path);
            Assert.Equal(NeedleOffset, Assert.IsType<TextEditorView>(session.View).Area.CaretOffset);
            yield return true;
        }
    }

    [Fact]
    public void OpenFileAt_opens_a_file_whose_editor_cannot_go_to_a_line_as_it_opens_any_other()
    {
        Run(
            folder => File.WriteAllText(Path.Combine(folder, "data.csv"), "a,b\n1,2\n3,4\n"),
            context => Body(context));

        IEnumerable<bool> Body(Context context)
        {
            string data = Path.Combine(context.Folder, "data.csv");
            Assert.True(((IBrowserHost)context.Workspace).OpenFileAt(data, 3, 1));

            var session = Assert.IsType<PlainSession>(context.Workspace.Active);
            Assert.Equal(data, session.Path);
            yield return true;
        }
    }

    // The browser of the workspace, the only one it has.
    private static BrowserView Browser(Workspace workspace) => Descendants(workspace).OfType<BrowserView>().Single();

    private static IEnumerable<View> Descendants(View view) => view.SubViews.SelectMany(child => new[] { child }.Concat(Descendants(child)));

    private static void Press(IApplication app, Key key) => app.Keyboard.RaiseKeyDownEvent(key);

    private static void Type(IApplication app, string text)
    {
        foreach (char c in text) app.Keyboard.RaiseKeyDownEvent((Key)c);
    }

    // Runs the steps in a workspace over a new folder, which setup fills. The steps run on the UI loop once the workspace has started. The workspace
    // must report no error.
    private static void Run(Action<string> setup, Func<Context, IEnumerable<bool>> steps)
    {
        using var homeTrash = new TestHomeTrash();
        string parent = Path.Combine(Path.GetTempPath(), $"termex-line-{Guid.NewGuid():N}");
        string folder = Path.Combine(parent, "docs");
        Directory.CreateDirectory(folder);
        try
        {
            setup(folder);
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(100, 24);
            var errors = new List<string>();
            using var workspace = new Workspace(app, [new TextEditorFactory(), new PlainFactory()], folder, null);
            workspace.ReportError = errors.Add;
            UiScenario.Run(app, workspace, () => steps(new Context(app, workspace, folder)));
            Assert.Empty(errors);
        }
        finally { Directory.Delete(parent, true); }
    }
}
