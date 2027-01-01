using System.Text.Json.Nodes;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Termex;

namespace Termex.Tests;

/// <summary>The browser tab in the real workspace: tabs, switching, closing, the menus, and the commands the browser runs on real folders.</summary>
public sealed partial class WorkspaceBrowserTests
{
    private sealed class Factory : IEditorFactory
    {
        public string Id => "test";
        public string Name => "Test";
        public bool Matches(string path) => true;
        public List<Session> Opened { get; } = [];
        public List<FileCreation> Creations { get; } = [];
        public IEditorSession Open(IEditorHost host, string path, FileCreation creation)
        {
            var session = new Session(path);
            Opened.Add(session);
            Creations.Add(creation);
            return session;
        }
    }

    private sealed class Session(string path) : IEditorSession, IEditorNavigation
    {
        public View View { get; } = new TextField();
        public string Path => path;
        public bool IsDirty { get; set; }
        public bool IsBusy { get; set; }
        public long Revision { get; set; }
        public string? LossWarning => null;
        public event Action? Changed;
        public Action<bool>? PendingSave;
        public bool Disposed;
        public string Position = "initial";
        public bool PrepareToLeave() => true;
        public void Activate() { }
        public void Deactivate() { }
        public void Save(Action<bool> completed) => PendingSave = completed;
        public void Dispose() { Disposed = true; View.Dispose(); }
        public Action CapturePosition() { string value = Position; return () => Position = value; }
        public void GoToFragment(string fragment) => Position = fragment;
        public void Notify() => Changed?.Invoke();
    }

    // An editor with an identity and a rule for the files it matches, which records the sessions it opened.
    private sealed class Editor(string id, string name, Func<string, bool> matches) : IEditorFactory
    {
        public string Id => id;
        public string Name => name;
        public bool Matches(string path) => matches(path);
        public List<Session> Opened { get; } = [];
        public IEditorSession Open(IEditorHost host, string path, FileCreation creation)
        {
            var session = new Session(path);
            Opened.Add(session);
            return session;
        }
    }

    private sealed class Context
    {
        public required IApplication App { get; init; }
        public required Workspace Workspace { get; init; }
        public required Factory Factory { get; init; }
        public required string Root { get; init; }
        public List<string> Errors { get; } = [];
        public List<string> Written { get; } = [];
        public BrowserView Browser => Workspace.Browsers[0];
        public TabBar Bar => Descendants(Workspace).OfType<TabBar>().Single();

        private static IEnumerable<View> Descendants(View view) =>
            view.SubViews.SelectMany(child => new[] { child }.Concat(Descendants(child)));
    }

    // The folder is called docs, so the tab label is short enough to show whole on an 80 column screen.
    private static string NewFolder(out string parent)
    {
        parent = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-wb-{Guid.NewGuid():N}");
        string root = System.IO.Path.Combine(parent, "docs");
        Directory.CreateDirectory(root);
        return root;
    }

    private static void Touch(string path) => File.WriteAllText(path, "text\n");

    private static string Row(IApplication app, int row) => UiScenario.Row(app, row);

