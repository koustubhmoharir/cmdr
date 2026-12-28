using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Termex;
using JobFunc = System.Func<Shared.Core.FileJobRequest, Shared.Core.IFileJobHost, Shared.Core.FileJobProgress, System.Threading.CancellationToken, Shared.Core.FileJobResult>;

namespace Termex.Tests;

/// <summary>
/// The file jobs in the workspace: the browser's copy, move and delete run in the background, their questions and reports show on the browser tab
/// only, the status in the tab row, and quit with a job running. The folders are real; a test that holds a job does so with its own job function.
/// </summary>
public sealed class WorkspaceJobTests
{
    private sealed class Factory : IEditorFactory
    {
        public string Id => "test";
        public string Name => "Test";
        public bool Matches(string path) => true;
        public List<Session> Opened { get; } = [];
        public IEditorSession Open(IEditorHost host, string path, FileCreation creation)
        {
            var session = new Session(path);
            Opened.Add(session);
            return session;
        }
    }

    private sealed class Session(string path) : IEditorSession
    {
        public View View { get; } = new TextField();
        public string Path => path;
        public bool IsDirty => false;
        public bool IsBusy => false;
        public long Revision => 0;
        public string? LossWarning => null;
        public event Action? Changed;
        public bool PrepareToLeave() => true;
        public void Activate() { }
        public void Deactivate() { }
        public void Save(Action<bool> completed) => completed(true);
        public void Dispose() => View.Dispose();
        public void Notify() => Changed?.Invoke();
    }

    private sealed class Context
    {
        public required IApplication App { get; init; }
        public required Workspace Workspace { get; init; }
        public required Factory Factory { get; init; }
        public required string Root { get; init; }
        public required string Parent { get; init; }
        public List<string> Errors { get; } = [];
        public List<(string Title, IReadOnlyList<FileJobError> Errors)> Problems { get; } = [];
        public List<string> Stops { get; } = [];
        public BrowserView Browser => Descendants(Workspace).OfType<BrowserView>().Single();
        public TabBar Bar => Descendants(Workspace).OfType<TabBar>().Single();
        public JobStatusView Status => Descendants(Workspace).OfType<JobStatusView>().Single();
        public string Destination => System.IO.Path.Combine(Parent, "dest");

        private static IEnumerable<View> Descendants(View view) =>
            view.SubViews.SelectMany(child => new[] { child }.Concat(Descendants(child)));
    }

    // The root is a new folder in a new parent, so that a sibling folder "dest" can be the destination of a copy or a move.
    private static string NewFolder(out string parent)
    {
        parent = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-jobs-{Guid.NewGuid():N}");
        string root = System.IO.Path.Combine(parent, "docs");
        Directory.CreateDirectory(root);
        return root;
    }

    private static void Touch(string path) => File.WriteAllText(path, "text\n");

    private static string Row(IApplication app, int row) => UiScenario.Row(app, row);

    private static string LastRow(Context c) => Row(c.App, c.App.Screen.Height - 1);

    // Runs the steps on the UI loop of a workspace over a new folder, which setup fills. The prompts of the workspace answer by default: a conflict
    // is left unanswered, the quit is cancelled, and the problems are recorded.
    private static void Run(Action<string> setup, Func<Context, IEnumerable<bool>> steps, JobFunc? job = null, int width = 80, int height = 15)
    {
        string root = NewFolder(out string parent);
        try
        {
            setup(root);
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(width, height);
            var factory = new Factory();
            using var workspace = new Workspace(app, [factory], root, null, job);
            var context = new Context { App = app, Workspace = workspace, Factory = factory, Root = root, Parent = parent };
            workspace.ReportError = context.Errors.Add;
            workspace.WriteRaw = _ => { };
            workspace.ConflictPrompt = (_, answered) => answered(null);
            workspace.SetAsidePrompt = (_, answered) => answered(null);
            workspace.ProblemsPrompt = (title, errors, closed) => { context.Problems.Add((title, errors)); closed(); };
            workspace.StopPrompt = (_, message, _) => { context.Stops.Add(message); return 1; };
            UiScenario.Run(app, workspace, () => steps(context));
        }
        finally { Directory.Delete(parent, true); }
    }

    private static void Press(Context c, Key key) => c.App.Keyboard.RaiseKeyDownEvent(key);

    // A job that asks one question and then completes, or is cancelled by the answer.
    private static JobFunc Asks(Action<FileConflict, ConflictAnswer> answered) => (_, host, _, token) =>
    {
        var conflict = new FileConflict("/src/a.txt", "/dest/a.txt", false, true, 1, null, 1, null);
        ConflictAnswer answer = host.Resolve(conflict);
        answered(conflict, answer);
        return new FileJobResult(answer.Choice == ConflictChoice.Skip ? 0 : 1, 0, [], token.IsCancellationRequested, []);
    };

