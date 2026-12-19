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
/// Closing tabs whose sessions have running work (<see cref="IEditorRunningWork"/>) in the workspace: every session is asked first, the sessions
/// finish in turn, a job that holds the quit is waited for, and a refusal at any step releases the sessions that said yes, once each. The sessions
/// are fakes that record their calls in one log, in order.
/// </summary>
public sealed class WorkspaceRunningWorkTests
{
    private static readonly JobFunc HoldsUntilCancelled = (_, _, _, token) =>
    {
        token.WaitHandle.WaitOne();
        return new FileJobResult(0, 0, [], token.IsCancellationRequested, []);
    };

    private sealed class Running(string name, List<string> log) : IEditorSession, IEditorRunningWork
    {
        public View View { get; } = new TextField();
        public string Path => name;
        public bool IsDirty => false;
        public bool IsBusy => false;
        public long Revision => 0;
        public string? LossWarning => null;

        // The fake never changes, so nothing is raised.
        public event Action? Changed { add { } remove { } }

        // The answers the fake gives: whether it says yes to the close, and whether it finishes.
        public bool SayYes { get; set; } = true;
        public bool FinishResult { get; set; } = true;
        public bool Disposed { get; private set; }

        public bool PrepareToLeave() => true;
        public void Activate() { }
        public void Deactivate() { }
        public void Save(Action<bool> completed) => completed(true);
        public void Dispose()
        {
            Disposed = true;
            View.Dispose();
        }

        public bool AskToClose(string title)
        {
            log.Add($"ask {name} {title}");
            return SayYes;
        }

        public bool FinishClose()
        {
            log.Add($"finish {name}");
            return FinishResult;
        }

        public void CancelClose() => log.Add($"cancel {name}");
    }

    private sealed class Factory(List<string> log) : IEditorFactory
    {
        public string Id => "test";
        public string Name => "Test";
        public bool Matches(string path) => true;
        public List<Running> Opened { get; } = [];

        public IEditorSession Open(IEditorHost host, string path, FileCreation creation)
        {
            var session = new Running(System.IO.Path.GetFileNameWithoutExtension(path), log);
            Opened.Add(session);
            return session;
        }
    }

    // The application and the workspace of a run. The tabs are still open when the test has asserted: disposing the context disposes them.
    private sealed class Context : IDisposable
    {
        public required IApplication App { get; init; }
        public required Workspace Workspace { get; init; }
        public required Factory Factory { get; init; }
        public required List<string> Log { get; init; }
        public List<string> Stops { get; } = [];

        public Running Tab(string name) => Factory.Opened.Single(s => s.Path == name);

        public void Dispose()
        {
            Workspace.Dispose();
            App.Dispose();
        }
    }