    // Runs the body once on the UI loop, after the workspace started, and rethrows what it threw. The body may open modal menus, which the test
    // answers from its own timers (see CapturePalette).
    private static void Run(
        Action<string> setup,
        Action<Context> body,
        int width = 80,
        int height = 20,
        IEditorFactory[]? editors = null,
        RecentFiles? recent = null)
    {
        using var homeTrash = new TestHomeTrash();
        string root = NewFolder(out string parent);
        try
        {
            setup(root);
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(width, height);
            var factory = new Factory();
            IEditorFactory[] factories = editors ?? [factory];
            using var workspace = new Workspace(app, factories, root, recent);
            var context = new Context { App = app, Workspace = workspace, Factory = factory, Root = root };
            workspace.ReportError = context.Errors.Add;
            workspace.WriteRaw = context.Written.Add;
            Exception? error = null;
            app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
            {
                try { body(context); }
                catch (Exception ex) { error = ex; }
                finally { app.RequestStop(workspace); }
                return false;
            });
            app.Run(workspace);
            if (error is not null) throw error;
        }
        finally { Directory.Delete(parent, true); }
    }

    // Answers the palette that opens while the body runs: reads its rows, then cancels it. The rows are returned after the body has run the key.
    private static List<string> CapturePalette(IApplication app, Action open)
    {
        var rows = new List<string>();
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is not CommandPaletteDialog) return true;
            rows.AddRange(Enumerable.Range(0, app.Screen.Height).Select(r => Row(app, r)));
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            return false;
        });
        open();
        return rows;
    }

    [Fact]
    public void The_browser_is_the_first_tab_and_it_is_always_there_labelled_with_its_folder()
    {
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            Assert.Null(c.Workspace.Active);
            c.Workspace.Browse();
            Assert.True(c.Browser.Visible);
            const string label = "docs/";
            Assert.Contains(label, Row(c.App, 0));
            Assert.Equal(c.Root, c.Browser.Folder);

            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));
            c.App.LayoutAndDraw();
            string bar = Row(c.App, 0);
            Assert.True(bar.IndexOf(label, StringComparison.Ordinal) < bar.IndexOf("a.txt", StringComparison.Ordinal));
            Assert.False(c.Browser.Visible);
            Assert.Same(c.Factory.Opened[0], c.Workspace.Active);
        });
    }

    [Fact]
    public void The_tab_label_is_the_folder_name_with_a_separator_and_a_root_is_shown_as_itself()
    {
        string sep = System.IO.Path.DirectorySeparatorChar.ToString();
        Assert.Equal("docs" + sep, Workspace.BrowserLabel(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "docs")));
        Assert.Equal(System.IO.Path.GetPathRoot(System.IO.Path.GetTempPath()), Workspace.BrowserLabel(System.IO.Path.GetPathRoot(System.IO.Path.GetTempPath())!));
    }

    [Fact]
    public void Temporary_browser_unwinds_marks_then_Esc_dismisses_it_and_restores_document_focus()
    {
        RunSteps(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, Steps);
        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));
            c.App.Keyboard.RaiseKeyDownEvent(Key.O.WithCtrl);
            BrowserView browser = Assert.IsType<BrowserView>(c.Workspace.TemporaryBrowser);
            foreach (bool tick in UiScenario.Until(() => !browser.List.IsLoading && browser.List.Current?.Name == "a.txt", "The current file")) yield return tick;
            Assert.Same(c.Factory.Opened[0], c.Workspace.Active);
            c.App.Keyboard.RaiseKeyDownEvent(Key.Space);
            Assert.Equal(1, browser.List.MarkedCount);
            c.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            Assert.Equal(0, browser.List.MarkedCount);
            Assert.Same(browser, c.Workspace.TemporaryBrowser);
            c.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            Assert.Null(c.Workspace.TemporaryBrowser);
            Assert.True(c.Factory.Opened[0].View.HasFocus);
        }
    }

    [Fact]
    public void F6_and_click_move_focus_between_document_and_temporary_browser_and_drag_resizes_it()
    {
        RunSteps(root => Touch(System.IO.Path.Combine(root, "a.txt")), Steps);
        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));
            Session document = c.Factory.Opened.Single();
            c.App.Keyboard.RaiseKeyDownEvent(Key.O.WithCtrl);
            BrowserView browser = Assert.IsType<BrowserView>(c.Workspace.TemporaryBrowser);
            foreach (bool tick in UiScenario.Until(() => !browser.List.IsLoading, "The browser")) yield return tick;
            c.App.LayoutAndDraw();
            Assert.True(browser.HasFocus);
            c.App.Keyboard.RaiseKeyDownEvent(Key.F6);
            Assert.True(document.View.HasFocus);
            c.App.Keyboard.RaiseKeyDownEvent(Key.F6);
            Assert.True(browser.HasFocus);
            var documentPoint = document.View.ViewportToScreen(new System.Drawing.Point(1, 0));
            c.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = documentPoint });
            Assert.True(document.View.HasFocus);
            var browserPoint = browser.List.ViewportToScreen(new System.Drawing.Point(1, 0));
            c.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = browserPoint });
            Assert.True(browser.HasFocus);
            int height = browser.Frame.Height;
            var rule = c.Workspace.ViewportToScreen(new System.Drawing.Point(2, browser.Frame.Bottom));
            c.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonPressed, ScreenPosition = rule });
            c.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonPressed | MouseFlags.PositionReport, ScreenPosition = new(rule.X, rule.Y + 2) });
            c.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonReleased, ScreenPosition = new(rule.X, rule.Y + 2) });
            c.App.LayoutAndDraw();
            Assert.Equal(height + 2, browser.Frame.Height);
        }
    }

    [Fact]
    public void Temporary_browser_hints_focus_the_browser_before_dispatching_their_keys()
    {
        RunSteps(root => Touch(System.IO.Path.Combine(root, "a.txt")), Steps);
        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));
            Session document = c.Factory.Opened.Single();
            c.App.Keyboard.RaiseKeyDownEvent(Key.O.WithCtrl);
            BrowserView browser = Assert.IsType<BrowserView>(c.Workspace.TemporaryBrowser);
            foreach (bool tick in UiScenario.Until(() => !browser.List.IsLoading, "The browser")) yield return tick;
            c.App.LayoutAndDraw();
            c.App.Keyboard.RaiseKeyDownEvent(Key.F6);
            Assert.True(document.View.HasFocus);
            var origin = browser.Hints.ViewportToScreen(System.Drawing.Point.Empty);
            c.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = origin });
            Assert.True(document.View.HasFocus);
            c.App.LayoutAndDraw();
            string hints = Row(c.App, origin.Y);
            int move = hints.IndexOf("^T Move to tab", StringComparison.Ordinal);
            Assert.True(move >= 0);
            c.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new(move, origin.Y) });
            Assert.Null(c.Workspace.TemporaryBrowser);
            Assert.Contains(browser, c.Workspace.Browsers);
        }
    }

    [Fact]
    public void Escape_with_no_document_keeps_termex_running()
    {
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            c.Workspace.Browse();
            c.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            c.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            Assert.Same(c.Workspace, c.App.TopRunnableView);
            Assert.True(c.Browser.Visible);
        });
    }

    [Fact]
    public void Cycling_wraps_through_the_browser_and_the_documents()
    {
        Run(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, c =>
        {
            c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt"));
            c.Workspace.Open(System.IO.Path.Combine(c.Root, "b.txt"));
            var docs = c.Factory.Opened;
            Assert.Same(docs[1], c.Workspace.Active);
            c.App.Keyboard.RaiseKeyDownEvent(Key.PageDown.WithCtrl);
            Assert.True(c.Browser.Visible);
            c.App.Keyboard.RaiseKeyDownEvent(Key.PageDown.WithCtrl);
            Assert.Same(docs[0], c.Workspace.Active);
            c.App.Keyboard.RaiseKeyDownEvent(Key.PageDown.WithCtrl);
            Assert.Same(docs[1], c.Workspace.Active);
            c.App.Keyboard.RaiseKeyDownEvent(Key.PageUp.WithCtrl);
            Assert.Same(docs[0], c.Workspace.Active);
            c.App.Keyboard.RaiseKeyDownEvent(Key.PageUp.WithCtrl);
            Assert.True(c.Browser.Visible);
            c.App.Keyboard.RaiseKeyDownEvent(Key.PageUp.WithCtrl);
            Assert.Same(docs[1], c.Workspace.Active);
        });
    }

    [Fact]
    public void Closing_the_active_document_selects_a_neighbour_and_closing_the_last_selects_the_browser()
    {
        Run(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, c =>
        {
            c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt"));
            c.Workspace.Open(System.IO.Path.Combine(c.Root, "b.txt"));
            c.Workspace.Close(c.Factory.Opened[1]);
            Assert.Same(c.Factory.Opened[0], c.Workspace.Active);
            c.Workspace.Close(c.Factory.Opened[0]);
            Assert.Null(c.Workspace.Active);
            Assert.True(c.Browser.Visible);
            Assert.Empty(c.Workspace.Sessions);
        });
    }

    [Fact]
    public void Closing_while_the_browser_is_shown_leaves_it_shown()
    {
        Run(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, c =>
        {
            c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt"));
            c.Workspace.Open(System.IO.Path.Combine(c.Root, "b.txt"));
            c.Workspace.Browse();
            c.Workspace.Close(c.Factory.Opened[0]);
            Assert.Null(c.Workspace.Active);
            Assert.True(c.Browser.Visible);
            Assert.Single(c.Workspace.Sessions);
        });
    }

    [Fact]
    public void Ctrl_Q_quits_with_the_browser_shown_and_disposes_the_documents()
    {
        Context? seen = null;
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            seen = c;
            c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt"));
            c.Workspace.Browse();
            c.App.Keyboard.RaiseKeyDownEvent(Key.Q.WithCtrl);
            Assert.True(c.Factory.Opened.TrueForAll(s => s.Disposed));
        });
        Assert.NotNull(seen);
    }

    [Fact]
    public void Ctrl_S_and_Ctrl_F4_do_nothing_on_the_browser()
    {
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt"));
            c.Factory.Opened[0].IsDirty = true;
            c.Workspace.Browse();
            c.App.Keyboard.RaiseKeyDownEvent(Key.S.WithCtrl);
            Assert.Null(c.Factory.Opened[0].PendingSave);
            c.App.Keyboard.RaiseKeyDownEvent(Key.F4.WithCtrl);
            Assert.Single(c.Workspace.Sessions);
            Assert.False(c.Factory.Opened[0].Disposed);
            Assert.True(c.Browser.Visible);
        });
    }

    [Fact]
    public void A_hidden_dirty_document_is_not_saved_or_closed_while_the_browser_shows_and_a_close_keeps_it()
    {
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt"));
            c.Factory.Opened[0].IsDirty = true;
            c.Factory.Opened[0].Revision = 3;
            c.Workspace.Browse();
            c.App.Keyboard.RaiseKeyDownEvent(Key.S.WithCtrl);
            c.App.Keyboard.RaiseKeyDownEvent(Key.F4.WithCtrl);
            Assert.Null(c.Factory.Opened[0].PendingSave);
            Assert.True(c.Factory.Opened[0].IsDirty);
            Assert.Equal(3, c.Factory.Opened[0].Revision);
        });
    }

    [Fact]
    public void Open_without_select_shows_nothing_and_keeps_the_browser_hidden()
    {
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt"), select: false));
            Assert.Null(c.Workspace.Active);
            Assert.False(c.Browser.Visible);
            Assert.False(c.Factory.Opened[0].View.Visible);
            Assert.Single(c.Workspace.Sessions);
        });
    }

    [Fact]
    public void A_new_folder_and_a_delete_run_on_the_real_folder_and_refresh_the_browser()
    {
        RunSteps(root =>
        {
            Touch(System.IO.Path.Combine(root, "c.txt"));
            Touch(System.IO.Path.Combine(root, "d.txt"));
        }, c => Steps(c));

        // The delete is a job: the file is gone once it has ended, and the listing is read again then.
        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            c.Browser.AskPath = (_, _, _, _, done) => done(new BrowserPathDialog.Answer("made", 1));
            c.App.Keyboard.RaiseKeyDownEvent(Key.N.WithCtrl.WithShift);
            Assert.True(Directory.Exists(System.IO.Path.Combine(c.Root, "made")));
            Assert.Equal("made", c.Browser.List.Current?.Name);

            c.Browser.Choose = (_, _, choices, chosen) => chosen(DeleteChoice.Permanently(choices));
            c.App.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            c.App.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            Assert.Equal("d.txt", c.Browser.List.Current?.Name);
            c.App.Keyboard.RaiseKeyDownEvent(Key.Delete);
            foreach (bool tick in UiScenario.Until(() => !File.Exists(System.IO.Path.Combine(c.Root, "d.txt")), "The deletion")) yield return tick;
            foreach (bool tick in UiScenario.Until(() => !c.Browser.List.Entries.Any(entry => entry.Name == "d.txt"), "The listing")) yield return tick;
            Assert.DoesNotContain("d.txt", c.Browser.List.Entries.Select(entry => entry.Name));
        }
    }

    [Fact]
    public void A_new_file_named_in_the_browser_is_created_and_selected()
    {
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            c.Workspace.Browse();
            c.Browser.AskPath = (_, _, _, _, done) => done(new BrowserPathDialog.Answer("note.txt", 0));
            c.App.Keyboard.RaiseKeyDownEvent(Key.N.WithCtrl);
            Assert.Empty(c.Factory.Creations);
            Assert.True(File.Exists(System.IO.Path.Combine(c.Root, "note.txt")));
            Assert.Equal("note.txt", c.Browser.List.Current?.Name);
        });
    }

    [Fact]
    public void Renaming_an_open_document_is_refused_with_its_message()
    {
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt"));
            c.Workspace.Browse();
            bool asked = false;
            c.Browser.AskName = (_, _, done) => { asked = true; done("b.txt"); };
            c.App.Keyboard.RaiseKeyDownEvent(Key.F2);
            Assert.False(asked);
            Assert.Single(c.Errors);
            Assert.Contains("is open", c.Errors[0]);
            Assert.True(File.Exists(System.IO.Path.Combine(c.Root, "a.txt")));
        });
    }

    [Fact]
    public void The_tab_menu_of_the_browser_offers_copy_refresh_and_close_all_when_documents_are_open()
    {
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            c.Workspace.Browse();
            c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt"));
            c.Workspace.Browse();
            var bar = c.Bar;
            var click = bar.ViewportToScreen(new System.Drawing.Point(2, 0));
            List<string> rows = CapturePalette(c.App, () =>
                c.App.Mouse.RaiseMouseEvent(new Terminal.Gui.Input.Mouse { Flags = Terminal.Gui.Input.MouseFlags.RightButtonClicked, ScreenPosition = click }));
            string text = string.Join("\n", rows);
            Assert.Contains("Copy ", text);
            Assert.Contains("Refresh", text);
            Assert.Contains("Close all", text);

            // Close others from a browser closes the documents as well, so it is offered while a document is open.
            Assert.Contains("Close others", text);
            Assert.Null(c.Workspace.Active);
            Assert.True(c.Browser.Visible);
        });
    }

    [Fact]
    public void The_menu_lists_the_browser_first_and_leaves_out_the_document_items_while_it_is_shown()
    {
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            c.Workspace.Browse();
            List<string> rows = CapturePalette(c.App, () => c.App.Keyboard.RaiseKeyDownEvent(Key.T.WithAlt));
            string text = string.Join("\n", rows);
            Assert.Contains("● ", text);
            Assert.Contains("docs", text);
            Assert.Contains("^O", text);
            Assert.DoesNotContain("Save", text);
            Assert.DoesNotContain("Copy file path", text);
            Assert.DoesNotContain("Reveal active file", text);
            Assert.DoesNotContain("Browse", text);
            Assert.DoesNotContain("Close all", text);
        });
    }

    [Fact]
    public void The_menu_of_a_document_has_the_document_items_and_the_browser_first()
    {
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt"));
            List<string> rows = CapturePalette(c.App, () => c.App.Keyboard.RaiseKeyDownEvent(Key.T.WithAlt));
            string text = string.Join("\n", rows);
            Assert.Contains("docs", text);
            Assert.Contains("Save", text);
            Assert.Contains("Copy file path", text);
            Assert.Contains("Open file", text);
            Assert.DoesNotContain("Reveal active file", text);
            Assert.Contains("Find and recent files", text);
            Assert.Contains("Close others", text);
            Assert.Contains("Close all", text);
        });
    }

    [Fact]
    public void The_menu_lists_the_recent_files_with_no_key()
    {
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            c.Workspace.Browse();
            List<string> rows = CapturePalette(c.App, () => c.App.Keyboard.RaiseKeyDownEvent(Key.T.WithAlt));
            string recent = Assert.Single(rows, row => row.Contains("Find and recent files", StringComparison.Ordinal));
            Assert.DoesNotContain("^P", recent);
        });
    }

    [Fact]
    public void Find_and_recent_files_shows_them_in_the_browser_when_the_browser_is_shown()
    {
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            c.Workspace.Browse();
            ShowRecent(c.App);

            Assert.True(c.Browser.Active.IsNameFind);

            // The focus goes to the find's field, as Ctrl+F does, so that the recent files can be filtered at once.
            Assert.True(c.Browser.Active.FindField.HasFocus);
        });
    }

    [Fact]
    public void Renaming_a_recent_file_in_the_browser_gives_the_recent_list_the_new_path()
    {
        string store = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-recent-{Guid.NewGuid():N}.json");
        try
        {
            RecentFiles recent = RecentFiles.Load(store);
            string old = null!;
            RunSteps(root => { old = System.IO.Path.Combine(root, "a.txt"); Touch(old); }, Steps, recent: recent);

            IEnumerable<bool> Steps(Context c)
            {
                recent.Add(old);
                c.Workspace.Browse();
                c.Browser.AskName = (_, _, done) => done("renamed.txt");
                c.App.Keyboard.RaiseKeyDownEvent(Key.F2);
                yield return true;

                string renamed = System.IO.Path.Combine(c.Root, "renamed.txt");
                Assert.True(File.Exists(renamed));
                Assert.Contains(renamed, recent.Files);
                Assert.DoesNotContain(old, recent.Files);
                Assert.Contains(renamed, RecentFiles.Load(store).Files);
            }
        }
        finally
        {
            if (File.Exists(store)) File.Delete(store);
        }
    }

    [Fact]
    public void A_permanent_delete_job_removes_the_recent_file_from_the_recent_list_once_the_job_ends()
    {
        string store = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-recent-{Guid.NewGuid():N}.json");
        try
        {
            RecentFiles recent = RecentFiles.Load(store);
            string file = null!;
            RunSteps(root => { file = System.IO.Path.Combine(root, "a.txt"); Touch(file); }, Steps, recent: recent);

            IEnumerable<bool> Steps(Context c)
            {
                recent.Add(file);
                c.Workspace.Browse();
                c.Browser.Choose = (_, _, choices, chosen) => chosen(DeleteChoice.Permanently(choices));
                c.App.Keyboard.RaiseKeyDownEvent(Key.Delete);
                foreach (bool tick in UiScenario.Until(() => !recent.Files.Contains(file), "The recent list follows the job")) yield return tick;

                Assert.False(File.Exists(file));
                Assert.Empty(recent.Files);
                Assert.Empty(RecentFiles.Load(store).Files);
            }
        }
        finally
        {
            if (File.Exists(store)) File.Delete(store);
        }
    }

    [Fact]
    public void A_trash_job_removes_the_recent_file_from_the_recent_list_once_the_job_ends()
    {
        string store = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-recent-{Guid.NewGuid():N}.json");
        try
        {
            RecentFiles recent = RecentFiles.Load(store);
            string file = null!;
            RunSteps(root => { file = System.IO.Path.Combine(root, "a.txt"); Touch(file); }, Steps, recent: recent);

            IEnumerable<bool> Steps(Context c)
            {
                recent.Add(file);
                c.Workspace.Browse();
                c.Browser.Choose = (_, _, _, chosen) => chosen(0);
                c.App.Keyboard.RaiseKeyDownEvent(Key.Delete);
                foreach (bool tick in UiScenario.Until(() => !recent.Files.Contains(file), "The recent list follows the trash")) yield return tick;

                Assert.False(File.Exists(file));
                Assert.Empty(RecentFiles.Load(store).Files);
            }
        }
        finally
        {
            if (File.Exists(store)) File.Delete(store);
        }
    }

    [Fact]
    public void Enter_on_a_folder_in_the_recent_files_shows_that_folder_in_the_browser()
    {
        string store = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-recent-{Guid.NewGuid():N}.json");
        try
        {
            Run(root =>
            {
                Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
                foreach (string name in new[] { "x.txt", "y.txt", "z.txt" }) Touch(System.IO.Path.Combine(root, "sub", name));
            }, c =>
            {
                // The three files are in sub, which is a folder row of its own. The cursor starts on the most recent file, and Up goes to the folder.
                foreach (string name in new[] { "x.txt", "y.txt", "z.txt" }) Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "sub", name)));
                c.Workspace.Browse();
                ShowRecent(c.App);
                c.App.Keyboard.RaiseKeyDownEvent(Key.CursorUp);
                c.App.Keyboard.RaiseKeyDownEvent(Key.Enter);

                Assert.False(c.Browser.Active.IsNameFind);
                Assert.Equal(System.IO.Path.Combine(c.Root, "sub"), c.Browser.Folder);
            }, recent: RecentFiles.Load(store));
        }
        finally
        {
            File.Delete(store);
        }
    }

    [Fact]
    public void A_collapsed_folder_stays_collapsed_when_the_recent_files_are_shown_again()
    {
        string store = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-recent-{Guid.NewGuid():N}.json");
        try
        {
            Run(root =>
            {
                Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
                foreach (string name in new[] { "x.txt", "y.txt", "z.txt" }) Touch(System.IO.Path.Combine(root, "sub", name));
            }, c =>
            {
                // A folder with fewer than three files has no node, so the folder has three. The last file opened is the most recent, and the cursor
                // starts on it, in the folder's row. The browser is shown, so the groups are relative to the root.
                foreach (string name in new[] { "x.txt", "y.txt", "z.txt" }) Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "sub", name)));
                c.Workspace.Browse();
                ShowRecent(c.App);
                int expanded = c.Browser.List.Entries.Count;

                // The field has the focus after the command, so Tab gives the list the arrow keys that collapse the folder.
                c.App.Keyboard.RaiseKeyDownEvent(Key.Tab);
                c.App.Keyboard.RaiseKeyDownEvent(Key.CursorLeft);
                c.App.Keyboard.RaiseKeyDownEvent(Key.CursorLeft);
                int collapsed = c.Browser.List.Entries.Count;
                c.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
                ShowRecent(c.App);

                Assert.True(collapsed < expanded);
                Assert.Equal(collapsed, c.Browser.List.Entries.Count);
            }, recent: RecentFiles.Load(store));
        }
        finally
        {
            File.Delete(store);
        }
    }

    [Fact]
    public void Find_and_recent_files_while_the_find_is_open_gives_its_field_the_focus_and_keeps_the_text()
    {
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            c.Workspace.Browse();
            ShowRecent(c.App);
            c.App.Keyboard.RaiseKeyDownEvent((Key)'a');
            Assert.True(c.Browser.Active.FindField.HasFocus);

            ShowRecent(c.App);

            // The command in the browser does what Ctrl+F does: the open find keeps its text, and its field takes the focus.
            Assert.True(c.Browser.Active.FindField.HasFocus);
            Assert.Equal("a", c.Browser.Active.FindField.Text);
        });
    }

    [Fact]
    public void Terminal_actions_start_in_the_browser_folder_when_it_is_shown()
    {
        var started = new List<(TerminalAction Action, string Directory)>();
        Run(root =>
        {
            Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
            Touch(System.IO.Path.Combine(root, "sub", "x.txt"));
        }, c =>
        {
            c.Workspace.TerminalActionRequested = (action, directory, _, _) => started.Add((action, directory));
            c.Workspace.Browse();
            c.Browser.List.Open(System.IO.Path.Combine(c.Root, "sub"));
            c.App.LayoutAndDraw();

            // The folder menu of the browser: the shell starts in the browser's folder, not the document's.
            ChooseInPalette(c.App, "Open shell", () => c.App.Keyboard.RaiseKeyDownEvent(Key.F10.WithShift));
            Assert.Equal(new[] { (TerminalAction.OpenShell, System.IO.Path.Combine(c.Root, "sub")) }, started);
        });
    }

    // Runs the steps on the UI loop of a workspace over a new folder, which setup fills, and rethrows what a step threw. Jobs run for real.
    private static void RunSteps(Action<string> setup, Func<Context, IEnumerable<bool>> steps, int width = 80, int height = 20, RecentFiles? recent = null)
    {
        using var homeTrash = new TestHomeTrash();
        string root = NewFolder(out string parent);
        try
        {
            setup(root);
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(width, height);
            var factory = new Factory();
            using var workspace = new Workspace(app, [factory], root, recent);
            var context = new Context { App = app, Workspace = workspace, Factory = factory, Root = root };
            workspace.ReportError = context.Errors.Add;
            workspace.WriteRaw = context.Written.Add;
            UiScenario.Run(app, workspace, () => steps(context));
        }
        finally { Directory.Delete(parent, true); }
    }

    private static void ShowRecent(IApplication app) =>
        ChooseInPalette(app, "Find and recent", () => app.Keyboard.RaiseKeyDownEvent(Key.T.WithAlt));

    // Types a filter into the palette that opens while open runs, and chooses the command the filter leaves first.
    private static void ChooseInPalette(IApplication app, string filter, Action open)
    {
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is not CommandPaletteDialog) return true;
            foreach (char c in filter) app.Keyboard.RaiseKeyDownEvent((Key)c);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            return false;
        });
        open();
    }

    [Fact]
    public void A_narrow_terminal_of_40_by_10_draws_the_browser_without_throwing()
    {
        Run(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, c =>
        {
            c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt"));
            c.Workspace.Browse();
            c.App.Keyboard.RaiseKeyDownEvent(Key.F.WithCtrl);
            for (int row = 0; row < 10; row++) Row(c.App, row);
            Assert.Contains("Find: ", Row(c.App, 3));
        }, width: 40, height: 10);
    }

    [Fact]
    public void The_path_row_and_the_hints_row_are_drawn_where_they_belong_at_80_by_15()
    {
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            c.Workspace.Browse();
            c.App.LayoutAndDraw();
            Assert.Contains("docs/", Row(c.App, 0));
            Assert.Contains("1 item", Row(c.App, 1));
            Assert.Contains("─", Row(c.App, 2));
            Assert.Contains("a.txt", Row(c.App, 4));
            Assert.Matches("^Alt\\+C Copy  Alt\\+M Move  \\^R Rename  \\^F Find +F10 Item  ⇧F10 Folder  \\^P Commands$", Row(c.App, 14).TrimEnd());
        }, width: 80, height: 15);
    }

    [Fact]
    public void Open_with_offers_the_editor_enter_would_use_first_then_the_others_in_order_and_opens_the_chosen_one()
    {
        var markdown = new Editor("markdown", "Markdown", path => path.EndsWith(".md", StringComparison.OrdinalIgnoreCase));
        var plain = new Editor("plain", "Plain", _ => true);
        var other = new Editor("other", "Other", _ => true);
        var anchor = new System.Drawing.Rectangle(3, 4, 5, 1);
        var offered = new List<IReadOnlyList<IEditorFactory>>();
        System.Drawing.Rectangle? shownAt = null;
        Run(root => Touch(System.IO.Path.Combine(root, "notes.bin")), c =>
        {
            c.Workspace.EditorPrompt = (editors, area, _, _) =>
            {
                offered.Add(editors);
                shownAt = area;
                return other;
            };
            Assert.True(((IBrowserHost)c.Workspace).OpenWith(System.IO.Path.Combine(c.Root, "notes.bin"), anchor));
            Assert.Equal(["Plain", "Markdown", "Other"], offered[0].Select(editor => editor.Name));
            Assert.Equal(anchor, shownAt);
            Assert.Single(other.Opened);
            Assert.Empty(plain.Opened);

            c.Workspace.EditorPrompt = (editors, _, _, _) =>
            {
                offered.Add(editors);
                return null;
            };
            Assert.False(((IBrowserHost)c.Workspace).OpenWith(System.IO.Path.Combine(c.Root, "notes.md"), null));
            Assert.Equal(["Markdown", "Plain", "Other"], offered[1].Select(editor => editor.Name));
        }, editors: [markdown, plain, other]);
    }

    [Fact]
    public void Cancelling_open_with_opens_nothing()
    {
        var plain = new Editor("plain", "Plain", _ => true);
        var other = new Editor("other", "Other", _ => true);
        Run(root => Touch(System.IO.Path.Combine(root, "notes.txt")), c =>
        {
            c.Workspace.EditorPrompt = (_, _, _, _) => null;
            Assert.False(((IBrowserHost)c.Workspace).OpenWith(System.IO.Path.Combine(c.Root, "notes.txt"), null));
            Assert.Empty(c.Workspace.Sessions);
            Assert.Empty(plain.Opened);
            Assert.Empty(other.Opened);
        }, editors: [plain, other]);
    }

    [Fact]
    public void A_file_that_several_editors_match_opens_in_the_first_of_them_without_a_question()
    {
        var markdown = new Editor("markdown", "Markdown", path => path.EndsWith(".md", StringComparison.OrdinalIgnoreCase));
        var plain = new Editor("plain", "Plain", _ => true);
        var other = new Editor("other", "Other", _ => true);
        Run(root => Touch(System.IO.Path.Combine(root, "notes.bin")), c =>
        {
            c.Workspace.EditorPrompt = (_, _, _, _) => throw new InvalidOperationException("The default editor is asked for without a question.");
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "notes.bin")));
            Assert.Single(plain.Opened);
            Assert.Empty(other.Opened);
            Assert.Empty(markdown.Opened);
        }, editors: [markdown, plain, other]);
    }

    [Fact]
    public void The_formats_are_read_when_the_workspace_starts_and_a_choice_is_saved_beside_the_recent_files()
    {
        string store = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-settings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(store);
        try
        {
            string settings = System.IO.Path.Combine(store, "settings.json");
            File.WriteAllText(settings, "{ \"browser\": { \"size\": \"kb\" } }");
            using IApplication app = Application.Create();
            app.Init("ansi");
            using var workspace = new Workspace(app, [new Editor("text", "Text", _ => true)], store, RecentFiles.Load(System.IO.Path.Combine(store, "recent.json")));
            var host = (IBrowserHost)workspace;
            Assert.Equal(SizeFormat.Kilobytes, host.Formats.Size);

            host.SetFormats(host.Formats with { Mode = ModeFormat.Numeric });
            JsonNode browser = JsonNode.Parse(File.ReadAllText(settings))!["browser"]!;
            Assert.Equal("kb", browser["size"]!.GetValue<string>());
            Assert.Equal("numeric", browser["mode"]!.GetValue<string>());
        }
        finally { Directory.Delete(store, true); }
    }

    [Fact]
    public void Without_a_recent_files_store_a_choice_lasts_only_for_the_workspace()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var workspace = new Workspace(app, [new Editor("text", "Text", _ => true)], Directory.GetCurrentDirectory(), null);
        var host = (IBrowserHost)workspace;
        host.SetFormats(host.Formats with { Size = SizeFormat.Megabytes, Modified = "dd.MM.yyyy" });
        Assert.Equal(new FileListFormats(SizeFormat.Megabytes, "dd.MM.yyyy", ModeFormat.Text), host.Formats);
    }

    [Fact]
    public void A_choice_that_cannot_be_saved_still_applies_and_the_user_is_told()
    {
        string store = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-settings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(store);
        try
        {
            string settings = System.IO.Path.Combine(store, "settings.json");
            File.WriteAllText(settings, "[1]");
            Run(_ => { }, c =>
            {
                var host = (IBrowserHost)c.Workspace;
                host.SetFormats(host.Formats with { Size = SizeFormat.Megabytes });
                Assert.Equal(SizeFormat.Megabytes, host.Formats.Size);
                Assert.Equal("[1]", File.ReadAllText(settings));
                Assert.Contains("Could not save the format", Row(c.App, c.App.Screen.Height - 1));
            }, recent: RecentFiles.Load(System.IO.Path.Combine(store, "recent.json")));
        }
        finally { Directory.Delete(store, true); }
    }

    [Fact]
    public void Open_with_on_a_link_offers_its_target_after_the_editors_and_a_link_to_a_folder_offers_it_alone()
    {
        if (OperatingSystem.IsWindows()) return;

        var plain = new Editor("plain", "Plain", _ => true);
        Run(root =>
        {
            Touch(System.IO.Path.Combine(root, "notes.txt"));
            Directory.CreateDirectory(System.IO.Path.Combine(root, "docs"));
            File.CreateSymbolicLink(System.IO.Path.Combine(root, "alias.txt"), "notes.txt");
            Directory.CreateSymbolicLink(System.IO.Path.Combine(root, "shortcut"), "docs");
        }, c =>
        {
            var host = (IBrowserHost)c.Workspace;
            int gone = 0;
            var menus = new List<string>();
            foreach (string name in new[] { "alias.txt", "shortcut" })
            {
                // The first row of the menu is chosen for the link to the folder, which is the only one there.
                c.App.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
                {
                    if (c.App.TopRunnableView is not CommandPaletteDialog) return true;
                    menus.Add(string.Join("\n", Enumerable.Range(0, c.App.Screen.Height).Select(r => Row(c.App, r))));
                    c.App.Keyboard.RaiseKeyDownEvent(name == "shortcut" ? Key.Enter : Key.Esc);
                    return false;
                });
                Assert.False(host.OpenWith(System.IO.Path.Combine(c.Root, name), null, () => gone++));
            }

            Assert.True(menus[0].IndexOf("Plain", StringComparison.Ordinal) < menus[0].IndexOf("Go to link target", StringComparison.Ordinal), menus[0]);
            Assert.DoesNotContain("Plain", menus[1]);
            Assert.Contains("Go to link target", menus[1]);
            Assert.Equal(1, gone);
            Assert.False(host.OpenWith(System.IO.Path.Combine(c.Root, "docs"), null));
            Assert.Empty(plain.Opened);
        }, editors: [plain]);
    }
}