    private static FileJobRequest CopyOf(string path, string destination) => new(FileJobKind.Copy, [path], destination);

    // Clicks the status, and returns the rows of the menu it opens, which is replaced by Esc.
    private static List<string> StatusMenuRows(Context c)
    {
        var rows = new List<string>();
        c.App.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (c.App.TopRunnableView is not CommandPaletteDialog) return true;
            rows.AddRange(Enumerable.Range(0, c.App.Screen.Height).Select(r => Row(c.App, r)));
            c.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            return false;
        });
        Click(c, c.Status);
        return rows;
    }

    private static void Click(Context c, View view) =>
        c.App.Mouse.RaiseMouseEvent(new Terminal.Gui.Input.Mouse
        {
            Flags = Terminal.Gui.Input.MouseFlags.LeftButtonClicked,
            ScreenPosition = view.ViewportToScreen(new System.Drawing.Point(0, 0)),
        });

    // Types a filter into the palette that opens while open runs, and chooses the command the filter leaves first.
    private static void ChooseInPalette(IApplication app, string filter, Action open)
    {
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is not CommandPaletteDialog) return true;
            foreach (char ch in filter) app.Keyboard.RaiseKeyDownEvent((Key)ch);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            return false;
        });
        open();
    }

    [Fact]
    public void Copy_asks_for_a_folder_from_the_browser_copies_the_entry_and_reports_it_on_the_info_line()
    {
        // The line holds the whole path of the folder, which is as long as the temporary folder's: the window is wide enough for it.
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), Steps, null, width: 240);

        IEnumerable<bool> Steps(Context c)
        {
            Directory.CreateDirectory(c.Destination);
            c.Workspace.Browse();
            var asked = new List<(string Title, string Initial)>();
            c.Browser.AskPath = (title, _, _, initial, done) => { asked.Add((title, initial.Text)); done(new(c.Destination, 0)); };
            Press(c, Key.C.WithAlt);
            foreach (bool tick in UiScenario.Until(() => File.Exists(System.IO.Path.Combine(c.Destination, "a.txt")), "The copy")) yield return tick;
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job")) yield return tick;
            foreach (bool tick in UiScenario.Until(() => LastRow(c).Contains($"Copied 1 item to {c.Destination}"), "The summary")) yield return tick;

            Assert.Equal(new[] { ("Copy to", c.Root) }, asked);
            Assert.True(File.Exists(System.IO.Path.Combine(c.Root, "a.txt")));
            Assert.Null(c.Workspace.Jobs.Status);
        }
    }

    [Fact]
    public void Move_in_a_split_moves_the_entry_and_refreshes_both_panes()
    {
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), Steps, null);

        IEnumerable<bool> Steps(Context c)
        {
            Directory.CreateDirectory(c.Destination);
            c.Workspace.Browse();
            Press(c, Key.F6);
            foreach (bool tick in UiScenario.Until(() => c.Browser.Other is not null && !c.Browser.Other.List.IsLoading, "The second pane")) yield return tick;
            c.Browser.Other!.List.Open(c.Destination);
            foreach (bool tick in UiScenario.Until(() => c.Browser.Other!.Folder == c.Destination && !c.Browser.Other.List.IsLoading, "The other folder")) yield return tick;
            foreach (bool tick in UiScenario.Until(() => c.Browser.List.Current?.Name == "a.txt", "The cursor")) yield return tick;

            var asked = new List<(string Title, string Message, string[] Choices)>();
            c.Browser.Choose = (title, message, choices, chosen) => { asked.Add((title, message.Single().Value, choices)); chosen(0); };
            Press(c, Key.M.WithAlt);
            foreach (bool tick in UiScenario.Until(() => File.Exists(System.IO.Path.Combine(c.Destination, "a.txt")), "The move")) yield return tick;
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job")) yield return tick;
            foreach (bool tick in UiScenario.Until(() => c.Browser.Other!.List.Entries.Any(entry => entry.Name == "a.txt"), "The other pane")) yield return tick;
            foreach (bool tick in UiScenario.Until(() => !c.Browser.List.Entries.Any(entry => entry.Name == "a.txt"), "The active pane")) yield return tick;

            Assert.Equal(new[] { ("Move", "Move a.txt to " + c.Destination + "?", new[] { "Move", "_Cancel" }) }, asked);
            Assert.False(File.Exists(System.IO.Path.Combine(c.Root, "a.txt")));
        }
    }

    [Fact]
    public void An_overwrite_of_a_document_that_is_open_is_refused_and_reported_while_the_rest_is_copied()
    {
        Run(
            root =>
            {
                Touch(System.IO.Path.Combine(root, "a.txt"));
                Touch(System.IO.Path.Combine(root, "c.txt"));
                string destination = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(root)!, "dest");
                Directory.CreateDirectory(destination);
                File.WriteAllText(System.IO.Path.Combine(destination, "a.txt"), "old\n");
            },
            Steps,
            null);

        IEnumerable<bool> Steps(Context c)
        {
            string existing = System.IO.Path.Combine(c.Destination, "a.txt");

            // The browser lists the folder first, so that the document opened after it does not move the browser to the destination.
            c.Workspace.Browse();
            Assert.True(c.Workspace.Open(existing));
            c.Workspace.Browse();
            var conflicts = new List<string>();
            c.Workspace.BatchPrompt = (batch, answered) => { var conflict = Assert.Single(batch.Items); conflicts.Add(conflict.Target); Assert.False(conflict.CanOverwrite); answered(new ConflictResolution(new Dictionary<string, ConflictDecision> { [conflict.Source] = new(ConflictAction.Overwrite) })); };
            c.Browser.AskPath = (_, _, _, _, done) => done(new(c.Destination, 0));
            Press(c, Key.Space);
            Press(c, Key.CursorDown);
            Press(c, Key.Space);
            Press(c, Key.C.WithAlt);

            foreach (bool tick in UiScenario.Until(() => c.Problems.Count == 1, "The problems")) yield return tick;
            Assert.Equal([existing], conflicts);
            Assert.True(File.Exists(System.IO.Path.Combine(c.Destination, "c.txt")));
            Assert.Equal("old\n", File.ReadAllText(existing));
            Assert.Equal("Copy problems", c.Problems[0].Title);
            Assert.Contains("a.txt", c.Problems[0].Errors[0].Message);
            Assert.Contains("open", c.Problems[0].Errors[0].Message);
            Assert.Null(c.Workspace.Jobs.Unseen);
        }
    }

    [Fact]
    public void Rename_collision_runs_a_real_job_and_renames_the_incoming_file()
    {
        Run(root =>
        {
            File.WriteAllText(System.IO.Path.Combine(root, "a.txt"), "incoming");
            File.WriteAllText(System.IO.Path.Combine(root, "b.txt"), "existing");
        }, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            c.Browser.AskName = (_, _, done) => done("b.txt");
            c.Workspace.BatchPrompt = (batch, done) =>
            {
                Assert.True(batch.IsRename);
                var item = Assert.Single(batch.Items);
                done(new ConflictResolution(new Dictionary<string, ConflictDecision> { [item.Source] = new(ConflictAction.RenameNew, "other.txt") }));
            };
            Press(c, Key.F2);
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The rename")) yield return tick;
            Assert.Equal("incoming", File.ReadAllText(System.IO.Path.Combine(c.Root, "other.txt")));
            Assert.Equal("existing", File.ReadAllText(System.IO.Path.Combine(c.Root, "b.txt")));
            Assert.Equal("other.txt", c.Browser.List.Current?.Name);
        }
    }

    [Fact]
    public void A_real_batch_can_be_deferred_then_resumed_or_cancelled()
    {
        Run(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            string dest = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(root)!, "dest");
            Directory.CreateDirectory(dest);
            Touch(System.IO.Path.Combine(dest, "a.txt"));
        }, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            int asked = 0;
            c.Workspace.BatchPrompt = (batch, done) =>
            {
                asked++;
                done(asked == 1 ? null : new ConflictResolution(new Dictionary<string, ConflictDecision>(), true));
            };
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(c.Browser, CopyOf(System.IO.Path.Combine(c.Root, "a.txt"), c.Destination)));
            foreach (bool tick in UiScenario.Until(() => asked == 1, "The batch")) yield return tick;
            for (int i = 0; i < 5; i++) yield return true;
            Assert.Equal(1, asked);
            Assert.True(c.Workspace.Jobs.NeedsAnswer);
            Click(c, c.Status);
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The cancelled job")) yield return tick;
            Assert.Equal(2, asked);
            Assert.True(File.Exists(System.IO.Path.Combine(c.Root, "a.txt")));
        }
    }

    [Fact]
    public void A_real_merge_transfers_free_files_before_asking_about_pending_conflicts()
    {
        Run(root =>
        {
            string incoming = System.IO.Path.Combine(root, "folder");
            string existing = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(root)!, "dest", "folder");
            Directory.CreateDirectory(incoming);
            Directory.CreateDirectory(existing);
            Touch(System.IO.Path.Combine(incoming, "free.txt"));
            File.WriteAllText(System.IO.Path.Combine(incoming, "clash.txt"), "new");
            File.WriteAllText(System.IO.Path.Combine(existing, "clash.txt"), "old");
        }, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            int asked = 0;
            c.Workspace.BatchPrompt = (batch, done) =>
            {
                asked++;
                var item = Assert.Single(batch.Items);
                if (asked == 1)
                {
                    Assert.False(batch.IsPending);
                    done(new ConflictResolution(new Dictionary<string, ConflictDecision> { [item.Source] = new(ConflictAction.Merge) }));
                }
                else
                {
                    Assert.True(batch.IsPending);
                    Assert.True(File.Exists(System.IO.Path.Combine(c.Destination, "folder", "free.txt")));
                    done(new ConflictResolution(new Dictionary<string, ConflictDecision> { [item.Source] = new(ConflictAction.Skip) }));
                }
            };
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(c.Browser, CopyOf(System.IO.Path.Combine(c.Root, "folder"), c.Destination)));
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The merge")) yield return tick;
            Assert.Equal(2, asked);
            Assert.Equal("old", File.ReadAllText(System.IO.Path.Combine(c.Destination, "folder", "clash.txt")));
        }
    }

    [Fact]
    public void A_question_while_a_document_is_shown_opens_no_dialog_and_typing_stays_in_the_document_until_the_browser_is_back()
    {
        int answers = 0;
        Run(
            root => Touch(System.IO.Path.Combine(root, "a.txt")),
            Steps,
            Asks((_, _) => answers++));

        IEnumerable<bool> Steps(Context c)
        {
            int asked = 0;
            c.Workspace.ConflictPrompt = (_, answered) => { asked++; answered(new ConflictAnswer(ConflictChoice.Skip, false)); };
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(c.Browser, CopyOf("/src/a.txt", c.Root)));
            foreach (bool tick in UiScenario.Until(() => c.Workspace.Jobs.NeedsAnswer, "The question")) yield return tick;
            yield return true;

            Assert.Equal(0, asked);
            Assert.Same(c.Workspace, c.App.TopRunnableView);
            Assert.Equal("Copy needs an answer", c.Workspace.Jobs.Status);
            Press(c, (Key)'x');
            Press(c, (Key)'y');
            Assert.Equal("xy", ((TextField)c.Factory.Opened[0].View).Text);
            Assert.Equal(0, asked);

            c.Workspace.Browse();
            Assert.Equal(1, asked);
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job")) yield return tick;
            Assert.Equal(1, answers);
        }
    }

    [Fact]
    public void Esc_leaves_the_question_pending_until_the_browser_is_shown_again_or_the_status_is_clicked()
    {
        int answers = 0;
        Run(
            root => Touch(System.IO.Path.Combine(root, "a.txt")),
            Steps,
            Asks((_, _) => answers++));

        IEnumerable<bool> Steps(Context c)
        {
            var asked = new List<ConflictAnswer?>();
            c.Workspace.ConflictPrompt = (_, answered) =>
            {
                ConflictAnswer? answer = asked.Count == 0 ? null : new ConflictAnswer(ConflictChoice.Skip, false);
                asked.Add(answer);
                answered(answer);
            };
            c.Workspace.Browse();
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(c.Browser, CopyOf("/src/a.txt", c.Root)));
            foreach (bool tick in UiScenario.Until(() => asked.Count == 1, "The first ask")) yield return tick;
            for (int i = 0; i < 5; i++) yield return true;

            Assert.Single(asked);
            Assert.True(c.Workspace.Jobs.NeedsAnswer);
            Assert.Contains("Copy needs an answer", Row(c.App, 0));

            Click(c, c.Status);
            Assert.Equal(2, asked.Count);
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job")) yield return tick;
            Assert.Equal(1, answers);
        }
    }

    // A Trash job that sets one item aside and then keeps it or deletes it by the answer. It moves nothing, so no test needs the real Trash.
    private static JobFunc SetsAsideOne(Action<bool> answered) => (_, host, _, token) =>
    {
        bool deletePermanently = host.DeletePermanently([new FileJobError("/src/a.txt", "'/src/a.txt' cannot go to the Trash: a reason.")]);
        answered(deletePermanently);
        return new FileJobResult(0, 0, [], token.IsCancellationRequested, [], Deleted: deletePermanently ? 1 : 0, Left: deletePermanently ? 0 : 1);
    };

    private static FileJobRequest TrashOf(string path) => new(FileJobKind.Trash, [path], null);

    [Fact]
    public void A_set_aside_question_is_asked_on_the_browser_tab_and_its_answer_reaches_the_job()
    {
        bool? answered = null;
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), Steps, SetsAsideOne(keep => answered = keep));

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            var asked = new List<string>();
            bool onBrowser = false;
            c.Workspace.SetAsidePrompt = (items, answered) => { asked.Add(items[0].Path); onBrowser = c.Browser.Visible; answered(true); };
            c.Workspace.Jobs.Start(TrashOf(System.IO.Path.Combine(c.Root, "a.txt")), _ => { });
            foreach (bool tick in UiScenario.Until(() => answered is not null, "The answer")) yield return tick;
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job")) yield return tick;
            Assert.Equal(["/src/a.txt"], asked);
            Assert.True(onBrowser);
            Assert.Equal(true, answered);
        }
    }

    [Fact]
    public void A_set_aside_question_left_unanswered_is_not_asked_again_until_the_status_is_clicked()
    {
        bool? answered = null;
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), Steps, SetsAsideOne(keep => answered = keep));

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            int asks = 0;
            c.Workspace.SetAsidePrompt = (_, answered) => { asks++; answered(asks == 1 ? null : true); };
            c.Workspace.Jobs.Start(TrashOf(System.IO.Path.Combine(c.Root, "a.txt")), _ => { });
            foreach (bool tick in UiScenario.Until(() => asks == 1, "The first question")) yield return tick;

            for (int i = 0; i < 10; i++) yield return true;
            Assert.Equal(1, asks);
            Assert.True(c.Workspace.Jobs.NeedsAnswer);

            Click(c, c.Status);
            foreach (bool tick in UiScenario.Until(() => answered is not null, "The answer")) yield return tick;
            Assert.Equal(2, asks);
            Assert.Equal(true, answered);
        }
    }

    [Fact]
    public void The_set_aside_question_names_one_item_by_its_reason_or_several_by_name()
    {
        string trash = TrashBin.Name;
        var one = new FileJobError("/src/a.txt", $"'/src/a.txt' cannot go to the {trash}: its file system has no Trash you can write to.");
        var question = Workspace.SetAsideQuestion([one]);
        Assert.Equal(new DialogField("Path", one.Path, FieldKind.File), question[1]);
        Assert.Equal("its file system has no Trash you can write to.", question[2].Value);
        Assert.Equal(FieldKind.Warning, question[^1].Kind);
        Assert.Equal("Delete it permanently?", question[^1].Value);

        FileJobError[] several = new[] { "a", "b", "c", "d" }.Select(name => new FileJobError($"/src/{name}.txt", "a reason")).ToArray();
        var many = Workspace.SetAsideQuestion(several);
        Assert.Equal($"4 items cannot go to the {trash}.", many[0].Value);
        Assert.Equal(several.Take(3).Select(item => item.Path), many.Skip(1).Take(3).Select(f => f.Value));
        Assert.Equal("and 1 more", many[^2].Value);
        Assert.Equal("Delete them permanently?", many[^1].Value);
    }

    [Fact]
    public void The_summary_of_a_trash_job_says_what_went_to_the_trash_and_what_was_deleted_or_left()
    {
        string trash = TrashBin.Name;
        Assert.Equal($"Moved 2 items to the {trash}", SummaryOfTrash(done: 2));
        Assert.Equal($"Moved 2 items to the {trash}, deleted 1 item permanently", SummaryOfTrash(done: 2, deleted: 1));
        Assert.Equal("Deleted 1 item permanently", SummaryOfTrash(deleted: 1));
        Assert.Equal($"Moved 1 item to the {trash}, left 2 items in place", SummaryOfTrash(done: 1, left: 2));
        Assert.Equal("Nothing was deleted", SummaryOfTrash());
        Assert.Equal($"Delete cancelled. Moved 1 item to the {trash}.", SummaryOfTrash(done: 1, cancelled: true));
        Assert.Equal("Delete cancelled. Nothing was deleted.", SummaryOfTrash(cancelled: true));
    }

    private static string SummaryOfTrash(int done = 0, int deleted = 0, int left = 0, bool cancelled = false) =>
        Workspace.JobSummary(TrashOf("/src/a.txt"), new FileJobResult(done, 0, [], cancelled, [], deleted, left));

    [Fact]
    public void Cancel_copy_from_the_menu_stops_a_job_that_waits_for_an_answer()
    {
        bool cancelled = false;
        Run(
            root => Touch(System.IO.Path.Combine(root, "a.txt")),
            Steps,
            (_, host, _, token) =>
            {
                host.Resolve(new FileConflict("/src/a.txt", "/dest/a.txt", false, true, 1, null, 1, null));
                cancelled = token.IsCancellationRequested;
                return new FileJobResult(0, 0, [], cancelled, []);
            });

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(c.Browser, CopyOf("/src/a.txt", c.Root)));
            foreach (bool tick in UiScenario.Until(() => c.Workspace.Jobs.NeedsAnswer, "The question")) yield return tick;

            ChooseInPalette(c.App, "Cancel copy", () => Press(c, Key.T.WithAlt));
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job")) yield return tick;
            Assert.True(cancelled);
            Assert.Contains("Copy cancelled. Nothing was copied.", LastRow(c));
        }
    }

    [Fact]
    public void A_second_job_is_refused_with_a_message_while_one_runs()
    {
        Run(
            root => Touch(System.IO.Path.Combine(root, "a.txt")),
            Steps,
            Asks((_, _) => { }));

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(c.Browser, CopyOf("/src/a.txt", c.Root)));
            foreach (bool tick in UiScenario.Until(() => c.Workspace.Jobs.NeedsAnswer, "The question")) yield return tick;

            Assert.False(((IBrowserHost)c.Workspace).StartFileJob(c.Browser, CopyOf("/src/b.txt", c.Root)));
            Assert.Contains("A copy is still running.", LastRow(c));
            c.Workspace.Jobs.Cancel();
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job")) yield return tick;
        }
    }

    [Fact]
    public void Problems_are_shown_once_and_only_on_the_browser_tab_and_the_status_keeps_them_until_then()
    {
        Run(
            root => Touch(System.IO.Path.Combine(root, "a.txt")),
            Steps,
            (_, _, _, _) => new FileJobResult(0, 0, [new FileJobError("/src/a.txt", "Cannot copy a.txt.")], false, []));

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(c.Browser, CopyOf("/src/a.txt", c.Root)));
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job")) yield return tick;

            Assert.Empty(c.Problems);
            Assert.Contains("Copy: 1 problem", Row(c.App, 0));

            c.Workspace.Browse();
            Assert.Single(c.Problems);
            Assert.Equal("Copy problems", c.Problems[0].Title);
            Assert.Null(c.Workspace.Jobs.Status);

            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));
            c.Workspace.Browse();
            Assert.Single(c.Problems);
        }
    }

    [Fact]
    public void A_finished_job_reports_on_the_document_tab_without_a_dialog()
    {
        Run(
            root =>
            {
                Touch(System.IO.Path.Combine(root, "a.txt"));
                Directory.CreateDirectory(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(root)!, "dest"));
            },
            Steps,
            null);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(c.Browser,new FileJobRequest(FileJobKind.Copy, [System.IO.Path.Combine(c.Root, "a.txt")], c.Destination)));
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job")) yield return tick;
            foreach (bool tick in UiScenario.Until(() => LastRow(c).Contains("Copied 1 item to"), "The summary")) yield return tick;
            Assert.Empty(c.Problems);
            Assert.Same(c.Factory.Opened[0], c.Workspace.Active);
        }
    }

    [Fact]
    public void The_status_menu_offers_the_cancel_of_the_running_job_and_the_job_stops()
    {
        var release = new ManualResetEventSlim();
        Run(
            root => Touch(System.IO.Path.Combine(root, "a.txt")),
            Steps,
            (_, _, _, token) =>
            {
                release.Wait();
                return new FileJobResult(0, 0, [], token.IsCancellationRequested, []);
            });

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(c.Browser, CopyOf("/src/a.txt", c.Root)));
            yield return true;

            List<string> rows = StatusMenuRows(c);
            Assert.Contains(rows, row => row.Contains("Cancel copy"));
            release.Set();
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job")) yield return tick;
        }
    }

    [Fact]
    public void The_tab_row_gives_up_the_width_of_the_status_and_gets_it_back_at_80_and_at_40_columns()
    {
        Run(
            root => Touch(System.IO.Path.Combine(root, "a.txt")),
            Steps,
            Asks((_, _) => { }),
            width: 80);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            Row(c.App, 0);
            int before = c.Bar.Viewport.Width;
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(c.Browser, CopyOf("/src/a.txt", c.Root)));
            foreach (bool tick in UiScenario.Until(() => c.Workspace.Jobs.NeedsAnswer, "The question")) yield return tick;

            string top = Row(c.App, 0);
            Assert.Contains("Copy needs an answer", top);
            Assert.Equal(before - TextWidth.Columns(" Copy needs an answer "), c.Bar.Viewport.Width);
            Assert.EndsWith("Copy needs an answer", top.TrimEnd());

            c.Workspace.Jobs.Cancel();
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job")) yield return tick;
            Row(c.App, 0);
            Assert.Equal(before, c.Bar.Viewport.Width);
        }
    }

    [Fact]
    public void The_status_fits_a_40_column_tab_row_at_the_right_end()
    {
        Run(
            root => Touch(System.IO.Path.Combine(root, "a.txt")),
            Steps,
            Asks((_, _) => { }),
            width: 40,
            height: 10);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(c.Browser, CopyOf("/src/a.txt", c.Root)));
            foreach (bool tick in UiScenario.Until(() => c.Workspace.Jobs.NeedsAnswer, "The question")) yield return tick;

            string top = Row(c.App, 0);
            Assert.Equal(40, top.Length);
            Assert.EndsWith(" Copy needs an answer ", top);
            Assert.True(c.Bar.Viewport.Width > 0);
            c.Workspace.Jobs.Cancel();
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job")) yield return tick;
        }
    }

    [Fact]
    public void Quit_with_a_copy_running_asks_then_stops_it_and_quits_only_after_it_has_ended()
    {
        bool stoppedSeen = false;
        Context? seen = null;
        Run(
            root => Touch(System.IO.Path.Combine(root, "a.txt")),
            Steps,
            (_, _, _, token) =>
            {
                token.WaitHandle.WaitOne();
                stoppedSeen = token.IsCancellationRequested;
                return new FileJobResult(0, 0, [], token.IsCancellationRequested, []);
            });

        IEnumerable<bool> Steps(Context c)
        {
            seen = c;
            c.Workspace.StopPrompt = (_, message, _) => { c.Stops.Add(message); return 0; };
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(c.Browser, CopyOf("/src/a.txt", c.Root)));
            yield return true;

            c.Workspace.Quit();
            Assert.Contains("Cancelling…", LastRow(c));
            for (int i = 0; i < 400; i++) yield return true;
        }

        Assert.NotNull(seen);
        Assert.Equal(["A copy is still running."], seen!.Stops);
        Assert.True(stoppedSeen);
        Assert.False(seen.Workspace.Jobs.IsRunning);
    }

    [Fact]
    public void Quit_while_a_question_is_pending_stops_the_job_with_a_cancel()
    {
        ConflictAnswer? answer = null;
        Context? seen = null;
        Run(
            root => Touch(System.IO.Path.Combine(root, "a.txt")),
            Steps,
            (_, host, _, _) =>
            {
                answer = host.Resolve(new FileConflict("/src/a.txt", "/dest/a.txt", false, true, 1, null, 1, null));
                return new FileJobResult(0, 0, [], true, []);
            });

        IEnumerable<bool> Steps(Context c)
        {
            seen = c;
            c.Workspace.StopPrompt = (_, message, _) => { c.Stops.Add(message); return 0; };
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(c.Browser, CopyOf("/src/a.txt", c.Root)));
            foreach (bool tick in UiScenario.Until(() => c.Workspace.Jobs.NeedsAnswer, "The question")) yield return tick;

            c.Workspace.Quit();
            for (int i = 0; i < 400; i++) yield return true;
        }

        Assert.NotNull(seen);
        Assert.Equal(["A copy is still running."], seen!.Stops);
        Assert.Equal(ConflictChoice.Cancel, answer!.Choice);
    }

    [Fact]
    public void A_job_that_ends_while_the_quit_question_is_open_does_not_hold_the_quit()
    {
        using var release = new ManualResetEventSlim();
        bool waited = false;
        Run(
            root => Touch(System.IO.Path.Combine(root, "a.txt")),
            Steps,
            (_, _, _, _) =>
            {
                release.Wait(TimeSpan.FromSeconds(10));
                return new FileJobResult(1, 0, [], false, []);
            });

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.StopPrompt = (_, _, _) =>
            {
                // The question is a dialog, and the job ends under it.
                using var question = new Dialog<bool>();
                release.Set();
                c.App.AddTimeout(TimeSpan.FromMilliseconds(10), () =>
                {
                    if (c.Workspace.Jobs.IsRunning) return true;
                    c.App.RequestStop(question);
                    return false;
                });
                c.App.Run(question);
                return 0;
            };
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(c.Browser,new FileJobRequest(FileJobKind.Copy, ["/src/a.txt"], c.Root)));
            yield return true;
            c.Workspace.Quit();
            waited = LastRow(c).Contains("Cancelling…");
            yield return true;
        }

        Assert.False(waited);
    }

    [Fact]
    public void A_question_that_waits_is_asked_again_after_a_declined_quit()
    {
        ConflictAnswer? answer = null;
        Run(
            root => Touch(System.IO.Path.Combine(root, "a.txt")),
            Steps,
            (_, host, _, _) =>
            {
                answer = host.Resolve(new FileConflict("/src/a.txt", "/dest/a.txt", false, true, 1, null, 1, null));
                return new FileJobResult(0, 1, [], false, []);
            });

        IEnumerable<bool> Steps(Context c)
        {
            int asked = 0;
            c.Workspace.ConflictPrompt = (_, answered) => { asked++; answered(new ConflictAnswer(ConflictChoice.Skip, false)); };
            c.Workspace.StopPrompt = (_, _, _) =>
            {
                // The question arrives while the quit is being decided.
                using var question = new Dialog<bool>();
                c.App.AddTimeout(TimeSpan.FromMilliseconds(10), () =>
                {
                    if (!c.Workspace.Jobs.NeedsAnswer) return true;
                    Assert.Equal(0, asked);
                    c.App.RequestStop(question);
                    return false;
                });
                c.App.Run(question);
                return 1;
            };
            c.Workspace.Browse();
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(c.Browser,new FileJobRequest(FileJobKind.Move, ["/src/a.txt"], c.Root)));
            c.Workspace.Quit();
            foreach (bool tick in UiScenario.Until(() => asked == 1, "The question")) yield return tick;
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job")) yield return tick;
        }

        Assert.Equal(ConflictChoice.Skip, answer!.Choice);
    }

    [Fact]
    public void Quit_that_is_declined_keeps_the_copy_running()
    {
        Context? seen = null;
        var release = new ManualResetEventSlim();
        Run(
            root => Touch(System.IO.Path.Combine(root, "a.txt")),
            Steps,
            (_, _, _, token) =>
            {
                release.Wait();
                return new FileJobResult(1, 0, [], token.IsCancellationRequested, []);
            });

        IEnumerable<bool> Steps(Context c)
        {
            seen = c;
            c.Workspace.StopPrompt = (_, message, _) => { c.Stops.Add(message); return 1; };
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(c.Browser, CopyOf("/src/a.txt", c.Root)));
            yield return true;

            c.Workspace.Quit();
            Assert.Equal(["A copy is still running."], c.Stops);
            Assert.True(c.Workspace.Jobs.IsRunning);
            release.Set();
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job")) yield return tick;
            foreach (bool tick in UiScenario.Until(() => LastRow(c).Contains("Copied"), "The summary")) yield return tick;
        }

        Assert.NotNull(seen);
    }

    [Fact]
    public void A_report_that_comes_due_under_a_dialog_is_shown_once_the_dialog_is_closed()
    {
        Run(
            root => Touch(System.IO.Path.Combine(root, "a.txt")),
            Steps,
            (_, _, _, _) => new FileJobResult(0, 0, [new FileJobError("/src/a.txt", "Cannot copy a.txt.")], false, []));

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            bool started = false;
            int ticksAfterEnd = 0;
            int shownWhileCovered = -1;
            using var cover = new Dialog<bool> { Title = "Covering", Width = 30, Height = 5 };

            // The job starts and ends while the dialog is on top, which keeps the report off the browser until the dialog is closed.
            c.App.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (!started)
                {
                    started = true;
                    Assert.True(((IBrowserHost)c.Workspace).StartFileJob(c.Browser, CopyOf("/src/a.txt", c.Root)));
                    return true;
                }

                if (c.Workspace.Jobs.IsRunning || ++ticksAfterEnd < 3) return true;
                shownWhileCovered = c.Problems.Count;
                c.App.RequestStop(cover);
                return false;
            });
            c.App.Run(cover);
            Assert.Equal(0, shownWhileCovered);

            foreach (bool tick in UiScenario.Until(() => c.Problems.Count == 1, "The report")) yield return tick;
            Assert.Equal("Copy problems", c.Problems[0].Title);
        }
    }

    [Fact]
    public void Disposing_the_workspace_during_a_question_stops_the_job_without_hanging()
    {
        bool finished = false;
        Run(
            root => Touch(System.IO.Path.Combine(root, "a.txt")),
            Steps,
            (_, host, _, _) =>
            {
                host.Resolve(new FileConflict("/src/a.txt", "/dest/a.txt", false, true, 1, null, 1, null));
                finished = true;
                return new FileJobResult(0, 0, [], true, []);
            });

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(c.Browser, CopyOf("/src/a.txt", c.Root)));
            foreach (bool tick in UiScenario.Until(() => c.Workspace.Jobs.NeedsAnswer, "The question")) yield return tick;
        }

        Assert.True(finished);
    }
}