    // Runs the steps on the UI loop of a workspace with the fake factory, and returns the context once the loop has ended. The job is the one the
    // workspace runs, or none. The quit question answers Stop unless a test changes it.
    private static Context Run(Func<Context, IEnumerable<bool>> steps, JobFunc? job = null)
    {
        var log = new List<string>();
        IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 25);
        var factory = new Factory(log);
        var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null, job);
        var context = new Context { App = app, Workspace = workspace, Factory = factory, Log = log };
        workspace.StopPrompt = (_, message, _) => { context.Stops.Add(message); return 0; };
        UiScenario.Run(app, workspace, () => steps(context));
        return context;
    }

    // The browser tab of a workspace, which starts the file jobs.
    private static BrowserView BrowserOf(View view) => Descendants(view).OfType<BrowserView>().Single();

    private static IEnumerable<View> Descendants(View view) => view.SubViews.SelectMany(child => new[] { child }.Concat(Descendants(child)));

    // Starts a copy whose job is the one the workspace was given.
    private static void StartJob(Context c) =>
        Assert.True(((IBrowserHost)c.Workspace).StartFileJob(BrowserOf(c.Workspace), new FileJobRequest(FileJobKind.Copy, ["/src/a.txt"], "/dest")));

    [Fact]
    public void Close_asks_the_running_work_with_Close_and_a_refusal_keeps_the_tab_and_selects_it()
    {
        using Context c = Run(Steps);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open("a.test"));
            Assert.True(c.Workspace.Open("b.test"));
            c.Tab("b").SayYes = false;

            c.Workspace.Close(c.Tab("b"));

            // The refusal stops nothing: the tab stays, selected, and the refusing session is not released a second time.
            Assert.Equal(["ask b Close"], c.Log);
            Assert.Same(c.Tab("b"), c.Workspace.Active);
            Assert.Equal(2, c.Workspace.Sessions.Count);
            yield break;
        }

        Assert.Equal(["ask b Close"], c.Log);
        Assert.False(c.Tab("b").Disposed);
    }

    [Fact]
    public void Close_of_a_session_that_says_yes_finishes_it_and_closes_its_tab()
    {
        using Context c = Run(Steps);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open("a.test"));
            Assert.True(c.Workspace.Open("b.test"));
            c.Workspace.Close(c.Tab("a"));
            yield break;
        }

        Assert.Equal(["ask a Close", "finish a"], c.Log);
        Assert.True(c.Tab("a").Disposed);
        Assert.False(c.Tab("b").Disposed);
        Assert.Same(c.Tab("b"), c.Workspace.Active);
    }

    [Fact]
    public void Quit_asks_every_running_session_before_any_is_finished()
    {
        using Context c = Run(Steps);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open("a.test"));
            Assert.True(c.Workspace.Open("b.test"));
            c.Workspace.Quit();
            yield break;
        }

        Assert.Equal(["ask a Quit", "ask b Quit", "finish a", "finish b"], c.Log);
        Assert.True(c.Tab("a").Disposed);
        Assert.True(c.Tab("b").Disposed);
        Assert.Empty(c.Stops);
    }

    [Fact]
    public void A_refusal_at_the_second_session_releases_the_first_once_and_selects_the_refusing_tab()
    {
        using Context c = Run(Steps);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open("a.test"));
            Assert.True(c.Workspace.Open("b.test"));
            Assert.True(c.Workspace.Open("c.test"));
            c.Tab("b").SayYes = false;
            c.Workspace.Quit();
            yield break;
        }

        Assert.Equal(["ask a Quit", "ask b Quit", "cancel a"], c.Log);
        Assert.False(c.Tab("a").Disposed);
        Assert.Same(c.Tab("b"), c.Workspace.Active);
        Assert.Equal(3, c.Workspace.Sessions.Count);
    }

    [Fact]
    public void Cancelling_the_quit_question_of_a_running_job_releases_every_session_that_said_yes()
    {
        using Context c = Run(Steps, HoldsUntilCancelled);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open("a.test"));
            Assert.True(c.Workspace.Open("b.test"));
            StartJob(c);
            c.Workspace.StopPrompt = (_, message, _) => { c.Stops.Add(message); return 1; };
            c.Workspace.Quit();

            // The job is not stopped by a cancelled quit, so it keeps running.
            Assert.True(c.Workspace.Jobs.IsRunning);
            yield break;
        }

        Assert.Equal(["ask a Quit", "ask b Quit", "cancel a", "cancel b"], c.Log);
        Assert.Equal(2, c.Workspace.Sessions.Count);
        Assert.Single(c.Stops);
    }

    [Fact]
    public void Esc_while_a_stopped_job_is_still_running_releases_the_sessions_and_the_job_ending_later_finishes_nothing()
    {
        using var release = new ManualResetEventSlim();
        using Context c = Run(Steps, (_, _, _, _) =>
        {
            release.Wait();
            return new FileJobResult(0, 0, [], true, []);
        });

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open("a.test"));
            Assert.True(c.Workspace.Open("b.test"));
            StartJob(c);
            c.Workspace.Quit();
            Assert.Contains("Cancelling…", Row(c));

            // Esc stops waiting for the job: the sessions are released, and the close is over.
            c.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            Assert.Equal(["ask a Quit", "ask b Quit", "cancel a", "cancel b"], c.Log);
            Assert.Equal(2, c.Workspace.Sessions.Count);

            release.Set();
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job")) yield return tick;
            for (int i = 0; i < 5; i++) yield return true;
        }

        Assert.Equal(["ask a Quit", "ask b Quit", "cancel a", "cancel b"], c.Log);
        Assert.Equal(2, c.Workspace.Sessions.Count);
    }

    [Fact]
    public void A_job_that_ends_after_the_stop_finishes_each_session_once_without_a_second_question()
    {
        using Context c = Run(Steps, HoldsUntilCancelled);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open("a.test"));
            Assert.True(c.Workspace.Open("b.test"));
            StartJob(c);
            c.Workspace.Quit();

            // The quit goes on when the job has ended, and the sessions finish then.
            for (int i = 0; i < 400; i++) yield return true;
        }

        Assert.Equal(["ask a Quit", "ask b Quit", "finish a", "finish b"], c.Log);
        Assert.Single(c.Stops);
        Assert.True(c.Tab("a").Disposed);
        Assert.True(c.Tab("b").Disposed);
    }

    [Fact]
    public void A_finish_that_keeps_its_tab_abandons_the_quit_and_releases_the_sessions_not_finished()
    {
        using Context c = Run(Steps);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open("a.test"));
            Assert.True(c.Workspace.Open("b.test"));
            c.Tab("a").FinishResult = false;
            c.Workspace.Quit();
            yield break;
        }

        Assert.Equal(["ask a Quit", "ask b Quit", "finish a", "cancel b"], c.Log);
        Assert.False(c.Tab("a").Disposed);
        Assert.False(c.Tab("b").Disposed);
        Assert.Same(c.Tab("a"), c.Workspace.Active);
        Assert.Equal(2, c.Workspace.Sessions.Count);
    }

    [Fact]
    public void Disposing_the_workspace_while_a_job_holds_the_quit_disposes_the_sessions_asked_without_releasing_them()
    {
        var log = new List<string>();
        using var release = new ManualResetEventSlim();
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 25);
        var factory = new Factory(log);
        var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null, (_, _, _, _) =>
        {
            release.Wait();
            return new FileJobResult(0, 0, [], true, []);
        });
        workspace.StopPrompt = (_, _, _) => 0;
        UiScenario.Run(app, workspace, Steps);

        IEnumerable<bool> Steps()
        {
            Assert.True(workspace.Open("a.test"));
            Assert.True(workspace.Open("b.test"));
            Assert.True(((IBrowserHost)workspace).StartFileJob(BrowserOf(workspace), new FileJobRequest(FileJobKind.Copy, ["/src/a.txt"], "/dest")));
            workspace.Quit();
            Assert.True(workspace.Jobs.IsRunning);

            // The job ends when it is released, so that the dispose does not wait for it. Its end is posted to the UI loop, which is still running.
            release.Set();
            workspace.Dispose();
            for (int i = 0; i < 5; i++) yield return true;
        }

        Assert.Equal(["ask a Quit", "ask b Quit"], log);
        Assert.All(factory.Opened, s => Assert.True(s.Disposed));
    }

    // The text of the screen's last row, as the driver holds it after a layout and draw.
    private static string Row(Context c)
    {
        c.App.LayoutAndDraw();
        int row = c.App.Screen.Height - 1;
        return string.Concat(Enumerable.Range(0, c.App.Screen.Width).Select(column => c.App.Driver!.Contents![row, column].Grapheme));
    }
}
