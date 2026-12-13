using System.Reflection;
using Cfgedit.Tui;
using Cmdr.Core.Config;
using Cmdr.Core.Session;
using Cmdr.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using CmdrSession = Cmdr.Core.Session.Session;

namespace Cmdr.Tests;

/// <summary>
/// The main window as a tab of an editor host: Ctrl+Q and Ctrl+O go to the host, the palette offers the host's browser, the window is done
/// through its callback instead of stopping the application, and it is hidden until it is activated. The dialogs are fakes, and nothing runs
/// except the commands that a test starts itself (Linux only).
/// </summary>
[Collection("Terminal GUI")]
public sealed class MainControllerHostedTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const int StopAndWait = 0;
    private const int Cancel = 2;

    [Fact]
    public void Ctrl_Q_goes_to_the_host_and_is_not_done()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var host = new FakeEditorHost(app);
        var asked = new List<string>();
        int done = 0;
        using MainController controller = Build(app, temp.Session, host, () => done++, Answer(asked, Cancel));

        Assert.True(controller.OnGlobalKey(Key.Q.WithCtrl));

        Assert.Equal(1, host.Quits);
        Assert.Equal(0, done);
        Assert.Empty(asked);
    }

    [Fact]
    public void Ctrl_O_goes_to_the_host_browser_and_is_not_done()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var host = new FakeEditorHost(app);
        int done = 0;
        using MainController controller = Build(app, temp.Session, host, () => done++, Answer(new List<string>(), Cancel));

        Assert.True(controller.OnGlobalKey(Key.O.WithCtrl));

        Assert.Equal(1, host.Browses);
        Assert.Equal(0, done);
    }

    [Fact]
    public void The_palette_offers_browse_files_for_Ctrl_O_only_when_hosted()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using MainController hosted = Build(app, temp.Session, new FakeEditorHost(app), () => { }, Answer(new List<string>(), Cancel));
        using MainController standalone = new(app, temp.Session);
        standalone.Build();

        IReadOnlyList<PaletteCommand> hostedCommands = PaletteCommands.Build(ActionStateOf(hosted));
        IReadOnlyList<PaletteCommand> standaloneCommands = PaletteCommands.Build(ActionStateOf(standalone));

        Assert.Contains(hostedCommands, command => command.Name == "Browse files" && command.KeyText == "^O");
        Assert.DoesNotContain(hostedCommands, command => command.Name == "Open config");
        Assert.Contains(standaloneCommands, command => command.Name == "Open config" && command.KeyText == "^O");
        Assert.DoesNotContain(standaloneCommands, command => command.Name == "Browse files");
    }

    [Fact]
    public void A_hosted_controller_is_hidden_until_it_is_activated()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using MainController controller = Build(app, temp.Session, new FakeEditorHost(app), () => { }, Answer(new List<string>(), Cancel));

        controller.Start();

        Assert.False(Active(controller));
        controller.Activate();
        Assert.True(Active(controller));
        controller.Deactivate();
        Assert.False(Active(controller));
    }

    [Fact]
    public void The_ticks_stay_scheduled_and_expire_no_message_while_hidden()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using MainController controller = Build(app, temp.Session, new FakeEditorHost(app), () => { }, Answer(new List<string>(), Cancel));
        controller.Activate();
        controller.Deactivate();
        Assert.True(controller.OnListKey(Key.N.WithCtrl));
        SetMessageUntil(controller, DateTimeOffset.UtcNow.AddSeconds(-1));

        Assert.True(Tick(controller, "OnFastTick"));
        Assert.True(Tick(controller, "OnSlowTick"));

        Assert.NotNull(Message(controller));
    }

    [Fact]
    public void A_message_set_while_hidden_is_shown_for_its_full_time_from_activation()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using MainController controller = Build(app, temp.Session, new FakeEditorHost(app), () => { }, Answer(new List<string>(), Cancel));
        controller.Activate();
        controller.Deactivate();
        Assert.True(controller.OnListKey(Key.N.WithCtrl));
        SetMessageUntil(controller, DateTimeOffset.UtcNow.AddSeconds(-1));
        Assert.True(Tick(controller, "OnFastTick"));

        controller.Activate();

        Assert.NotNull(Message(controller));
        Assert.True(MessageUntil(controller) >= DateTimeOffset.UtcNow.AddSeconds(4));
        SetMessageUntil(controller, DateTimeOffset.UtcNow.AddSeconds(-1));
        Assert.True(Tick(controller, "OnFastTick"));
        Assert.Null(Message(controller));
    }

    [Fact]
    public void An_input_listing_that_completes_while_hidden_runs_once_at_activation()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using MainController controller = Build(app, temp.Session, new FakeEditorHost(app), () => { }, Answer(new List<string>(), Cancel));
        var ran = new List<string>();
        Complete(controller, Listing(), "values", ran);

        Assert.Empty(ran);
        Assert.Equal(1, Deferred(controller));

        controller.Activate();

        Assert.Equal(new[] { "values" }, ran);
        Assert.Equal(0, Deferred(controller));
        controller.Deactivate();
        controller.Activate();
        Assert.Equal(new[] { "values" }, ran);
    }

    [Fact]
    public void A_held_listing_runs_once_when_the_close_and_the_hidden_state_have_both_ended()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using MainController controller = Build(app, temp.Session, new FakeEditorHost(app), () => { }, Answer(new List<string>(), Cancel));
        var ran = new List<string>();
        Assert.True(controller.AskToClose("Quit"));
        Complete(controller, Listing(), "values", ran);

        controller.CancelClose();

        Assert.Empty(ran);
        Assert.Equal(1, Deferred(controller));
        controller.Activate();
        Assert.Equal(new[] { "values" }, ran);
    }

    [Fact]
    public void Another_preparation_completes_while_hidden()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using MainController controller = Build(app, temp.Session, new FakeEditorHost(app), () => { }, Answer(new List<string>(), Cancel));
        var ran = new List<string>();

        Complete(controller, Activation(), "scripts", ran);

        Assert.Equal(new[] { "scripts" }, ran);
        Assert.Equal(0, Deferred(controller));
    }

    [Fact]
    public void While_a_close_is_asked_completions_are_held_until_it_finishes()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using MainController controller = Build(app, temp.Session, new FakeEditorHost(app), () => { }, Answer(new List<string>(), Cancel));
        controller.Activate();
        var ran = new List<string>();
        Assert.True(controller.AskToClose("Quit"));

        Complete(controller, Activation(), "scripts", ran);
        Assert.Empty(ran);
        Assert.Equal(1, Deferred(controller));

        // A committed finish cancels the preparations first, so the held completion reports the cancellation and starts nothing.
        Assert.True(controller.FinishClose());
        Assert.Empty(ran);
        Assert.Equal("Start cancelled", Message(controller));
        Assert.Equal(0, Deferred(controller));
    }

    [Fact]
    public void A_cancelled_close_releases_the_completions_it_held()
    {
        if (!OperatingSystem.IsLinux()) return;

        using TempSession temp = TempSession.Open(new GroupSpec { Name = "g", Items = { Sleeper("c") } });
        using IApplication app = Application.Create();
        app.Init("ansi");
        try
        {
            MainController? controller = null;
            var ran = new List<string>();

            // The preparation finishes while the question is open, as its background task would.
            var dialogs = new MainController.EditDialogs((_, _, _) =>
            {
                Complete(controller!, Activation(), "scripts", ran);
                Assert.Empty(ran);
                return Cancel;
            }, (_, _) => { });
            using MainController window = Build(app, temp.Session, new FakeEditorHost(app), () => { }, dialogs);
            controller = window;
            window.Activate();
            Assert.Null(temp.Session.Activate(temp.Session.AllEntries));

            Assert.False(window.AskToClose("Quit"));

            Assert.Equal(new[] { "scripts" }, ran);
            Assert.Equal(1, temp.Session.ActiveEntries.Count);
        }
        finally
        {
            EndAll(temp.Session);
        }
    }

    [Fact]
    public void A_committed_finish_cancels_the_preparations_first()
    {
        if (!OperatingSystem.IsLinux()) return;

        using TempSession temp = TempSession.Open(new GroupSpec { Name = "g", Items = { Sleeper("c") } });
        using IApplication app = Application.Create();
        app.Init("ansi");
        try
        {
            using MainController controller = Build(app, temp.Session, new FakeEditorHost(app), () => { }, Answer(new List<string>(), StopAndWait));
            controller.Activate();
            Assert.Null(temp.Session.Activate(temp.Session.AllEntries));
            var cancel = new CancellationTokenSource();
            Track(controller, Preparation(Activation(), cancel));

            Assert.True(controller.AskToClose("Quit"));
            Assert.True(controller.FinishClose());

            Assert.True(cancel.IsCancellationRequested);
            Assert.Empty(temp.Session.ActiveEntries);
        }
        finally
        {
            EndAll(temp.Session);
        }
    }

    [Fact]
    public void Saved_F4_loads_a_successor_and_is_done_without_stopping_the_application()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var edited = new List<string>();
        int done = 0;
        using MainController controller = Build(
            app,
            temp.Session,
            new FakeEditorHost(app),
            () => done++,
            Answer(new List<string>(), Cancel),
            (_, path, _) =>
            {
                edited.Add(path);
                return new HostedEditResult(true);
            });

        Assert.True(controller.OnGlobalKey(Key.F4));

        Assert.Equal(new[] { temp.Session.ConfigPath }, edited);
        Assert.Equal(1, done);
        Assert.NotNull(controller.Successor);
        controller.Successor.Dispose();
    }

    /// <summary>A window over the session, hosted by the fake host, with the fake dialogs and the given done callback.</summary>
    private static MainController Build(
        IApplication app,
        CmdrSession session,
        FakeEditorHost host,
        Action done,
        MainController.EditDialogs dialogs,
        Func<IApplication, string, HostedEditorOptions, HostedEditResult>? editFile = null)
    {
        var controller = new MainController(app, session, editFile, dialogs, pickConfig: null, host: host, done: done);
        controller.Build();
        controller.Start();
        return controller;
    }

    /// <summary>The dialogs of the close steps: every question is answered with <paramref name="button"/> and recorded.</summary>
    private static MainController.EditDialogs Answer(List<string> asked, int button) =>
        new((_, message, _) =>
        {
            asked.Add(message);
            return button;
        }, (_, _) => { });

    private static CommandSpec Sleeper(string name) => new() { Name = name, Program = "sleep", Args = new List<string> { "30" } };

    private static void EndAll(CmdrSession session)
    {
        session.ForceKillAll();
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (session.ActiveEntries.Count > 0 && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(20);
        }
    }

    private static ActionState ActionStateOf(MainController controller) =>
        (ActionState)typeof(MainController).GetMethod("CurrentActionState", Members)!.Invoke(controller, null)!;

    private static bool Active(MainController controller) => Field<bool>(controller, "_active");

    private static string? Message(MainController controller) => Field<string?>(controller, "_message");

    private static DateTimeOffset MessageUntil(MainController controller) => Field<DateTimeOffset>(controller, "_messageUntil");

    private static void SetMessageUntil(MainController controller, DateTimeOffset until) =>
        typeof(MainController).GetField("_messageUntil", Members)!.SetValue(controller, until);

    private static int Deferred(MainController controller) =>
        ((System.Collections.ICollection)Field<object>(controller, "_deferredCompletions")).Count;

    private static bool Tick(MainController controller, string name) =>
        (bool)typeof(MainController).GetMethod(name, Members)!.Invoke(controller, null)!;

    private static T Field<T>(MainController controller, string name) =>
        (T)typeof(MainController).GetField(name, Members)!.GetValue(controller)!;

    /// <summary>The preparation kinds of the controller, as its private enum has them.</summary>
    private static object Listing() => Kind("Listing");

    private static object Activation() => Kind("Activation");

    private static object Kind(string name) => Enum.Parse(typeof(MainController).GetNestedType("PreparationKind", Members)!, name);

    /// <summary>An environment script preparation or input listing in progress, as the controller records it: no commands, the given cancellation.</summary>
    private static object Preparation(object kind, CancellationTokenSource cancel)
    {
        Type type = typeof(MainController).GetNestedType("ActivePreparation", Members)!;
        return Activator.CreateInstance(type, kind, new List<CommandEntry>(), cancel)!;
    }

    /// <summary>Records a preparation in the controller's list, as a start in progress is recorded.</summary>
    private static void Track(MainController controller, object preparation) =>
        ((System.Collections.IList)Field<object>(controller, "_preparations")).Add(preparation);

    /// <summary>Delivers the completion of a preparation with the value, as the background task does, on the test's thread.</summary>
    private static void Complete(MainController controller, object kind, string value, List<string> ran)
    {
        object preparation = Preparation(kind, new CancellationTokenSource());
        Track(controller, preparation);
        typeof(MainController).GetMethod("CompletePreparation", Members)!
            .MakeGenericMethod(typeof(string))
            .Invoke(controller, [preparation, value, null, (Action<string>)ran.Add]);
    }
}
