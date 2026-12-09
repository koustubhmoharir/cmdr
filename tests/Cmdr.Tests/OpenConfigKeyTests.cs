using Cmdr.Core.Config;
using Cmdr.Core.Session;
using Cmdr.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using CmdrSession = Cmdr.Core.Session.Session;

namespace Cmdr.Tests;

/// <summary>
/// Ctrl+O in the main window: the close steps with the dialogs titled "Open", then the recent-configs picker, and what each picker outcome
/// does to the window. The dialogs and the picker are fakes, so no modal dialog is shown and no command runs.
/// </summary>
[Collection("Terminal GUI")]
public sealed class OpenConfigKeyTests
{
    [Fact]
    public void Ctrl_O_with_a_clean_session_and_nothing_running_calls_the_picker_once()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var dialogs = new FakeDialogs();
        var picker = new FakePicker(PickOutcome.Back, null);
        using MainController controller = Build(app, temp.Session, dialogs, picker);

        Assert.True(controller.OnGlobalKey(Key.O.WithCtrl));

        Assert.Equal(1, picker.Calls);
        Assert.Empty(dialogs.Questions);
        Assert.Null(controller.Successor);
    }

    [Fact]
    public void Ctrl_O_with_unsaved_changes_asks_under_the_title_Open_and_Cancel_shows_no_picker()
    {
        using TempSession temp = TempSession.Sample(SessionMode.Edit);
        using IApplication app = Application.Create();
        app.Init("ansi");
        var dialogs = new FakeDialogs { Answer = 2 };
        var picker = new FakePicker(PickOutcome.Chosen, null);
        using MainController controller = Build(app, temp.Session, dialogs, picker);
        temp.Session.AddCommand(temp.Session.AllGroups.First(), new CommandSpec { Name = "added", Program = "sh" });
        Assert.True(temp.Session.IsDirty);

        Assert.True(controller.OnGlobalKey(Key.O.WithCtrl));

        Assert.Equal(new[] { "Open" }, dialogs.Titles);
        Assert.Equal(0, picker.Calls);
        Assert.Null(controller.Successor);
    }

    [Fact]
    public void Back_in_the_picker_leaves_the_window_without_a_successor()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var picker = new FakePicker(PickOutcome.Back, null);
        using MainController controller = Build(app, temp.Session, new FakeDialogs(), picker);

        Assert.True(controller.OnGlobalKey(Key.O.WithCtrl));

        Assert.Equal(1, picker.Calls);
        Assert.Null(controller.Successor);
        Assert.Null(controller.SuccessorSelection);
    }

    [Fact]
    public void A_config_chosen_in_the_picker_becomes_the_successor_without_a_selection()
    {
        using TempSession temp = TempSession.Sample();
        using TempSession other = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var picker = new FakePicker(PickOutcome.Chosen, other.Session);
        using MainController controller = Build(app, temp.Session, new FakeDialogs(), picker);

        Assert.True(controller.OnGlobalKey(Key.O.WithCtrl));

        Assert.Equal(1, picker.Calls);
        Assert.Same(other.Session, controller.Successor);
        Assert.Null(controller.SuccessorSelection);
    }

    [Fact]
    public void Quit_in_the_picker_calls_the_picker_and_leaves_no_successor()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var picker = new FakePicker(PickOutcome.Quit, null);
        using MainController controller = Build(app, temp.Session, new FakeDialogs(), picker);

        Assert.True(controller.OnGlobalKey(Key.O.WithCtrl));

        Assert.Equal(1, picker.Calls);
        Assert.Null(controller.Successor);
    }

    [Fact]
    public void Ctrl_O_without_a_picker_is_handled_and_does_nothing()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var dialogs = new FakeDialogs();
        using MainController controller = Build(app, temp.Session, dialogs, picker: null);

        bool handled = controller.OnGlobalKey(Key.O.WithCtrl);

        Assert.True(handled);
        Assert.Empty(dialogs.Questions);
        Assert.Null(controller.Successor);
    }

    /// <summary>A window over the session with the fake dialogs and the fake picker (or none).</summary>
    private static MainController Build(IApplication app, CmdrSession session, FakeDialogs dialogs, FakePicker? picker)
    {
        Func<(PickOutcome Outcome, CmdrSession? Session)>? pick = picker is null ? null : picker.Pick;
        var controller = new MainController(app, session, editFile: null, dialogs.Dialogs, pick);
        controller.Build();
        return controller;
    }

    /// <summary>The picker the window calls. It counts the calls and returns the preset outcome.</summary>
    private sealed class FakePicker
    {
        private readonly PickOutcome _outcome;
        private readonly CmdrSession? _session;

        public FakePicker(PickOutcome outcome, CmdrSession? session)
        {
            _outcome = outcome;
            _session = session;
        }

        public int Calls { get; private set; }

        public (PickOutcome Outcome, CmdrSession? Session) Pick()
        {
            Calls++;
            return (_outcome, _session);
        }
    }

    /// <summary>The dialogs of the close steps: the titles and messages of the questions asked, and the answer to every question.</summary>
    private sealed class FakeDialogs
    {
        public List<string> Titles { get; } = new();

        public List<string> Questions { get; } = new();

        /// <summary>The index answered for every question, or null for cancelled.</summary>
        public int? Answer { get; init; }

        public MainController.EditDialogs Dialogs => new(Choose, ShowError);

        private int? Choose(string title, string message, string[] choices)
        {
            Titles.Add(title);
            Questions.Add(message);
            return Answer;
        }

        private void ShowError(string title, string message) => throw new InvalidOperationException($"Unexpected error: {title}: {message}");
    }
}
