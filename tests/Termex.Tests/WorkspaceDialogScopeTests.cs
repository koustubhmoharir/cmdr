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
/// The workspace's tabs as dialog scopes: a question that a document opens is hosted in its tab, so the other tabs stay switchable while it is open,
/// and closing, quitting or disposing the workspace settles it. A hidden tab falls back to an application-modal dialog.
/// </summary>
public sealed class WorkspaceDialogScopeTests
{
    private sealed class Factory(IApplication app) : IEditorFactory
    {
        public string Id => "test";
        public string Name => "Test";
        public bool Matches(string path) => true;
        public List<Session> Opened { get; } = [];
        public IEditorSession Open(IEditorHost host, string path, FileCreation creation)
        {
            var session = new Session(app, path);
            Opened.Add(session);
            return session;
        }
    }

    // A document whose view takes the focus. Ask opens a choice over the document's tab, as a document's own question does.
    private sealed class Session(IApplication app, string path) : IEditorSession
    {
        public View View { get; } = new View { CanFocus = true };
        public string Path => path;
        public string SavePath => path;
        public bool IsDirty { get; set; }
        public bool IsBusy => false;
        public long Revision => 0;
        public string? LossWarning => null;
        public bool Disposed { get; private set; }
        public List<int?> Answers { get; } = [];
        public event Action? Changed;
        public bool PrepareToLeave() => true;
        public void Activate() { }
        public void Deactivate() { }
        public void Save(Action<bool> completed) => completed(true);
        public void Dispose() { Disposed = true; View.Dispose(); }
        public void Notify() => Changed?.Invoke();

        public void Ask() => Confirm.Choose(app, View, "Question", "Keep it?", ["_Yes", "_No"], Answers.Add);
    }

