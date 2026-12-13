using Cfgedit.Core;
using Cfgedit.Tui;
using Logvu.Core.Config;
using Logvu.Tui;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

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
    private readonly FakeHost _host;
    private readonly List<TrustQuestion> _asked = [];
    private readonly List<LogSet> _sets = [];
    private bool _answer;
    private string? _savedText;

    public LogEditorFactoryTests()
    {
        _app = Application.Create();
        _app.Init("ansi");
        _host = new FakeHost(_app);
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

        IOException error = Assert.Throws<IOException>(() => Factory(set).Open(_host, missing, create: true));

        Assert.Equal(Path.GetFullPath(missing) + " does not exist.", error.Message);
    }

    [Fact]
    public void A_config_that_does_not_load_throws_its_message_without_the_F4_ending()
    {
        LogSet set = NewSet();
        string broken = Path.Combine(set.Folder, "broken.json");
        File.WriteAllText(broken, "{ not json");

        IOException error = Assert.Throws<IOException>(() => Factory(set).Open(_host, broken, create: false));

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

        IEditorSession? session = Factory(set).Open(_host, path, create: false);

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

        IEditorSession? first = factory.Open(_host, path, create: false);
        Assert.NotNull(first);
        Assert.True(File.Exists(marker));
        Assert.Single(_asked);
        first.Dispose();
        File.Delete(marker);

        IEditorSession? second = factory.Open(_host, path, create: false);
        Assert.NotNull(second);
        Assert.Single(_asked);
        Assert.True(File.Exists(marker));
        second.Dispose();
    }

    [Fact]
    public async Task A_hidden_session_reads_nothing_until_it_is_shown_and_then_catches_up()
    {
        LogSet set = NewSet();
        var session = (LogEditorSession)Factory(set).Open(_host, set.Config.ConfigPath, create: false)!;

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
        var session = (LogEditorSession)Factory(set).Open(_host, set.Config.ConfigPath, create: false)!;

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
        var session = (LogEditorSession)Factory(set).Open(_host, set.Config.ConfigPath, create: false)!;
        TimelineController before = session.Timeline;
        var changes = new List<int>();
        session.Changed += () => changes.Add(1);
        _savedText = File.ReadAllText(set.Config.ConfigPath);

        Assert.True(before.Window.NewKeyDownEvent(Key.F4));

        Assert.NotSame(before, session.Timeline);
        Assert.Equal(1, session.Revision);
        Assert.Single(changes);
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
        var session = (LogEditorSession)Factory(set).Open(_host, set.Config.ConfigPath, create: false)!;
        TimelineController before = session.Timeline;
        string marker = Path.Combine(set.Folder, "ran");
        _savedText = TrustFixtures.Config(marker);
        _answer = false;

        Assert.True(before.Window.NewKeyDownEvent(Key.F4));

        Assert.Single(_asked);
        Assert.Same(before, session.Timeline);
        Assert.Equal(0, session.Revision);
        Assert.False(File.Exists(marker));
        session.Dispose();
    }

    [Fact]
    public void Dispose_can_be_called_twice()
    {
        LogSet set = NewSet();
        IEditorSession session = Factory(set).Open(_host, set.Config.ConfigPath, create: false)!;

        session.Dispose();
        session.Dispose();
    }

    private LogSet NewSet(string minLevel = "any")
    {
        var set = new LogSet(5, minLevel);
        _sets.Add(set);
        return set;
    }

    private LogEditorFactory Factory(LogSet set) => new(new TrustedFolders(TrustStore(set)), Ask, Edit);

    private static string TrustStore(LogSet set) => Path.Combine(set.Folder, "trusted.json");

    private bool Ask(IApplication app, TrustQuestion question)
    {
        _asked.Add(question);
        return _answer;
    }

    private HostedEditResult Edit(IApplication app, string path, HostedEditorOptions options)
    {
        if (_savedText is null)
        {
            return new HostedEditResult(false);
        }

        File.WriteAllText(path, _savedText);
        return new HostedEditResult(true);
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
