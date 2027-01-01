using System.Text;
using System.Text.RegularExpressions;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Termex;

namespace Termex.Tests;

/// <summary>
/// The file preview in the browser: the keys and the mouse of the browser view, the list it hides and restores, the find bar, the refusals,
/// the held reads, the split and the commands. The reads of the preview are replaced where a test holds or fails one.
/// </summary>
public sealed class FilePreviewBrowserTests
{
    // The lines of the text the tests preview: enough for several pages at the height the tests use.
    private const int Lines = 60;

    private sealed class FakeHost : IBrowserHost
    {
        public List<string> Opened { get; } = [];
        public List<string> Info { get; } = [];
        public List<string> Errors { get; } = [];
        public List<string> OpenedWith { get; } = [];
        public List<string> Asked { get; } = [];
        public List<string> Chosen { get; } = [];
        public List<FileJobRequest> Jobs { get; } = [];
        public Action? AfterJob { get; set; }

        // Whether the preview was shown when the browser opened a file, so that a test can see the order.
        public Func<bool>? PreviewingNow { get; set; }
        public List<bool> PreviewingAtOpen { get; } = [];

        public bool OpenFile(string path)
        {
            Opened.Add(path);
            PreviewingAtOpen.Add(PreviewingNow?.Invoke() ?? false);
            return true;
        }

        public bool OpenNewScratchpad(string path) { Scratchpads.Add(path); return true; }
        public List<string> Scratchpads { get; } = [];

        public List<(string Path, SearchQuery Query, int Line, int Column)> OpenedAt { get; } = [];
        public bool OpenFileAt(string path, SearchQuery query, int line, int column) { OpenedAt.Add((path, query, line, column)); return true; }

        public Action? GoToTarget { get; private set; }
        public bool OpenWith(string path, System.Drawing.Rectangle? anchor, Action? goToTarget = null, Action? run = null)
        {
            OpenedWith.Add(path);
            GoToTarget = goToTarget;
            return true;
        }
        public FileListFormats Formats { get; private set; } = FileListFormats.Default;
        public void SetFormats(FileListFormats formats) => Formats = formats;
        public string? GuardFileOperation(string operation, string path) => null;
        public void RunTerminalAction(TerminalAction action, string directory, string? file = null) { }
        public void ShowInfo(string text) => Info.Add(text);
        public void ShowError(BrowserView browser, string message, Action? closed = null) { Errors.Add(message); closed?.Invoke(); }
        public void NewBrowserTab(BrowserView source) { }
        public void LeaveBrowser() { }
        public IReadOnlyList<PaletteCommand> CopyPathItems(string path) => [new PaletteCommand($"Copy {Path.GetFileName(path)}", () => { })];
        public void BrowserChanged() { }

        public RecentSession RecentFiles(string folder) => new(null, folder, folder, _ => null, File.Exists, Directory.Exists, []);

        public void Renamed(string oldPath, string newPath) { }

        // A job runs at once here, and its problems are the errors the browser shows.
        public bool StartFileJob(BrowserView browser, FileJobRequest request)
        {
            Jobs.Add(request);
            FileJobResult result = SynchronousJob.Run(request, (_, _) => null);
            Errors.AddRange(result.Errors.Select(error => error.Message));
            AfterJob?.Invoke();
            return true;
        }
    }

    private sealed record Harness(IApplication App, Window Window, BrowserView Browser, FakeHost Host, string Root)
    {
        public BrowserPane Active => Browser.Active;
        public FilePreview Preview => Browser.Active.Preview;
        public FileListView List => Browser.List;
        public TextField PathBox => Browser.PathBox;
        public BrowserPane Other => Browser.Other ?? throw new InvalidOperationException("The browser is not split.");
    }