    // Runs the body on the UI loop, and rethrows what it threw. The body may run dialogs that block until they are answered.
    private static void RunWith(IApplication app, Workspace workspace, Action body)
    {
        Exception? error = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
        {
            try { body(); }
            catch (Exception ex) { error = ex; }
            finally { app.RequestStop(workspace); }
            return false;
        });
        app.Run(workspace);
        if (error != null) throw error;
    }

    private static void Press(IApplication app, Key key) => app.Keyboard.RaiseKeyDownEvent(key);

    // Clicks the tab of a document by its name in the tab row.
    private static void ClickTab(IApplication app, string name) =>
        app.Mouse.RaiseMouseEvent(new Mouse
        {
            Flags = MouseFlags.LeftButtonClicked,
            ScreenPosition = new System.Drawing.Point(UiScenario.Row(app, 0).IndexOf(name, StringComparison.Ordinal) + 1, 0),
        });

    private static IEnumerable<View> Descendants(View view) =>
        view.SubViews.SelectMany(child => new[] { child }.Concat(Descendants(child)));

    [Fact]
    public void A_question_of_a_document_is_hosted_in_its_tab_and_its_answer_arrives_in_the_callback()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 25);
        var factory = new Factory(app);
        using var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null);
        UiScenario.Run(app, workspace, Steps);

        IEnumerable<bool> Steps()
        {
            Assert.True(workspace.Open("one.test"));
            Session one = factory.Opened[0];
            one.Ask();
            DialogScope scope = DialogScope.Of(one.View)!;
            Assert.Same(workspace, app.TopRunnableView);
            Assert.NotNull(scope.TopDialog);
            Assert.True(scope.TopDialog!.HasFocus, $"Focus is on {one.View.MostFocused?.GetType().Name ?? "nothing"} {one.View.MostFocused?.Text}");
            Assert.Empty(one.Answers);

            Press(app, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => one.Answers.Count == 1, "The answer")) yield return tick;
            Assert.Equal(0, one.Answers[0]);
            Assert.False(scope.HasOpenDialog);
        }
    }

    [Fact]
    public void Ctrl_PgUp_and_Ctrl_PgDn_switch_tabs_while_the_question_is_open_and_its_tab_comes_back_with_the_focus_in_it()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 25);
        var factory = new Factory(app);
        using var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null);
        UiScenario.Run(app, workspace, Steps);

        IEnumerable<bool> Steps()
        {
            Assert.True(workspace.Open("one.test"));
            Assert.True(workspace.Open("two.test"));
            Session one = factory.Opened[0];
            Session two = factory.Opened[1];
            Press(app, Key.PageUp.WithCtrl);
            Assert.Same(one, workspace.Active);
            one.Ask();
            DialogScope scope = DialogScope.Of(one.View)!;
            View dialog = scope.TopDialog!;

            Press(app, Key.PageDown.WithCtrl);
            Assert.Same(two, workspace.Active);
            Assert.False(one.View.Visible);
            Assert.True(scope.HasOpenDialog);

            Press(app, Key.PageUp.WithCtrl);
            Press(app, Key.PageUp.WithCtrl);
            Assert.Null(workspace.Active);
            Assert.False(one.View.Visible);

            Press(app, Key.PageDown.WithCtrl);
            Assert.Same(one, workspace.Active);
            Assert.True(one.View.Visible);
            Assert.Same(dialog, scope.TopDialog);
            Assert.True(dialog.HasFocus, $"Focus is on {one.View.MostFocused?.GetType().Name ?? "nothing"} {one.View.MostFocused?.Text}");

            Press(app, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => one.Answers.Count == 1, "The answer")) yield return tick;
            Assert.Equal(0, one.Answers[0]);
        }
    }

    [Fact]
    public void A_click_on_another_tab_switches_while_the_question_is_open()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 25);
        var factory = new Factory(app);
        using var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null);
        UiScenario.Run(app, workspace, Steps);

        IEnumerable<bool> Steps()
        {
            Assert.True(workspace.Open("one.test"));
            Assert.True(workspace.Open("two.test"));
            Session one = factory.Opened[0];
            Session two = factory.Opened[1];
            Press(app, Key.PageUp.WithCtrl);
            one.Ask();
            DialogScope scope = DialogScope.Of(one.View)!;

            ClickTab(app, "two.test");
            Assert.Same(two, workspace.Active);
            Assert.False(one.View.Visible);
            Assert.True(scope.HasOpenDialog);

            ClickTab(app, "one.test");
            Assert.Same(one, workspace.Active);
            Press(app, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => one.Answers.Count == 1, "The answer")) yield return tick;
            Assert.Equal(0, one.Answers[0]);
        }
    }

    [Fact]
    public void Ctrl_F4_on_a_tab_with_an_open_question_cancels_it_and_then_closes_the_clean_tab()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 25);
        var factory = new Factory(app);
        using var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null);
        RunWith(app, workspace, () =>
        {
            Assert.True(workspace.Open("one.test"));
            Session one = factory.Opened[0];
            one.Ask();
            Press(app, Key.F4.WithCtrl);

            Assert.Single(one.Answers);
            Assert.Null(one.Answers[0]);
            Assert.Empty(workspace.Sessions);
            Assert.True(one.Disposed);
        });
    }

    [Fact]
    public void Ctrl_F4_on_a_dirty_tab_cancels_its_question_and_then_asks_about_the_document_as_before()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 25);
        var factory = new Factory(app);
        using var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null);
        RunWith(app, workspace, () =>
        {
            Assert.True(workspace.Open("one.test"));
            Session one = factory.Opened[0];
            one.IsDirty = true;
            one.Ask();

            // The close question is application-modal, so it is the top runnable while it is open. It is cancelled with Esc.
            string? title = null;
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (app.TopRunnableView is not Dialog dialog) return true;
                title = dialog.Title;
                Press(app, Key.Esc);
                return false;
            });
            Press(app, Key.F4.WithCtrl);

            Assert.Single(one.Answers);
            Assert.Null(one.Answers[0]);
            Assert.Equal("Close document", title);
            Assert.Same(one, workspace.Active);
            Assert.False(one.Disposed);
            Assert.Single(workspace.Sessions);
        });
    }

    [Fact]
    public void Quit_cancels_a_question_open_in_a_background_tab_and_stops_the_workspace()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 25);
        var factory = new Factory(app);
        using var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null);
        RunWith(app, workspace, () =>
        {
            Assert.True(workspace.Open("one.test"));
            Session one = factory.Opened[0];
            one.Ask();
            Assert.True(workspace.Open("two.test"));
            Assert.False(one.View.Visible);
            Assert.True(DialogScope.Of(one.View)!.HasOpenDialog);

            Press(app, Key.Q.WithCtrl);

            Assert.Single(one.Answers);
            Assert.Null(one.Answers[0]);
            Assert.Empty(workspace.Sessions);
        });
    }

    [Fact]
    public void A_question_asked_while_the_tab_is_hidden_is_application_modal_and_the_workspace_stays_on_top()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 25);
        var factory = new Factory(app);
        using var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null);
        RunWith(app, workspace, () =>
        {
            Assert.True(workspace.Open("one.test"));
            Assert.True(workspace.Open("two.test"));
            Session one = factory.Opened[0];

            // The dialog is run with app.Run, so it is the top runnable while it is open. It is answered with Enter.
            bool shownAsTop = false;
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (app.TopRunnableView is not Dialog) return true;
                shownAsTop = true;
                Press(app, Key.Enter);
                return false;
            });
            one.Ask();

            Assert.True(shownAsTop);
            Assert.Single(one.Answers);
            Assert.Equal(0, one.Answers[0]);
            Assert.Same(workspace, app.TopRunnableView);
            Assert.False(DialogScope.Of(one.View)!.HasOpenDialog);
        });
    }

    [Fact]
    public void A_job_question_waits_while_a_question_is_open_over_the_browser_and_is_asked_after_it_is_answered()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 25);
        var factory = new Factory(app);
        JobFunc job = (_, host, _, token) =>
        {
            var conflict = new FileConflict("/src/a.txt", "/dest/a.txt", false, true, 1, null, 1, null);
            ConflictAnswer answer = host.Resolve(conflict);
            return new FileJobResult(answer.Choice == ConflictChoice.Skip ? 0 : 1, 0, [], token.IsCancellationRequested, []);
        };
        using var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null, job);
        var asked = new List<string>();
        workspace.ConflictPrompt = (conflict, answered) => { asked.Add(conflict.Target); answered(new ConflictAnswer(ConflictChoice.Skip, false)); };
        UiScenario.Run(app, workspace, Steps);

        IEnumerable<bool> Steps()
        {
            workspace.Browse();
            var browser = Descendants(workspace).OfType<BrowserView>().Single();
            var answers = new List<int?>();
            Confirm.Choose(app, browser, "Question", "Keep it?", ["_Yes", "_No"], answers.Add);
            DialogScope scope = DialogScope.Of(browser)!;
            Assert.True(scope.HasOpenDialog);

            Assert.True(((IBrowserHost)workspace).StartFileJob(browser, new FileJobRequest(FileJobKind.Copy, ["/src/a.txt"], "/dest")));
            foreach (bool tick in UiScenario.Until(() => workspace.Jobs.NeedsAnswer, "The question")) yield return tick;

            // Several passes of the recheck timer go by while the dialog is open: the question is not asked over it.
            for (int i = 0; i < 40; i++) yield return true;
            Assert.Empty(asked);
            Assert.Empty(answers);
            Assert.True(workspace.Jobs.NeedsAnswer);

            Press(app, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => answers.Count == 1, "The answer")) yield return tick;
            Assert.Equal(0, answers[0]);
            foreach (bool tick in UiScenario.Until(() => asked.Count == 1, "The question after the dialog")) yield return tick;
            foreach (bool tick in UiScenario.Until(() => !workspace.Jobs.IsRunning, "The job")) yield return tick;
            Assert.Single(asked);
            Assert.False(scope.HasOpenDialog);
        }
    }
}
