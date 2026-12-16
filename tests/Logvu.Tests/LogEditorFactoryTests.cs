using Cfgedit.Core;
using Cfgedit.Tui;
using Logvu.Core.Config;
using Logvu.Tui;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Logvu.Tests;

/// <summary>
/// The logvu tab of an editor host: what the factory matches and how it fails, the question about a script on open, and a hosted session:
/// its keys, its store that waits until its tab is shown, and the reload after F4, which asks the question and swaps the timeline in the same
/// tab. The trust store is in the test's own folder, and the editor is a fake. Each test runs the application with the ANSI driver.
/// </summary>
[Collection("Terminal GUI")]
public sealed class LogEditorFactoryTests : IDisposable
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private readonly IApplication _app;
    private readonly FakeEditorHost _host;
    private readonly List<TrustQuestion> _asked = [];
    private readonly List<LogSet> _sets = [];
    private bool _answer;

    public LogEditorFactoryTests()
    {
        _app = Application.Create();
        _app.Init("ansi");
        _host = new FakeEditorHost(_app);
    }

    public void Dispose()
    {
        foreach (LogSet set in _sets)
        {
            set.Dispose();
        }

        _app.Dispose();
    }

    [Fact]
    public void Matches_a_logvu_config_by_its_schema_and_not_another_json_file_or_a_missing_one()
    {
        LogSet set = NewSet();
        var factory = Factory(set);
        string logvu = Path.Combine(set.Folder, "logvu-schema.json");
        File.WriteAllText(logvu, "{ \"$schema\": \"" + LogvuConfig.SchemaUri + "\" }");
        string other = Path.Combine(set.Folder, "other-schema.json");
        File.WriteAllText(other, "{ \"$schema\": \"https://example.test/other.schema.json\" }");

        Assert.Equal("logvu", factory.Id);
        Assert.Equal("Logs (logvu)", factory.Name);
        Assert.True(factory.Matches(logvu));
        Assert.False(factory.Matches(other));
        Assert.False(factory.Matches(Path.Combine(set.Folder, "missing.json")));
    }

    [Fact]
    public void Creating_a_config_is_refused_with_the_path_when_there_is_no_file()
    {
        LogSet set = NewSet();
        string missing = Path.Combine(set.Folder, "missing.json");

        IOException error = Assert.Throws<IOException>(() => Factory(set).Open(_host, missing, creation: FileCreation.Ask));

        Assert.Equal(Path.GetFullPath(missing) + " does not exist.", error.Message);
    }

    [Fact]
    public void A_confirmed_new_config_is_refused_with_the_path_as_well_since_logvu_cannot_create_one()
    {
        LogSet set = NewSet();
        string missing = Path.Combine(set.Folder, "missing.json");

        IOException error = Assert.Throws<IOException>(() => Factory(set).Open(_host, missing, creation: FileCreation.Confirmed));

        Assert.Equal(Path.GetFullPath(missing) + " does not exist.", error.Message);
    }

    [Fact]
    public void A_config_that_does_not_load_throws_its_message_without_the_F4_ending()
    {
        LogSet set = NewSet();
        string broken = Path.Combine(set.Folder, "broken.json");
        File.WriteAllText(broken, "{ not json");

        IOException error = Assert.Throws<IOException>(() => Factory(set).Open(_host, broken, creation: FileCreation.None));

        Assert.StartsWith("Malformed JSON in '", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("F4", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_declined_script_question_gives_no_session_runs_nothing_and_stores_nothing()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        LogSet set = NewSet();
        string marker = Path.Combine(set.Folder, "ran");
        string path = Path.Combine(set.Folder, "scripted.json");
        File.WriteAllText(path, TrustFixtures.Config(marker));
        _answer = false;

        IEditorSession? session = Factory(set).Open(_host, path, creation: FileCreation.None);

        Assert.Null(session);
        Assert.Single(_asked);
        Assert.False(File.Exists(marker));
        Assert.False(File.Exists(TrustStore(set)));
    }

    [Fact]
    public void A_trusted_script_runs_on_open_and_the_next_open_does_not_ask()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        LogSet set = NewSet();
        string marker = Path.Combine(set.Folder, "ran");
        string path = Path.Combine(set.Folder, "scripted.json");
        File.WriteAllText(path, TrustFixtures.Config(marker));
        _answer = true;
        var factory = Factory(set);

        IEditorSession? first = factory.Open(_host, path, creation: FileCreation.None);
        Assert.NotNull(first);
        Assert.True(File.Exists(marker));
        Assert.Single(_asked);
        first.Dispose();
        File.Delete(marker);

        IEditorSession? second = factory.Open(_host, path, creation: FileCreation.None);
        Assert.NotNull(second);
        Assert.Single(_asked);
        Assert.True(File.Exists(marker));
        second.Dispose();
    }

    [Fact]
    public async Task A_hidden_session_reads_nothing_until_it_is_shown_and_then_catches_up()
    {
        LogSet set = NewSet();
        var session = (LogEditorSession)Factory(set).Open(_host, set.Config.ConfigPath, creation: FileCreation.None)!;

        await Task.Delay(TimeSpan.FromMilliseconds(300));
        Assert.Empty((await session.Store.ReadNewestAsync(100, null, null, CancellationToken.None)).Rows);

        session.Activate();
        await WaitUntil(async () => (await session.Store.ReadNewestAsync(100, null, null, CancellationToken.None)).Rows.Count > 0, "the rows after the activation");
        session.Dispose();
    }

    [Fact]
    public void A_hosted_session_sends_Ctrl_Q_to_the_host_and_Ctrl_O_browses_and_its_hint_says_so()
    {
        LogSet set = NewSet();
        var session = (LogEditorSession)Factory(set).Open(_host, set.Config.ConfigPath, creation: FileCreation.None)!;

        Assert.True(session.Timeline.Window.NewKeyDownEvent(Key.Q.WithCtrl));
        Assert.True(session.Timeline.Window.NewKeyDownEvent(Key.O.WithCtrl));

        Assert.Equal(1, _host.Quits);
        Assert.Equal(1, _host.Browses);
        Assert.Contains("^O Browse", session.Timeline.StatusHints, StringComparison.Ordinal);
        Assert.DoesNotContain("^O Open", session.Timeline.StatusHints, StringComparison.Ordinal);
        session.Dispose();
    }

    [Fact]
    public void F4_saves_and_reloads_the_config_into_the_same_tab_carrying_the_filter()
    {
        LogSet set = NewSet("warning");
        var session = (LogEditorSession)Factory(set).Open(_host, set.Config.ConfigPath, creation: FileCreation.None)!;
        TimelineController before = session.Timeline;
        var changes = new List<int>();
        session.Changed += () => changes.Add(1);

        Assert.True(before.Window.NewKeyDownEvent(Key.F4));
        Assert.NotNull(session.Editor.Session);
        Assert.True(SaveEditor(session));
        long revision = session.Revision;
        session.Editor.Leave();

        Assert.NotSame(before, session.Timeline);
        Assert.Null(session.Editor.Session);
        Assert.True(session.Revision > revision);
        Assert.NotEmpty(changes);
        Assert.Equal(0, _host.Quits);
        Assert.Contains(session.Timeline.Window, session.View.SubViews);
        Assert.Equal(before.Filter?.MinLevel, session.Timeline.Filter?.MinLevel);
        Assert.NotNull(session.Timeline.Filter);
        session.Dispose();
    }

    [Fact]
    public void The_reload_after_F4_asks_the_question_for_a_script_and_a_declined_one_keeps_the_tab_as_it_was()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        LogSet set = NewSet();
        var session = (LogEditorSession)Factory(set).Open(_host, set.Config.ConfigPath, creation: FileCreation.None)!;
        TimelineController before = session.Timeline;
        string marker = Path.Combine(set.Folder, "ran");
        _answer = false;

        Assert.True(before.Window.NewKeyDownEvent(Key.F4));
        Assert.True(SaveEditor(session));

        // The saved config is the one with the script: the file is written as the editor's save left it, with the script in it.
        File.WriteAllText(set.Config.ConfigPath, TrustFixtures.Config(marker));
        session.Editor.Leave();

        Assert.Single(_asked);
        Assert.Same(before, session.Timeline);
        Assert.Null(session.Editor.Session);
        Assert.False(File.Exists(marker));
        session.Dispose();
    }

    [Fact]
    public void Dispose_can_be_called_twice()
    {
        LogSet set = NewSet();
        IEditorSession session = Factory(set).Open(_host, set.Config.ConfigPath, creation: FileCreation.None)!;

        session.Dispose();
        session.Dispose();
    }

    [Fact]
    public void While_the_editor_is_open_IsDirty_SavePath_and_Save_are_the_editors()
    {
        LogSet set = NewSet();
        var session = (LogEditorSession)Factory(set).Open(_host, set.Config.ConfigPath, creation: FileCreation.None)!;
        Assert.True(session.Timeline.Window.NewKeyDownEvent(Key.F4));
        IEditorSession editor = session.Editor.Session!;
        Assert.False(session.IsDirty);
        Assert.Equal(set.Config.ConfigPath, session.SavePath);

        // The first value of the config's document is made dirty in the editor: the tab is dirty, and it saves the editor's file.
        editor.View.NewKeyDownEvent(Key.CursorDown);
        editor.View.NewKeyDownEvent(Key.Enter);
        editor.View.NewKeyDownEvent(new Key('x'));
        editor.View.NewKeyDownEvent(Key.Enter);

        Assert.True(editor.IsDirty);
        Assert.True(session.IsDirty);
        Assert.Equal(set.Config.ConfigPath, session.SavePath);
        Assert.True(SaveEditor(session));
        Assert.False(session.IsDirty);
        session.Dispose();
    }

    [Fact]
    public void F4_saved_edit_whose_reload_fails_shows_the_error_and_keeps_the_timeline()
    {
        LogSet set = NewSet();
        var session = (LogEditorSession)Factory(set).Open(_host, set.Config.ConfigPath, creation: FileCreation.None)!;
        TimelineController before = session.Timeline;
        Assert.True(before.Window.NewKeyDownEvent(Key.F4));
        Assert.True(SaveEditor(session));
        File.WriteAllText(set.Config.ConfigPath, "{ not json");
        using var error = new AnswerDialog(_host.App, "Configuration", "OK");

        session.Editor.Leave();

        Assert.True(error.Answered);
        Assert.Same(before, session.Timeline);
        Assert.Null(session.Editor.Session);
        session.Dispose();
    }

    /// <summary>
    /// Answers the next message dialog titled <paramref name="title"/> with the button labelled <paramref name="button"/>. The watch runs in the
    /// dialog's loop, so it is started before the call that shows the dialog.
    /// </summary>
    private sealed class AnswerDialog : IDisposable
    {
        private readonly IApplication _app;
        private readonly object? _timer;

        public AnswerDialog(IApplication app, string title, string button)
        {
            _app = app;
            _timer = app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (Answered || app.TopRunnableView is not Dialog<int> dialog || dialog.Title != title)
                {
                    return true;
                }

                Answered = true;
                dialog.Buttons.Single(b => b.Text.TrimStart('_') == button).InvokeCommand(Command.Accept);
                return false;
            });
        }

        public bool Answered { get; private set; }

        public void Dispose()
        {
            if (_timer is not null)
            {
                _app.RemoveTimeout(_timer);
            }
        }
    }

    private LogSet NewSet(string minLevel = "any")
    {
        var set = new LogSet(5, minLevel);
        _sets.Add(set);
        return set;
    }

    private LogEditorFactory Factory(LogSet set) => new(new TrustedFolders(TrustStore(set)), Ask);

    private static string TrustStore(LogSet set) => Path.Combine(set.Folder, "trusted.json");

    private void Ask(IApplication app, View? from, TrustQuestion question, Action<bool> answered)
    {
        _asked.Add(question);
        answered(_answer);
    }

    // Saves the open editor of the session, and returns whether the save succeeded.
    private static bool SaveEditor(LogEditorSession session)
    {
        bool saved = false;
        session.Editor.Session!.Save(ok => saved = ok);
        return saved;
    }

    private static async Task WaitUntil(Func<Task<bool>> condition, string because)
    {
        DateTime deadline = DateTime.UtcNow + Bound;
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Timed out waiting for {because}.");
            }

            await Task.Delay(10);
        }
    }
}