    private static string NewFolder()
    {
        string root = Path.Combine(Path.GetTempPath(), $"termex-preview-browser-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    // The text of a file: the lines "line 01" to "line 60", each with a line break, so the file has Lines lines.
    private static string Text(int count = Lines, string word = "line") =>
        string.Concat(Enumerable.Range(1, count).Select(i => $"{word} {i:00}\n"));

    // Runs the body in a browser over a new folder, which setup fills, at a size. The browser is activated before the body starts.
    private static void Scenario(Action<string> setup, Func<Harness, IEnumerable<bool>> body, int width = 80, int height = 12, Action<Harness>? prepare = null)
    {
        string root = NewFolder();
        try
        {
            setup(root);
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(width, height);
            var host = new FakeHost();
            var window = new Window { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), BorderStyle = LineStyle.None };
            var browser = new BrowserView(app, host, root)
            {
                // A menu, a palette, a name and a choice are modal and would stop the loop the scenario runs on, so the tests replace them.
                ShowMenu = (_, _) => { },
                ShowPalette = _ => { },
                AskName = (title, _, done) => { host.Asked.Add(title); done(null); },
                AskPath = (title, _, _, _, done) => { host.Asked.Add(title); done(null); },
                Choose = (title, _, _, chosen) => { host.Chosen.Add(title); chosen(null); },
            };
            host.AfterJob = browser.Refresh;
            window.Add(browser);
            var harness = new Harness(app, window, browser, host, root);
            host.PreviewingNow = () => browser.Active.IsPreviewing;
            prepare?.Invoke(harness);
            UiScenario.Run(app, window, () => Start(harness, body));
        }
        finally { Directory.Delete(root, true); }
    }

    private static IEnumerable<bool> Start(Harness h, Func<Harness, IEnumerable<bool>> body)
    {
        h.Browser.Activate();
        yield return true;
        foreach (bool tick in UiScenario.Until(() => !h.List.IsLoading && h.List.Folder == h.Root, "The folder")) yield return tick;
        foreach (bool tick in body(h)) yield return tick;
    }

    private static void Press(Harness h, Key key) => h.App.Keyboard.RaiseKeyDownEvent(key);

    private static void Type(Harness h, string text)
    {
        foreach (char c in text) h.App.Keyboard.RaiseKeyDownEvent((Key)c);
    }

    private static void Wheel(Harness h, MouseFlags flags) =>
        h.App.Mouse.RaiseMouseEvent(new Terminal.Gui.Input.Mouse { Flags = flags, ScreenPosition = new System.Drawing.Point(5, 3) });

    // Moves the list's cursor to the named entry with the Down key.
    private static void CursorTo(Harness h, string name)
    {
        Press(h, Key.Home);
        for (int i = 0; i < 100 && h.List.Current?.Name != name; i++) Press(h, Key.CursorDown);
        Assert.Equal(name, h.List.Current?.Name);
    }

    // Puts the cursor on a file and presses Right, then waits until its preview is shown.
    private static IEnumerable<bool> OpenPreview(Harness h, string name)
    {
        // A pane that was just opened, as by a split, may still be reading its folder.
        foreach (bool tick in UiScenario.Until(() => h.List.Entries.Any(entry => entry.Name == name), $"The row of {name}")) yield return tick;
        CursorTo(h, name);
        Press(h, Key.CursorRight);
        foreach (bool tick in UiScenario.Until(() => h.Active.Preview.IsShown, $"The preview of {name}")) yield return tick;
    }

    // Waits until the list shows the details of every entry. They are read in the background after the rows appear, so a snapshot of the list taken
    // earlier has blank Mode cells that are filled by the time the preview closes.
    private static IEnumerable<bool> DetailsRead(Harness h) =>
        UiScenario.Until(() => h.List.Entries.All(entry => entry.Details is not null), "The details of the list");

    private static string Row(Harness h, int row) => UiScenario.Row(h.App, row);

    // The cell at a row and a column, as the driver holds it after a layout and draw.
    private static Terminal.Gui.Drawing.Attribute Cell(Harness h, int row, int column)
    {
        h.App.LayoutAndDraw();
        return h.App.Driver!.Contents![row, column].Attribute ?? default;
    }

    // The row of the header: the one that shows the preview's status, which only the header shows while a preview is shown.
    private static int HeaderRow(Harness h)
    {
        int row = Enumerable.Range(0, h.App.Screen.Height).FirstOrDefault(row => Row(h, row).Contains("preview  ", StringComparison.Ordinal), -1);
        Assert.True(row >= 0, "The header shows the preview's status");
        return row;
    }

    // The screen and the focus, for the message of a failed assertion.
    private static string Dump(Harness h, string when) =>
        $"{when}: preview focus {h.Preview.HasFocus}, area focus {h.Preview.Area.HasFocus}, shown {h.Active.IsPreviewing}, find {h.Preview.FindOpen}\n"
        + string.Join("\n", Screen(h));

    private static string[] Screen(Harness h) => Enumerable.Range(0, h.App.Screen.Height).Select(row => Row(h, row)).ToArray();

    private static bool ScreenHas(Harness h, string text) => Screen(h).Any(row => row.Contains(text, StringComparison.Ordinal));

    // The numbers of the lines the preview shows, in the order they appear on the screen: the first is the top row.
    private static int[] Shown(Harness h) =>
        Regex.Matches(string.Join("\n", Screen(h)), @"(?:line|changed) (\d+)").Select(match => int.Parse(match.Groups[1].Value)).ToArray();

    // The rows of a text pane are one fewer than the screen's, less the path row and the hints row.
    private static int PageRows(Harness h) => Shown(h).Length;

    private static IEnumerable<bool> WaitForShown(Harness h, Func<bool> condition, string what)
    {
        foreach (bool tick in UiScenario.Until(condition, what)) yield return tick;
    }

    // Writes a text file under the folder, as a new text.
    private static void Write(string root, string name, string text) => File.WriteAllText(Path.Combine(root, name), text);

    // Opens a file's preview, then the Right key's result, and checks the list is back with the cursor on the same entry and the same rows.
    private static void AssertListRestored(Harness h, string[] before, string name)
    {
        Assert.False(h.Active.IsPreviewing);
        Assert.True(h.List.Visible);
        Assert.True(h.List.HasFocus);
        Assert.Equal(name, h.List.Current?.Name);
        Assert.Equal(before, Screen(h));
    }

    // Point 1: Right on a file shows its text, and Right on a folder enters it.

    // The cells of the current-line mark on the screen, as row and column: each cell with the background of CurrentLineMark.Attribute.
    private static List<(int Row, int Column)> Marks(Harness h)
    {
        h.App.LayoutAndDraw();
        var marks = new List<(int Row, int Column)>();
        for (int row = 0; row < h.App.Screen.Height; row++)
        {
            for (int column = 0; column < h.App.Screen.Width; column++)
            {
                if (h.App.Driver!.Contents![row, column].Attribute?.Background == CurrentLineMark.Attribute.Background)
                {
                    marks.Add((row, column));
                }
            }
        }

        return marks;
    }

    [Fact]
    public void The_caret_row_of_a_preview_is_marked_in_the_line_number_gutter_only_while_its_cursor_shows()
    {
        Scenario(root => Write(root, "text.txt", Text(30)), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;
            Assert.Empty(Marks(h));

            Press(h, Key.Space);
            var marks = Marks(h);
            // The cursor starts on the first row shown, and the mark covers the number's two columns, before the gap and the text.
            Assert.Equal(2, marks.Count);
            (int row, int column) = marks[0];
            Assert.Contains($"line {Shown(h)[0]:00}", Row(h, row), StringComparison.Ordinal);
            Assert.Equal((row, column + 1), marks[1]);
            Assert.Equal(Row(h, row).IndexOf(" line", StringComparison.Ordinal), column + 2);

            Press(h, Key.CursorDown);
            Assert.Equal([(row + 1, column), (row + 1, column + 1)], Marks(h));

            Press(h, Key.Space);
            Assert.Empty(Marks(h));
        }
    }

    [Fact]
    public void Preview_shares_wrap_and_scrolls_long_lines_without_moving_the_cursor()
    {
        Scenario(root => Write(root, "text.txt", new string('a', 180)), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;
            Assert.True(h.Preview.Area.WordWrap);
            Press(h, Key.W.WithAlt);
            yield return true;
            Assert.False(h.Preview.Area.WordWrap);
            Assert.False(ReadingPreferences.For(h.App).Wrap);
            Press(h, Key.CursorRight.WithShift);
            yield return true;
            Assert.True(h.Preview.Area.Viewport.X > 0);
            Press(h, Key.W.WithAlt);
            yield return true;
            Assert.Equal(0, h.Preview.Area.Viewport.X);
        }
    }

    [Fact]
    public void Go_to_line_works_from_scroll_cursor_and_find_and_cancel_preserves_position()
    {
        Scenario(root => Write(root, "text.txt", new string('x', 5000) + "\n" + Text()), Body,
            prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;
            Press(h, Key.G.WithCtrl);
            yield return true;
            Assert.IsType<TextInputDialog>(DialogScope.Of(h.Preview)!.TopDialog);
            Type(h, "2");
            Press(h, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => DialogScope.Of(h.Preview)!.TopDialog == null, "Go to line closed")) yield return tick;
            Assert.True(h.Preview.ShowsCursor);
            Assert.Contains("2:1", h.Preview.StatusText());
            int offset = h.Preview.Area.CaretOffset;
            Press(h, Key.G.WithCtrl);
            yield return true;
            Press(h, Key.Esc);
            foreach (bool tick in UiScenario.Until(() => DialogScope.Of(h.Preview)!.TopDialog == null, "Cancelled go to line")) yield return tick;
            Assert.Equal(offset, h.Preview.Area.CaretOffset);
            Press(h, Key.F.WithCtrl);
            yield return true;
            Assert.True(h.Preview.FindBar.HasFocus);
            Press(h, Key.G.WithCtrl);
            yield return true;
            Assert.IsType<TextInputDialog>(DialogScope.Of(h.Preview)!.TopDialog);
            Type(h, "3");
            Press(h, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => DialogScope.Of(h.Preview)!.TopDialog == null, "Go to line from find")) yield return tick;
            Assert.Contains("3:1", h.Preview.StatusText());
        }
    }

    [Fact]
    public void Go_to_line_beyond_cut_preview_reports_limit()
    {
        Scenario(root => Write(root, "large.txt", string.Concat(Enumerable.Repeat("0123456789\n", 100000))), Body,
            prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "large.txt")) yield return tick;
            Press(h, Key.G.WithCtrl);
            yield return true;
            Type(h, "100000");
            Press(h, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => DialogScope.Of(h.Preview)!.TopDialog == null, "Go to line closed")) yield return tick;
            Assert.Contains(h.Host.Info, message => message.Contains("beyond the first 1 MB"));
        }
    }

    [Fact]
    public void Right_on_a_file_shows_its_text_in_place_of_the_list_with_the_header_of_the_preview()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;

            Assert.False(h.List.Visible);
            Assert.True(h.Active.PreviewHeaderView.Visible);
            Assert.False(h.PathBox.Visible);
            Assert.False(h.PathBox.Enabled);
            Assert.True(ScreenHas(h, "preview  Top  61 lines"));
            string hints = Row(h, h.App.Screen.Height - 1);
            Assert.StartsWith("Space Cursor  ^F Find  ^G Go to line ", hints, StringComparison.Ordinal);
            Assert.Contains("F10 Menu  ^P Commands  Alt+T Tabs", hints);
            Assert.EndsWith("Alt+T Tabs", hints.TrimEnd());
            Assert.Equal(1, hints.Split("^F Find").Length - 1);
        }
    }

    [Fact]
    public void Right_on_a_folder_still_enters_it_and_does_not_preview()
    {
        Scenario(root => Directory.CreateDirectory(Path.Combine(root, "sub")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "sub");
            Press(h, Key.CursorRight);
            foreach (bool tick in UiScenario.Until(() => !h.List.IsLoading && h.List.Folder == Path.Combine(h.Root, "sub"), "The subfolder")) yield return tick;

            Assert.False(h.Active.IsPreviewing);
            Assert.True(h.List.Visible);
        }
    }

    // Point 2: Left, Esc and Enter close the preview; the list comes back as it was.

    [Fact]
    public void Left_closes_the_preview_and_the_list_comes_back_as_it_was()
    {
        Scenario(root => { Write(root, "text.txt", Text()); Write(root, "other.txt", "x\n"); }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "text.txt");
            foreach (bool tick in DetailsRead(h)) yield return tick;
            string[] before = Screen(h);
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;

            Press(h, Key.CursorLeft);

            AssertListRestored(h, before, "text.txt");
        }
    }

    [Fact]
    public void Esc_closes_the_preview_and_the_list_comes_back_as_it_was()
    {
        Scenario(root => { Write(root, "text.txt", Text()); Write(root, "other.txt", "x\n"); }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "text.txt");
            foreach (bool tick in DetailsRead(h)) yield return tick;
            string[] before = Screen(h);
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;

            Press(h, Key.Esc);

            AssertListRestored(h, before, "text.txt");
        }
    }

    [Fact]
    public void Enter_closes_the_preview_and_then_opens_the_file_once()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;

            Press(h, Key.Enter);

            Assert.Equal(new[] { Path.Combine(h.Root, "text.txt") }, h.Host.Opened);
            Assert.Equal(new[] { false }, h.Host.PreviewingAtOpen);
            Assert.False(h.Active.IsPreviewing);
        }
    }

    [Fact]
    public void Closing_the_preview_keeps_the_marks_and_the_sort()
    {
        Scenario(root =>
        {
            Write(root, "text.txt", Text());
            Write(root, "big.txt", new string('x', 500));
            Write(root, "small.txt", "y\n");
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.List.Sort(FolderSortColumn.Size, false);
            CursorTo(h, "small.txt");
            Press(h, Key.Space);
            Assert.Equal(1, h.List.MarkedCount);
            CursorTo(h, "text.txt");
            foreach (bool tick in DetailsRead(h)) yield return tick;
            string[] before = Screen(h);
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;

            Press(h, Key.Esc);

            AssertListRestored(h, before, "text.txt");
            Assert.Equal(1, h.List.MarkedCount);
            Assert.Equal(FolderSortColumn.Size, h.List.SortColumn);
            Assert.False(h.List.SortAscending);
        }
    }

    [Fact]
    public void Closing_the_preview_keeps_the_search_results_the_list_had()
    {
        Scenario(root =>
        {
            Write(root, "alpha1.txt", "a\n");
            Write(root, "alpha2.txt", "b\n");
            Write(root, "beta.txt", "c\n");
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F.WithCtrl);
            Type(h, "alpha");
            Press(h, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => !h.List.IsSearchRunning && h.List.FoundEntries.Count == 2, "The search")) yield return tick;
            CursorTo(h, "alpha2.txt");
            foreach (bool tick in DetailsRead(h)) yield return tick;
            string[] before = Screen(h);
            foreach (bool tick in OpenPreview(h, "alpha2.txt")) yield return tick;

            Press(h, Key.Esc);

            AssertListRestored(h, before, "alpha2.txt");
            Assert.True(h.List.IsSearching);
            Assert.Equal("alpha", h.List.SearchTerms);
            Assert.Equal(2, h.List.FoundEntries.Count);
        }
    }

    // Point 3: without the cursor, the keys scroll one row or one page, stop at the ends, and the wheel scrolls.

    [Fact]
    public void Without_the_cursor_the_keys_and_the_wheel_scroll_and_stop_at_both_ends()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;
            int page = PageRows(h);
            Assert.Equal(1, Shown(h)[0]);

            Press(h, Key.CursorDown);
            Assert.Equal(2, Shown(h)[0]);
            Press(h, Key.CursorUp);
            Assert.Equal(1, Shown(h)[0]);
            Press(h, Key.CursorUp);
            Assert.Equal(1, Shown(h)[0]);

            Press(h, Key.PageDown);
            Assert.Equal(1 + page, Shown(h)[0]);
            Press(h, Key.PageUp);
            Assert.Equal(1, Shown(h)[0]);

            Press(h, Key.End);
            Assert.Equal(Lines, Shown(h).Last());
            int last = Shown(h)[0];
            Press(h, Key.CursorDown);
            Press(h, Key.PageDown);
            Assert.Equal(last, Shown(h)[0]);

            Press(h, Key.Home);
            Assert.Equal(1, Shown(h)[0]);

            Wheel(h, MouseFlags.WheeledDown);
            Assert.Equal(4, Shown(h)[0]);
            Wheel(h, MouseFlags.WheeledUp);
            Assert.Equal(1, Shown(h)[0]);
            Wheel(h, MouseFlags.WheeledUp);
            Assert.Equal(1, Shown(h)[0]);

            Assert.False(h.Preview.ShowsCursor);
            Assert.False(h.Preview.Area.HasFocus);
        }
    }

    // The gutter numbers each file line on its first row only: a wrapped line's other rows are blank in the gutter, so the text starts at the same column.
    [Fact]
    public void The_gutter_numbers_each_file_line_on_its_first_row_and_a_wrapped_line_has_a_blank_gutter_on_its_other_rows()
    {
        string wrapped = new string('w', 300);
        Scenario(root => Write(root, "text.txt", $"first\n{wrapped}\nthird\n"), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;

            int first = Enumerable.Range(0, h.App.Screen.Height).First(row => Row(h, row).Contains("first", StringComparison.Ordinal));
            int start = Enumerable.Range(0, h.App.Screen.Height).First(row => Row(h, row).Contains("www", StringComparison.Ordinal));
            string firstText = Row(h, first);
            Assert.Matches(@"\b1 first", firstText);
            Assert.Matches(@"\b2 www", Row(h, start));

            // The second visual row of the wrapped line holds more w's and no number: the text starts at the column of the first row's text.
            string continuation = Row(h, start + 1);
            int column = Row(h, start).IndexOf("www", StringComparison.Ordinal);
            Assert.Equal(column, continuation.IndexOf('w'));
            Assert.True(continuation[..column].Trim().Length == 0, "The gutter of a continuation row is blank.");
            yield return true;
        }
    }

    [Fact]
    public void Without_the_cursor_Right_does_nothing_and_no_cursor_is_shown()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;
            string[] before = Screen(h);

            Press(h, Key.CursorRight);

            Assert.True(h.Active.IsPreviewing);
            Assert.False(h.Preview.ShowsCursor);
            Assert.Equal(before, Screen(h));
            yield return true;
        }
    }

    // Point 4: Space shows the cursor; it moves, selects, copies, and hides without scrolling; Esc closes with the cursor.

    [Fact]
    public void Space_shows_the_cursor_on_the_first_visible_row_without_scrolling_and_Down_moves_it()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;
            Press(h, Key.CursorDown);
            Press(h, Key.CursorDown);
            Press(h, Key.CursorDown);
            int top = Shown(h)[0];
            Assert.Equal(4, top);
            int[] before = Shown(h);

            Press(h, Key.Space);

            Assert.True(h.Preview.ShowsCursor);
            Assert.True(h.Preview.Area.HasFocus);
            var caret = h.Preview.Area.Document!.GetLocation(h.Preview.Area.CaretOffset);
            Assert.Equal(top, caret.Line);
            Assert.Equal(1, caret.Column);
            Assert.Equal(before, Shown(h));

            Press(h, Key.CursorDown);

            caret = h.Preview.Area.Document!.GetLocation(h.Preview.Area.CaretOffset);
            Assert.Equal(top + 1, caret.Line);
            Assert.Equal(before, Shown(h));
        }
    }

    [Fact]
    public void Shift_Down_selects_and_Ctrl_C_copies_the_selection_to_the_terminal()
    {
        var written = new List<string>();
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;
            h.Preview.WriteRaw = written.Add;
            Press(h, Key.Space);

            Press(h, Key.CursorDown.WithShift);

            Assert.True(h.Preview.Area.HasSelection);
            Assert.Equal("line 01\n", h.Preview.Area.SelectedText);
            Press(h, Key.C.WithCtrl);
            string expected = Convert.ToBase64String(Encoding.UTF8.GetBytes("line 01\n"));
            Assert.Single(written);
            Assert.Contains(expected, written[0]);
        }
    }

    // A right click as a terminal sends it: the button pressed, released and then clicked, at a cell of the preview's text.
    private static System.Drawing.Point RightClick(Harness h)
    {
        h.App.LayoutAndDraw();
        System.Drawing.Rectangle area = h.Preview.Area.FrameToScreen();
        var point = new System.Drawing.Point(area.X + 3, area.Y + 4);
        foreach (MouseFlags flags in new[] { MouseFlags.RightButtonPressed, MouseFlags.RightButtonReleased, MouseFlags.RightButtonClicked })
        {
            h.App.Mouse.RaiseMouseEvent(new Terminal.Gui.Input.Mouse { Flags = flags, ScreenPosition = point });
        }

        return point;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_right_click_in_the_preview_opens_the_preview_menu_at_the_pointer_and_keeps_the_selection(bool cursor)
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;
            if (cursor)
            {
                Press(h, Key.Space);
                Press(h, Key.CursorDown.WithShift);
                Assert.Equal("line 01\n", h.Preview.Area.SelectedText);
            }

            int caret = h.Preview.Area.CaretOffset;
            var menus = new List<(System.Drawing.Rectangle Anchor, string[] Names)>();
            h.Browser.ShowMenu = (anchor, groups) => menus.Add((anchor, [.. groups.SelectMany(group => group).Select(command => command.Name)]));

            System.Drawing.Point point = RightClick(h);
            yield return true;

            var menu = Assert.Single(menus);
            Assert.Equal(point, menu.Anchor.Location);
            Assert.Equal("Open", menu.Names[0]);
            Assert.Contains(cursor ? "Hide cursor" : "Show cursor", menu.Names);
            Assert.Equal(cursor, menu.Names.Contains("Copy"));

            // The text has no menu of its own, and the caret and the selection are as they were.
            Assert.Null(h.App.Popovers!.GetActivePopover());
            Assert.Equal(cursor, h.Preview.Area.HasSelection);
            if (cursor) Assert.Equal("line 01\n", h.Preview.Area.SelectedText);
            Assert.Equal(caret, h.Preview.Area.CaretOffset);
            Assert.True(h.Preview.HasFocus);
        }
    }

    [Fact]
    public void Left_with_the_cursor_moves_it_and_does_not_close_the_preview()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;
            Press(h, Key.Space);
            Press(h, Key.CursorRight);
            Assert.Equal(2, h.Preview.Area.Document!.GetLocation(h.Preview.Area.CaretOffset).Column);

            Press(h, Key.CursorLeft);

            Assert.True(h.Active.IsPreviewing);
            Assert.True(h.Preview.ShowsCursor);
            Assert.Equal(1, h.Preview.Area.Document!.GetLocation(h.Preview.Area.CaretOffset).Column);
            yield return true;
        }
    }

    [Fact]
    public void Space_hides_the_cursor_drops_the_selection_and_does_not_scroll()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;
            Press(h, Key.CursorDown);
            Press(h, Key.CursorDown);
            Press(h, Key.Space);
            Press(h, Key.CursorDown.WithShift);
            Assert.True(h.Preview.Area.HasSelection);
            int[] before = Shown(h);

            Press(h, Key.Space);

            Assert.False(h.Preview.ShowsCursor);
            Assert.False(h.Preview.Area.HasSelection);
            Assert.True(h.Preview.HasFocus);
            Assert.False(h.Preview.Area.CanFocus);
            Assert.Equal(before, Shown(h));
            yield return true;
        }
    }

    [Fact]
    public void Esc_with_the_cursor_closes_the_preview()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;
            Press(h, Key.Space);

            Press(h, Key.Esc);

            Assert.False(h.Active.IsPreviewing);
            Assert.True(h.List.HasFocus);
            yield return true;
        }
    }

    // Point 5: the text is read-only with and without the cursor.

    [Fact]
    public void Editing_keys_and_paste_leave_the_text_unchanged_without_and_with_the_cursor()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;
            string text = h.Preview.Area.Text;

            Type(h, "x");
            Press(h, Key.Delete);
            Press(h, Key.Delete.WithShift);
            Press(h, Key.Backspace);
            Press(h, Key.X.WithCtrl);
            Press(h, Key.V.WithCtrl);
            Press(h, Key.Z.WithCtrl);
            Press(h, Key.W.WithCtrl);
            Press(h, Key.K.WithCtrl);
            Assert.Equal(text, h.Preview.Area.Text);
            Assert.True(h.Active.IsPreviewing);

            Press(h, Key.Space);
            Type(h, "x");
            Press(h, Key.Delete);
            Press(h, Key.Backspace);
            Press(h, Key.X.WithCtrl);
            Press(h, Key.V.WithCtrl);
            Press(h, Key.Z.WithCtrl);
            Press(h, Key.W.WithCtrl);
            Press(h, Key.K.WithCtrl);
            h.Preview.Area.InvokeCommand(Command.Paste);
            Assert.Equal(text, h.Preview.Area.Text);
            Assert.True(h.Active.IsPreviewing);
            yield return true;
        }
    }

    // Point 6: Ctrl+F finds and selects; Enter and F3 go on; Esc closes the bar, then the preview.

    [Fact]
    public void Ctrl_F_finds_and_selects_Enter_and_F3_go_on_and_Esc_closes_the_bar_then_the_preview()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;

            Press(h, Key.F.WithCtrl);
            Assert.True(h.Preview.FindOpen);
            Type(h, "line 1");
            Press(h, Key.Enter);

            Assert.True(h.Preview.HasFocus);
            Assert.Equal("line 1", h.Preview.Area.SelectedText);
            int first = h.Preview.Area.SelectionStart;

            Press(h, Key.F3);
            Assert.Equal("line 1", h.Preview.Area.SelectedText);
            Assert.True(h.Preview.Area.SelectionStart > first);

            Press(h, Key.Esc);
            Assert.False(h.Preview.FindOpen, Dump(h, "after the first Esc"));
            Assert.True(h.Active.IsPreviewing, Dump(h, "after the first Esc"));

            Press(h, Key.Esc);
            Assert.False(h.Active.IsPreviewing, Dump(h, "after the second Esc"));
            yield return true;
        }
    }

    // Point 7: refusals stay in the listing, with a message.

    [Fact]
    public void A_file_with_NUL_bytes_is_refused_and_the_listing_stays_with_a_message()
    {
        Scenario(root => File.WriteAllBytes(Path.Combine(root, "data.bin"), [0x41, 0x00, 0x42]), Body);

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "data.bin");
            Press(h, Key.CursorRight);
            foreach (bool tick in UiScenario.Until(() => h.Host.Info.Count == 1, "The refusal")) yield return tick;

            Assert.Equal("The file contains NUL characters and cannot be opened as text.", h.Host.Info[0]);
            Assert.False(h.Active.IsPreviewing);
            Assert.True(h.List.Visible);
            Assert.False(h.Preview.IsPending);
        }
    }

    [Fact]
    public void A_file_with_invalid_UTF_8_is_refused_and_the_listing_stays_with_a_message()
    {
        Scenario(root => File.WriteAllBytes(Path.Combine(root, "bad.txt"), [0x41, 0x80, 0x0A]), Body);

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "bad.txt");
            Press(h, Key.CursorRight);
            foreach (bool tick in UiScenario.Until(() => h.Host.Info.Count == 1, "The refusal")) yield return tick;

            Assert.False(string.IsNullOrWhiteSpace(h.Host.Info[0]));
            Assert.False(h.Active.IsPreviewing);
            Assert.True(h.List.Visible);
        }
    }

    [Fact]
    public void A_file_that_is_gone_is_refused_with_its_name_and_the_listing_stays()
    {
        Scenario(root =>
        {
            Write(root, "gone.txt", Text());
            Write(root, "other.txt", "x\n");
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "gone.txt");
            File.Delete(Path.Combine(h.Root, "gone.txt"));
            Press(h, Key.CursorRight);
            foreach (bool tick in UiScenario.Until(() => h.Host.Info.Count == 1, "The refusal")) yield return tick;

            Assert.Equal("gone.txt does not exist.", h.Host.Info[0]);
            Assert.False(h.Active.IsPreviewing);
            Assert.True(h.List.Visible);
        }
    }

    [Fact]
    public void A_read_that_throws_is_refused_with_its_message_and_is_not_left_waiting()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "text.txt");
            h.Preview.Read = (_, _) => throw new IOException("disk gone");
            Press(h, Key.CursorRight);
            foreach (bool tick in UiScenario.Until(() => h.Host.Info.Count == 1, "The refusal")) yield return tick;
            Assert.Equal("text.txt cannot be read: disk gone", h.Host.Info[0]);
            Assert.False(h.Preview.IsPending);

            h.Preview.Read = (_, _) => throw new InvalidOperationException("bad state");
            Press(h, Key.CursorRight);
            foreach (bool tick in UiScenario.Until(() => h.Host.Info.Count == 2, "The second refusal")) yield return tick;
            Assert.Equal("text.txt cannot be read: bad state", h.Host.Info[1]);
            Assert.False(h.Preview.IsPending);
            Assert.True(h.List.Visible);
        }
    }

    // Point 8: a held read.

    [Fact]
    public void A_held_read_says_Reading_and_keeps_the_listing_until_the_read_is_applied()
    {
        using var gate = new ManualResetEventSlim(false);
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Preview.Read = (path, token) => { gate.Wait(); return PreviewText.ReadFile(path, token); };
            CursorTo(h, "text.txt");
            Press(h, Key.CursorRight);

            Assert.True(h.Preview.IsPending);
            Assert.True(h.List.Visible);
            Assert.True(ScreenHas(h, "Reading…"));

            gate.Set();
            foreach (bool tick in UiScenario.Until(() => h.Preview.IsShown, "The applied read")) yield return tick;
            Assert.True(h.Active.IsPreviewing);
        }
    }

    [Fact]
    public void Moving_the_cursor_cancels_a_held_read_and_the_late_result_is_dropped()
    {
        using var gate = new ManualResetEventSlim(false);
        Scenario(root =>
        {
            Write(root, "text.txt", Text());
            Write(root, "other.txt", "x\n");
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            // The read ignores the cancellation, so its result arrives after the cancel and must be dropped.
            h.Preview.Read = (path, _) => { gate.Wait(); return PreviewText.ReadFile(path, CancellationToken.None); };
            CursorTo(h, "text.txt");
            Press(h, Key.CursorRight);
            Assert.True(h.Preview.IsPending);

            // text.txt is the last entry of the folder, so the cursor moves up from it.
            Press(h, Key.CursorUp);
            Assert.False(h.Preview.IsPending);

            gate.Set();
            for (int i = 0; i < 20; i++) yield return true;
            Assert.False(h.Preview.IsShown);
            Assert.True(h.List.Visible);
            Assert.True(h.List.HasFocus);
        }
    }

    [Fact]
    public void Esc_cancels_a_held_read()
    {
        using var gate = new ManualResetEventSlim(false);
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Preview.Read = (path, _) => { gate.Wait(); return PreviewText.ReadFile(path, CancellationToken.None); };
            CursorTo(h, "text.txt");
            Press(h, Key.CursorRight);

            Press(h, Key.Esc);
            Assert.False(h.Preview.IsPending);

            gate.Set();
            for (int i = 0; i < 20; i++) yield return true;
            Assert.False(h.Preview.IsShown);
            Assert.True(h.List.Visible);
        }
    }

    [Fact]
    public void Disposing_the_browser_during_a_held_read_does_nothing_bad()
    {
        using var gate = new ManualResetEventSlim(false);
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Preview.Read = (path, token) => { gate.Wait(); return PreviewText.ReadFile(path, token); };
            CursorTo(h, "text.txt");
            Press(h, Key.CursorRight);
            Assert.True(h.Preview.IsPending);

            h.Browser.Dispose();
            gate.Set();
            for (int i = 0; i < 20; i++) yield return true;
            Assert.False(h.Preview.IsShown);
        }
    }

    // Point 9: the split.

    [Fact]
    public void In_a_split_the_preview_is_in_one_pane_and_Tab_goes_to_the_other_list_and_back()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F6);
            foreach (bool tick in UiScenario.Until(() => h.Browser.Other is not null, "The split")) yield return tick;
            BrowserPane first = h.Active;
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;

            Press(h, Key.Tab);
            Assert.NotSame(first, h.Active);
            Assert.True(h.Active.List.HasFocus);
            Assert.True(first.IsPreviewing);

            Press(h, Key.Tab);
            Assert.Same(first, h.Active);
            Assert.True(first.Preview.HasFocus);
            Assert.True(first.IsPreviewing);
        }
    }

    [Fact]
    public void The_hints_follow_the_active_pane_in_a_split()
    {
        // Wide enough for the preview hints beside the right part.
        Scenario(root => Write(root, "text.txt", Text()), Body, width: 110);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F6);
            foreach (bool tick in UiScenario.Until(() => h.Browser.Other is not null, "The split")) yield return tick;
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;
            int last = h.App.Screen.Height - 1;
            Assert.True(Row(h, last).Contains("Space Cursor", StringComparison.Ordinal), Dump(h, "the split, previewing"));

            Press(h, Key.Tab);
            Assert.Contains("Alt+C Copy  Alt+M Move", Row(h, last));
            Assert.DoesNotContain("Space Cursor", Row(h, last));

            Press(h, Key.Tab);
            Assert.Contains("Space Cursor", Row(h, last));
        }
    }

    [Fact]
    public void Closing_the_side_that_previews_with_F6_disposes_it_safely()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F6);
            foreach (bool tick in UiScenario.Until(() => h.Browser.Other is not null, "The split")) yield return tick;
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;

            Press(h, Key.F6);

            Assert.Null(h.Browser.Other);
            Assert.False(h.Browser.Active.IsPreviewing);
            Assert.True(h.List.Visible);
            Assert.True(ScreenHas(h, "text.txt"));
            yield return true;
        }
    }

    // Point 10: the list's commands do nothing while the active pane previews.

    [Fact]
    public void The_list_commands_do_nothing_while_the_active_pane_previews()
    {
        Scenario(root =>
        {
            Write(root, "text.txt", Text());
            Write(root, "other.txt", "x\n");
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;
            int before = Directory.GetFileSystemEntries(h.Root).Length;

            Press(h, Key.R.WithCtrl);
            Press(h, Key.F2);
            Press(h, Key.Delete);
            Press(h, Key.N.WithCtrl);
            Press(h, Key.C.WithAlt);
            Press(h, Key.M.WithAlt);
            Press(h, Key.Enter.WithCtrl);

            Assert.True(h.Active.IsPreviewing);
            Assert.Empty(h.Host.Asked);
            Assert.Empty(h.Host.Chosen);
            Assert.Empty(h.Host.Jobs);
            Assert.Empty(h.Host.OpenedWith);
            Assert.Empty(h.Host.Opened);
            Assert.Equal(before, Directory.GetFileSystemEntries(h.Root).Length);
            Assert.True(File.Exists(Path.Combine(h.Root, "text.txt")));
            yield return true;
        }
    }

    [Fact]
    public void Ctrl_L_closes_the_preview_and_focuses_the_path()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;

            Press(h, Key.L.WithCtrl);

            Assert.False(h.Active.IsPreviewing);
            Assert.True(h.PathBox.HasFocus);
            Assert.True(h.PathBox.Enabled);
            Assert.True(h.PathBox.Visible);
            Assert.False(h.Active.PreviewHeaderView.Visible);
            yield return true;
        }
    }

    // The header takes the path row while the preview shows, and the path and the status come back when it closes.

    [Fact]
    public void The_header_takes_the_path_row_while_the_preview_shows_and_the_path_and_status_come_back_when_it_closes()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            Assert.False(h.Active.PreviewHeaderView.Visible);
            Assert.True(h.PathBox.Visible);
            Assert.True(h.Active.StatusLabel.Visible);

            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;

            Assert.True(h.Active.PreviewHeaderView.Visible);
            Assert.False(h.PathBox.Visible);
            Assert.False(h.Active.StatusLabel.Visible);

            Press(h, Key.CursorLeft);

            Assert.False(h.Active.IsPreviewing);
            Assert.False(h.Active.PreviewHeaderView.Visible);
            Assert.True(h.PathBox.Visible);
            Assert.True(h.Active.StatusLabel.Visible);
            Assert.Equal(h.Root, h.PathBox.Text);
            yield return true;
        }
    }

    [Fact]
    public void The_header_shows_the_full_path_and_the_status_with_the_file_name_in_the_tab_colour()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body, width: 160);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;

            string path = Path.Combine(h.Root, "text.txt");
            int row = HeaderRow(h);
            string text = Row(h, row);
            int start = text.IndexOf(path, StringComparison.Ordinal);
            Assert.True(start >= 0, $"The header shows the full path: {text}");
            Assert.Contains("preview  Top  61 lines", text, StringComparison.Ordinal);

            // The directory part, with its separator, is in the bar's text colour; the file name is bold in the file name colour for the bar's background.
            int nameStart = start + path.Length - "text.txt".Length;
            for (int column = start; column < nameStart; column++)
            {
                Terminal.Gui.Drawing.Attribute cell = Cell(h, row, column);
                Assert.Equal(BarColors.Text, cell.Foreground);
                Assert.Equal(BarColors.Background, cell.Background);
            }

            for (int column = nameStart; column < start + path.Length; column++)
            {
                Terminal.Gui.Drawing.Attribute cell = Cell(h, row, column);
                Assert.Equal(PickerColors.Name(BarColors.Background), cell.Foreground);
                Assert.Equal(BarColors.Background, cell.Background);
                Assert.True((cell.Style & TextStyle.Bold) != 0, $"The file name is bold at column {column}");
            }

            // The status is in the bar's text colour, and the last cell of the row is painted on the bar's background.
            int statusStart = text.IndexOf("preview", StringComparison.Ordinal);
            Assert.Equal(BarColors.Text, Cell(h, row, statusStart).Foreground);
            Assert.Equal(BarColors.Background, Cell(h, row, statusStart).Background);
            Assert.Equal(BarColors.Background, Cell(h, row, h.App.Screen.Width - 1).Background);
            yield return true;
        }
    }

    [Fact]
    public void The_header_cuts_the_directory_in_the_middle_and_keeps_the_file_name_and_the_status_when_narrow()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body, width: 60);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;

            string text = Row(h, HeaderRow(h));
            Assert.Contains("…", text, StringComparison.Ordinal);
            Assert.Contains("text.txt", text, StringComparison.Ordinal);
            Assert.Contains("preview  Top  61 lines", text, StringComparison.Ordinal);
            Assert.DoesNotContain(Path.Combine(h.Root, "text.txt"), text, StringComparison.Ordinal);
            yield return true;
        }
    }

    // The layout of the header's row, as the view draws it, without a screen.

    [Fact]
    public void Layout_shows_the_whole_path_and_the_status_when_they_fit()
    {
        PreviewHeaderLayout layout = PreviewHeader.Layout("/home/me/docs/notes.txt", "preview  Top  3 lines", 80);

        Assert.Equal("/home/me/docs/", layout.Directory);
        Assert.Equal("notes.txt", layout.Name);
        Assert.Equal("preview  Top  3 lines", layout.Status);
    }

    [Fact]
    public void Layout_cuts_the_directory_in_the_middle_and_keeps_the_name_whole()
    {
        // The row has 26 columns: the status takes 7 and its gap 2, the name 8, so the directory has 9 for "/very/long/dir/".
        PreviewHeaderLayout layout = PreviewHeader.Layout("/very/long/dir/name.txt", "preview", 26);

        Assert.Equal("/ver…dir/", layout.Directory);
        Assert.Equal("name.txt", layout.Name);
        Assert.Equal("preview", layout.Status);
    }

    [Fact]
    public void Layout_cuts_the_name_at_its_right_end_when_it_does_not_fit_alone()
    {
        PreviewHeaderLayout layout = PreviewHeader.Layout("/d/averyveryverylongname.txt", string.Empty, 12);

        Assert.Equal(string.Empty, layout.Directory);
        Assert.Equal(TextWidth.Truncate("averyveryverylongname.txt", 12), layout.Name);
        Assert.StartsWith("averyvery", layout.Name, StringComparison.Ordinal);
        Assert.True(TextWidth.Columns(layout.Name) <= 12);
    }

    [Fact]
    public void Layout_leaves_the_gap_between_the_path_and_a_wide_status()
    {
        // The status is 6 columns wide and the gap 2, so the path has 20 - 6 - 2 = 12 columns: the name 5 and the directory 5.
        PreviewHeaderLayout layout = PreviewHeader.Layout("/a/b/c.txt", "日本語", 20);

        Assert.Equal("/a/b/", layout.Directory);
        Assert.Equal("c.txt", layout.Name);
        Assert.Equal("日本語", layout.Status);
        Assert.True(TextWidth.Columns(layout.Directory + layout.Name) + 2 + TextWidth.Columns(layout.Status) <= 20);
    }

    [Fact]
    public void Layout_drops_the_path_when_no_room_is_left_after_the_status_and_the_gap()
    {
        string status = "preview  Top  3 lines";
        PreviewHeaderLayout layout = PreviewHeader.Layout("/a/b/c.txt", status, TextWidth.Columns(status) + 1);

        Assert.Equal(string.Empty, layout.Directory);
        Assert.Equal(string.Empty, layout.Name);
        Assert.Equal(status, layout.Status);
    }

    [Fact]
    public void Layout_cuts_a_status_wider_than_the_row_and_shows_no_path()
    {
        PreviewHeaderLayout layout = PreviewHeader.Layout("/a/b.txt", "0123456789abcdef", 10);

        Assert.Equal(string.Empty, layout.Directory);
        Assert.Equal(string.Empty, layout.Name);
        Assert.Equal(TextWidth.Truncate("0123456789abcdef", 10), layout.Status);
        Assert.True(TextWidth.Columns(layout.Status) <= 10);
    }

    [Fact]
    public void Layout_gives_the_whole_row_to_the_path_when_there_is_no_status()
    {
        PreviewHeaderLayout layout = PreviewHeader.Layout("/a/b/c.txt", string.Empty, 12);

        Assert.Equal("/a/b/", layout.Directory);
        Assert.Equal("c.txt", layout.Name);
        Assert.Equal(string.Empty, layout.Status);
    }

    // Point 11: F5 and Activate read the file again when it changed, and close the preview when it is gone.

    [Fact]
    public void F5_after_the_file_changed_shows_the_new_text_and_keeps_the_first_row()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;
            Press(h, Key.PageDown);
            int first = Shown(h)[0];
            Write(h.Root, "text.txt", Text(word: "changed"));

            Press(h, Key.F5);

            foreach (bool tick in UiScenario.Until(() => ScreenHas(h, "changed"), "The new text")) yield return tick;
            Assert.Equal(first, Shown(h)[0]);
        }
    }

    [Fact]
    public void Activate_after_a_change_reads_the_file_again_and_keeps_the_first_row()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;
            Press(h, Key.PageDown);
            int first = Shown(h)[0];
            Write(h.Root, "text.txt", Text(word: "changed"));

            h.Browser.Deactivate();
            h.Browser.Activate();

            foreach (bool tick in UiScenario.Until(() => ScreenHas(h, "changed"), "The new text")) yield return tick;
            Assert.Equal(first, Shown(h)[0]);
            Assert.True(h.Active.IsPreviewing);
        }
    }

    [Fact]
    public void Activate_after_the_file_was_deleted_closes_the_preview_with_a_message()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;
            File.Delete(Path.Combine(h.Root, "text.txt"));

            h.Browser.Deactivate();
            h.Browser.Activate();

            Assert.False(h.Active.IsPreviewing);
            Assert.True(h.List.Visible);
            Assert.Contains("text.txt does not exist. The preview is closed.", h.Host.Info);
        }
    }

    // Point 12: the palette lists the preview's commands, with the cursor's state.

    [Fact]
    public void The_palette_lists_the_preview_commands_with_show_or_hide_cursor_by_the_state()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;

            List<string> names = PaletteNames(h);
            Assert.Contains("Show cursor", names);
            Assert.DoesNotContain("Hide cursor", names);
            Assert.DoesNotContain("Copy", names);
            foreach (string name in new[] { "Find…", "Find next", "Find previous", "Word wrap", "Open", "Close", "Refresh", "Go to folder…" })
            {
                Assert.Contains(name, names);
            }

            Press(h, Key.Space);

            names = PaletteNames(h);
            Assert.Contains("Hide cursor", names);
            Assert.DoesNotContain("Show cursor", names);
            Assert.Contains("Copy", names);
            yield return true;
        }
    }

    [Fact]
    public void A_language_chosen_from_the_preview_menu_recolours_the_text_and_keeps_its_place_and_Refresh_keeps_it()
    {
        Scenario(root => Write(root, "text.txt", Text()), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "text.txt")) yield return tick;
            Press(h, Key.Space);
            Press(h, Key.PageDown);
            Press(h, Key.PageDown);
            Press(h, Key.CursorRight.WithShift);
            yield return true;
            int caret = h.Preview.Area.CaretOffset, top = h.Preview.Area.Viewport.Y;
            string selected = h.Preview.Area.SelectedText;
            Assert.True(top > 0);
            Assert.Null(h.Preview.Area.HighlightingDefinition);

            IReadOnlyList<PaletteCommand>? shown = null;
            h.Preview.ShowChoices = commands => shown = commands;
            BrowserView.PreviewMenuGroups(h.Preview, []).SelectMany(group => group)
                .Single(command => command.Name == SyntaxChoices.CommandName).Execute!();
            Assert.Equal("● Automatic (plain text)", shown![0].Name);
            shown.Single(command => command.Name == "  JSON").Execute!();
            yield return true;

            Assert.Equal("Json", h.Preview.Area.HighlightingDefinition?.Name);
            Assert.Equal((caret, top, selected), (h.Preview.Area.CaretOffset, h.Preview.Area.Viewport.Y, h.Preview.Area.SelectedText));
            Assert.Contains("Language of text.txt: JSON.", h.Host.Info);

            Write(h.Root, "text.txt", Text(word: "more"));
            Press(h, Key.F5);
            foreach (bool tick in UiScenario.Until(() => h.Preview.Area.Text.StartsWith("more", StringComparison.Ordinal), "The new text")) yield return tick;
            Assert.Equal("Json", h.Preview.Area.HighlightingDefinition?.Name);
        }
    }

    private static List<string> PaletteNames(Harness h)
    {
        IReadOnlyList<PaletteCommand>? shown = null;
        h.Browser.ShowPalette = commands => shown = commands;
        Press(h, CommandPalette.OpenKey);
        return (shown ?? throw new InvalidOperationException("The palette was not shown.")).Select(command => command.Name).ToList();
    }

    // The header of a link: the target, an arrow and the link.

    [Fact]
    public void Layout_of_a_link_shows_the_target_and_the_link_when_both_fit()
    {
        PreviewHeaderLayout layout = PreviewHeader.Layout("/a/target.txt", "preview", 60, "/a/link.txt");

        Assert.Equal(("/a/", "target.txt", "/a/link.txt"), (layout.Directory, layout.Name, layout.Link));
    }

    [Fact]
    public void Layout_of_a_link_cuts_the_link_first_then_leaves_it_out_and_only_then_cuts_the_target()
    {
        const string target = "/very/long/dir/target.txt";
        const string link = "/another/long/folder/alias.txt";

        // The target takes 25 columns, the arrow 3, and the status with its gap 9.
        PreviewHeaderLayout folders = PreviewHeader.Layout(target, "preview", 25 + 3 + 20 + 9, link);
        Assert.Equal((target, "alias.txt"), (folders.Directory + folders.Name, folders.Link[^9..]));
        Assert.Equal(20, TextWidth.Columns(folders.Link));
        Assert.Contains('…', folders.Link);

        PreviewHeaderLayout name = PreviewHeader.Layout(target, "preview", 25 + 3 + 8 + 9, link);
        Assert.Equal(target, name.Directory + name.Name);
        Assert.Equal(TextWidth.Truncate("alias.txt", 8), name.Link);

        PreviewHeaderLayout none = PreviewHeader.Layout(target, "preview", 25 + 3 + 7 + 9, link);
        Assert.Equal((target, string.Empty), (none.Directory + none.Name, none.Link));

        PreviewHeaderLayout cut = PreviewHeader.Layout(target, "preview", 20 + 9, link);
        Assert.Equal(PreviewHeader.Layout(target, "preview", 20 + 9), cut);
    }

    private static string Physical(Harness h, string name) => Path.Combine(PhysicalPath.Resolve(h.Root), name);

    // Counts the reads of the preview, which it makes as the preview does.
    private static Func<int> CountReads(Harness h)
    {
        int reads = 0;
        h.Preview.Read = (path, token) =>
        {
            Interlocked.Increment(ref reads);
            return PreviewText.ReadFile(path, token);
        };
        return () => Volatile.Read(ref reads);
    }

    private static void LinkTo(Harness h, string name, string target)
    {
        File.Delete(Path.Combine(h.Root, name));
        File.CreateSymbolicLink(Path.Combine(h.Root, name), target);
    }

    [Fact]
    public void The_header_of_a_link_names_the_target_and_the_link_and_an_unchanged_link_is_not_read_again()
    {
        if (OperatingSystem.IsWindows()) return;

        Scenario(root =>
        {
            Write(root, "target.txt", Text());
            File.CreateSymbolicLink(Path.Combine(root, "alias.txt"), "target.txt");
        }, Body, width: 200);

        IEnumerable<bool> Body(Harness h)
        {
            Func<int> reads = CountReads(h);
            foreach (bool tick in OpenPreview(h, "alias.txt")) yield return tick;
            Assert.Contains($"{Physical(h, "target.txt")} ← {Path.Combine(h.Root, "alias.txt")}", Row(h, HeaderRow(h)), StringComparison.Ordinal);

            h.Active.Reread();
            h.Active.Reread();

            Assert.False(h.Preview.StatusText().Contains("Reading", StringComparison.Ordinal));
            Assert.Equal(1, reads());
        }
    }

    [Fact]
    public void A_shown_link_is_read_again_when_its_target_changes_or_it_points_elsewhere_and_the_preview_closes_when_it_is_gone()
    {
        if (OperatingSystem.IsWindows()) return;

        Scenario(root =>
        {
            Write(root, "one.txt", "first\n");
            Write(root, "two.txt", "other\n");
            // The two files cannot be told apart by their length and time.
            File.SetLastWriteTimeUtc(Path.Combine(root, "two.txt"), File.GetLastWriteTimeUtc(Path.Combine(root, "one.txt")));
            File.CreateSymbolicLink(Path.Combine(root, "alias.txt"), "one.txt");
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "alias.txt")) yield return tick;

            LinkTo(h, "alias.txt", "two.txt");
            h.Active.Reread();
            foreach (bool tick in UiScenario.Until(() => ScreenHas(h, "other"), "The new target's text")) yield return tick;

            Write(h.Root, "two.txt", "changed and longer\n");
            h.Active.Reread();
            foreach (bool tick in UiScenario.Until(() => ScreenHas(h, "changed and longer"), "The changed text")) yield return tick;

            File.Delete(Path.Combine(h.Root, "alias.txt"));
            h.Active.Reread();
            Assert.False(h.Active.IsPreviewing);
            Assert.Contains("alias.txt does not exist. The preview is closed.", h.Host.Info);
        }
    }

    [Fact]
    public void A_message_replaces_the_text_when_the_target_is_gone_and_the_text_is_back_when_it_is()
    {
        if (OperatingSystem.IsWindows()) return;

        Scenario(root =>
        {
            Write(root, "target.txt", "the text\n");
            File.CreateSymbolicLink(Path.Combine(root, "alias.txt"), "target.txt");
        }, Body, width: 200);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "alias.txt")) yield return tick;

            File.Delete(Path.Combine(h.Root, "target.txt"));
            h.Active.Reread();
            string message = $"alias.txt is a broken link: {Physical(h, "target.txt")} does not exist.";
            foreach (bool tick in UiScenario.Until(() => ScreenHas(h, message), "The message")) yield return tick;
            Assert.False(ScreenHas(h, "the text"));

            Write(h.Root, "target.txt", "the text again\n");
            h.Active.Reread();
            foreach (bool tick in UiScenario.Until(() => ScreenHas(h, "the text again"), "The repaired link")) yield return tick;
            Assert.False(h.Preview.ShowsMessage);
        }
    }

    [Fact]
    public void A_message_page_wraps_without_line_numbers_or_a_position_and_its_keys_are_harmless()
    {
        if (OperatingSystem.IsWindows()) return;

        Scenario(root => File.CreateSymbolicLink(Path.Combine(root, "a-broken-link.txt"), "a-target-with-a-long-name-that-is-gone.txt"), Body, width: 40);

        IEnumerable<bool> Body(Harness h)
        {
            ReadingPreferences preferences = ReadingPreferences.For(h.App);
            if (preferences.Wrap) preferences.ToggleWrap();
            foreach (bool tick in OpenPreview(h, "a-broken-link.txt")) yield return tick;

            Assert.True(h.Preview.ShowsMessage);
            Assert.Equal("preview", h.Preview.StatusText());
            Assert.True(h.Preview.Area.WordWrap);
            string hints = string.Concat(FilePreview.PaneHintItems(cursor: false, message: true).Select(hint => hint.Text));
            Assert.Equal("Space Cursor^F Find", hints);
            Assert.StartsWith("a-broken-link.txt is a broken", Row(h, 2), StringComparison.Ordinal);
            h.App.LayoutAndDraw();
            Assert.True(h.Preview.Area.Viewport.Width == h.Preview.Viewport.Width, "No gutter takes a column");

            foreach (Key key in new[] { Key.CursorDown, Key.PageDown, Key.End, Key.Delete, Key.G.WithCtrl, (Key)'x', Key.Space, Key.CursorDown, Key.Space })
            {
                Press(h, key);
                Assert.True(h.Active.IsPreviewing, key.ToString());
            }

            Press(h, Key.W.WithAlt);
            Assert.False(preferences.Wrap);
            Assert.True(h.Preview.Area.WordWrap);
            Press(h, Key.F5);
            foreach (bool tick in UiScenario.Until(() => h.Preview.ShowsMessage && h.Preview.StatusText() == "preview", "The message again")) yield return tick;

            Press(h, Key.CursorLeft);
            Assert.False(h.Active.IsPreviewing);
            foreach (bool tick in OpenPreview(h, "a-broken-link.txt")) yield return tick;
            Press(h, Key.Esc);
            Assert.False(h.Active.IsPreviewing);
            foreach (bool tick in OpenPreview(h, "a-broken-link.txt")) yield return tick;
            Press(h, Key.Enter);
            Assert.Equal([Path.Combine(h.Root, "a-broken-link.txt")], h.Host.Opened);
        }
    }

    // An XML text on one line, long enough to need several pages as it is and formatted.
    private static string Items(int count) =>
        "<r>" + string.Concat(Enumerable.Range(0, count).Select(i => $"<item n=\"{i:0000}\"/>")) + "</r>";

    private const string Needles = "[{\"k\":\"alpha\"},{\"k\":\"needle\"}]";

    private static IEnumerable<bool> UntilFormatted(Harness h) =>
        UiScenario.Until(() => h.Preview.StatusText().Contains("formatted", StringComparison.Ordinal), "The formatted text");

    // The number of the first item of the XML that is whole on the screen.
    private static int TopItem(Harness h)
    {
        h.App.LayoutAndDraw();
        return int.Parse(Regex.Match(string.Join("\n", Screen(h)), @"n=""(\d{4})""").Groups[1].Value);
    }

    [Fact]
    public void Formatted_keeps_the_text_at_the_top_row_there_and_back()
    {
        Scenario(root => Write(root, "one.xml", Items(200)), Body, height: 14);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "one.xml")) yield return tick;
            string original = h.Preview.Area.Text;
            Press(h, Key.PageDown);
            yield return true;
            int top = h.Preview.Area.Viewport.Y;
            Assert.True(top > 0);
            int first = TopItem(h);

            Press(h, Key.F.WithAlt.WithShift);
            foreach (bool tick in UntilFormatted(h)) yield return tick;
            yield return true;

            Assert.StartsWith("<r>\n  <item n=\"0000\"/>\n", h.Preview.Area.Text);
            // The top row as it is can begin inside an item, which is then the top one of the formatted text.
            Assert.InRange(TopItem(h), first - 1, first);
            Assert.Contains("202 lines", h.Preview.StatusText());

            Press(h, Key.F.WithAlt.WithShift);
            yield return true;

            Assert.Equal(original, h.Preview.Area.Text);
            Assert.DoesNotContain("formatted", h.Preview.StatusText());
            Assert.Equal(top, h.Preview.Area.Viewport.Y);
        }
    }

    [Fact]
    public void Formatted_keeps_the_caret_on_its_character_and_copies_the_text_shown()
    {
        var written = new List<string>();
        Scenario(root => Write(root, "a.json", Needles), Body, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "a.json")) yield return tick;
            h.Preview.WriteRaw = written.Add;
            Press(h, Key.Space);
            int at = Needles.IndexOf("needle", StringComparison.Ordinal);
            h.Preview.Area.CaretOffset = at;

            Press(h, Key.F.WithAlt.WithShift);
            foreach (bool tick in UntilFormatted(h)) yield return tick;

            Assert.StartsWith("needle", h.Preview.Area.Text[h.Preview.Area.CaretOffset..]);
            h.Preview.Area.SelectRange(0, h.Preview.Area.Text.IndexOf("\"alpha\"", StringComparison.Ordinal));
            Press(h, Key.C.WithCtrl);
            Assert.Equal(Osc52.Build("[\n  {\n    \"k\": "), Assert.Single(written));

            h.Preview.Area.CaretOffset = h.Preview.Area.Text.IndexOf("needle", StringComparison.Ordinal);
            Press(h, Key.F.WithAlt.WithShift);
            Assert.Equal(Needles, h.Preview.Area.Text);
            Assert.Equal(at, h.Preview.Area.CaretOffset);
        }
    }

    [Fact]
    public void Formatted_stays_on_for_the_next_files_and_leaves_other_kinds_as_they_are()
    {
        Scenario(root =>
        {
            Write(root, "a.json", "[1]");
            Write(root, "b.xml", "<a><b/></a>");
            Write(root, "c.txt", "{plain}");
        }, Body, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "a.json")) yield return tick;
            Press(h, Key.F.WithAlt.WithShift);
            foreach (bool tick in UntilFormatted(h)) yield return tick;
            Press(h, Key.CursorLeft);

            foreach (bool tick in OpenPreview(h, "b.xml")) yield return tick;
            Assert.Equal("<a>\n  <b/>\n</a>", h.Preview.Area.Text);
            Assert.Contains("formatted", h.Preview.StatusText());
            Press(h, Key.CursorLeft);

            foreach (bool tick in OpenPreview(h, "c.txt")) yield return tick;
            Assert.Equal("{plain}", h.Preview.Area.Text);
            Assert.Null(h.Preview.FormatCommandName);
            Assert.Empty(h.Host.Info);
            Press(h, Key.F.WithAlt.WithShift);
            Assert.Equal("Formatted is for XML and JSON.", Assert.Single(h.Host.Info));
            Assert.False(h.Active.ContentFind.Visible);
            Press(h, Key.CursorLeft);

            foreach (bool tick in OpenPreview(h, "a.json")) yield return tick;
            Assert.Equal("[\n  1\n]", h.Preview.Area.Text);
        }
    }

    [Fact]
    public void Formatted_follows_the_language_chosen_for_the_file()
    {
        Scenario(root => Write(root, "data.odd", "[1]"), Body, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "data.odd")) yield return tick;
            Assert.Null(h.Preview.FormatCommandName);
            IReadOnlyList<PaletteCommand>? shown = null;
            h.Preview.ShowChoices = commands => shown = commands;
            h.Preview.ChooseLanguage();
            shown!.Single(command => command.Name == "  JSON").Execute!();
            Assert.Equal("Formatted", h.Preview.FormatCommandName);
            Assert.Contains("^F Find  Alt+⇧F Formatted", Row(h, h.App.Screen.Height - 1), StringComparison.Ordinal);

            Press(h, Key.F.WithAlt.WithShift);
            foreach (bool tick in UntilFormatted(h)) yield return tick;
            Assert.Equal("Original text", h.Preview.FormatCommandName);
            Assert.Contains("^F Find  Alt+⇧F Original text", Row(h, h.App.Screen.Height - 1), StringComparison.Ordinal);
            Assert.Equal("[\n  1\n]", h.Preview.Area.Text);

            h.Preview.ChooseLanguage();
            shown!.Single(command => command.Name.TrimStart().StartsWith("Automatic", StringComparison.Ordinal)).Execute!();
            Assert.Equal("[1]", h.Preview.Area.Text);
            Assert.DoesNotContain("formatted", h.Preview.StatusText());
            Assert.DoesNotContain("Alt+⇧F", Row(h, h.App.Screen.Height - 1), StringComparison.Ordinal);

            h.Preview.ChooseLanguage();
            shown!.Single(command => command.Name == "  JSON").Execute!();
            foreach (bool tick in UntilFormatted(h)) yield return tick;
            Assert.Equal("[\n  1\n]", h.Preview.Area.Text);
        }
    }

    [Fact]
    public void Formatted_colours_a_file_whose_one_line_is_too_long_to_be_coloured()
    {
        Scenario(root => Write(root, "one.xml", Items(2000)), Body, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "one.xml")) yield return tick;
            Assert.Null(h.Preview.Area.HighlightingDefinition);

            Press(h, Key.F.WithAlt.WithShift);
            foreach (bool tick in UntilFormatted(h)) yield return tick;

            Assert.Equal("XML", h.Preview.Area.HighlightingDefinition?.Name);
        }
    }

    [Fact]
    public void Formatted_shows_a_file_that_cannot_be_formatted_as_it_is_and_says_why_once()
    {
        int reads = 0;
        Scenario(root => Write(root, "bad.xml", "<a>\n<b></a>"), Body, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            h.Preview.Read = (path, cancellation) =>
            {
                Interlocked.Increment(ref reads);
                return PreviewText.ReadFile(path, cancellation);
            };
            foreach (bool tick in OpenPreview(h, "bad.xml")) yield return tick;

            Press(h, Key.F.WithAlt.WithShift);
            foreach (bool tick in UiScenario.Until(() => h.Host.Info.Count == 1, "The notice")) yield return tick;

            Assert.Equal("Not formatted: the end tag </a> does not match <b> (line 2, column 4).", h.Host.Info[0]);
            Assert.Equal("<a>\n<b></a>", h.Preview.Area.Text);
            Assert.DoesNotContain("formatted", h.Preview.StatusText());

            Press(h, Key.F5);
            foreach (bool tick in UiScenario.Until(() => reads == 2 && h.Preview.StatusText() != "Reading…", "The reload")) yield return tick;
            yield return true;
            Assert.Single(h.Host.Info);

            Write(h.Root, "bad.xml", "<a>\n<b/></a>");
            Press(h, Key.F5);
            foreach (bool tick in UntilFormatted(h)) yield return tick;
            Assert.Equal("<a>\n  <b/>\n</a>", h.Preview.Area.Text);
            Assert.Single(h.Host.Info);
        }
    }

    [Fact]
    public void Formatted_text_is_where_go_to_line_goes_and_a_found_match_opens_at_the_files_place()
    {
        Scenario(root => Write(root, "a.json", Needles), Body, height: 24, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "a.json")) yield return tick;
            Press(h, Key.F.WithAlt.WithShift);
            foreach (bool tick in UntilFormatted(h)) yield return tick;

            Press(h, Key.G.WithCtrl);
            yield return true;
            Type(h, "3");
            Press(h, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => DialogScope.Of(h.Preview)!.TopDialog == null, "Go to line closed")) yield return tick;
            Assert.Contains("3:1", h.Preview.StatusText());

            Press(h, Key.F.WithCtrl);
            Type(h, "needle");
            Assert.Equal("needle", h.Preview.Area.SelectedText);

            // Toggling from the find's field keeps the find and its match.
            Press(h, Key.F.WithAlt.WithShift);
            Assert.True(h.Preview.FindOpen);
            Assert.Equal(Needles, h.Preview.Area.Text);
            Assert.Equal("needle", h.Preview.Area.SelectedText);
            Press(h, Key.F.WithAlt.WithShift);
            foreach (bool tick in UntilFormatted(h)) yield return tick;
            Assert.True(h.Preview.FindOpen);
            Assert.Equal("needle", h.Preview.Area.SelectedText);

            h.Preview.HandleKey(Key.Enter);

            var opened = Assert.Single(h.Host.OpenedAt);
            Assert.Equal((1, Needles.IndexOf("needle", StringComparison.Ordinal)), (opened.Line, opened.Column));
        }
    }

    [Fact]
    public void Formatted_preview_at_a_match_of_the_file_selects_it_at_its_formatted_place()
    {
        Scenario(root => Write(root, "a.json", Needles), Body, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in OpenPreview(h, "a.json")) yield return tick;
            Press(h, Key.F.WithAlt.WithShift);
            foreach (bool tick in UntilFormatted(h)) yield return tick;
            Press(h, Key.CursorLeft);

            string path = Path.Combine(h.Root, "a.json");
            h.Preview.BeginAt(path, new SearchQuery("needle", false, false, false), 1, Needles.IndexOf("needle", StringComparison.Ordinal));
            foreach (bool tick in UiScenario.Until(() => h.Preview.IsShown, "The preview at the match")) yield return tick;

            Assert.Contains("formatted", h.Preview.StatusText());
            Assert.Equal("needle", h.Preview.Area.SelectedText);
            Assert.Equal(h.Preview.Area.Text.IndexOf("needle", StringComparison.Ordinal), h.Preview.Area.SelectionStart);
        }
    }

    [Fact]
    public void Formatted_is_in_the_previews_menu_after_word_wrap_for_xml_and_json_only()
    {
        Scenario(root =>
        {
            Write(root, "a.json", "[1]");
            Write(root, "c.txt", "x");
        }, Body, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            string[] Names() => BrowserView.PreviewMenuGroups(h.Preview, []).SelectMany(group => group).Select(command => command.Name).ToArray();

            foreach (bool tick in OpenPreview(h, "a.json")) yield return tick;
            string[] names = Names();
            Assert.Equal("Formatted", names[Array.IndexOf(names, "Word wrap") + 1]);
            Press(h, Key.CursorLeft);

            foreach (bool tick in OpenPreview(h, "c.txt")) yield return tick;
            Assert.DoesNotContain("Formatted", Names());
        }
    }

    [Fact]
    public void A_path_that_is_not_a_link_and_cannot_be_previewed_keeps_the_listing()
    {
        Scenario(root => File.WriteAllBytes(Path.Combine(root, "data.bin"), [0x41, 0x00, 0x42]), Body);

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "data.bin");
            Press(h, Key.CursorRight);
            foreach (bool tick in UiScenario.Until(() => h.Host.Info.Count == 1, "The notice")) yield return tick;
            Assert.False(h.Active.IsPreviewing);
            Assert.True(h.List.Visible);
        }
    }
}
