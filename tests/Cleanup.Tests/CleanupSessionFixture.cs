using System.Collections.Concurrent;
using Cleanup.Core;
using Cleanup.Core.Config;
using Cleanup.Core.Scan;
using Cleanup.Core.Tests;
using Cleanup.Tui;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cleanup.Tests;

/// <summary>
/// A host of the tests: it counts nothing and stops nothing, and it has the files of its open documents, which the deletion keeps. It is an
/// <see cref="IEditorHostFiles"/>, so the tab can show a path in it.
/// </summary>
internal sealed class FakeCleanupHost(IApplication app) : IEditorHost, IEditorHostFiles
{
    public IApplication App { get; } = app;

    /// <summary>The paths of the documents the host has open.</summary>
    public List<string> Open { get; } = [];

    /// <summary>The paths the tab asked to show, in order.</summary>
    public List<string> Revealed { get; } = [];

    IReadOnlyList<string> IEditorHostFiles.OpenFiles => Open;

    void IEditorHostFiles.Reveal(string path) => Revealed.Add(path);

    public void Browse()
    {
    }

    public void Quit()
    {
    }

    public void Close(IEditorSession session)
    {
    }

    public void Navigate(string path, string? fragment)
    {
    }

    public void History(bool forward)
    {
    }
}

/// <summary>A host without the files: the tab cannot show a path in it.</summary>
internal sealed class PlainCleanupHost(IApplication app) : IEditorHost
{
    public IApplication App { get; } = app;

    public void Browse()
    {
    }

    public void Quit()
    {
    }

    public void Close(IEditorSession session)
    {
    }

    public void Navigate(string path, string? fragment)
    {
    }

    public void History(bool forward)
    {
    }
}

/// <summary>
/// The platform of a test, which is the world's, except that looking into an item (<see cref="InUse"/>) waits for <see cref="Gate"/> while it
/// is held. It holds a check open at a known point, so that a test can stop it there.
/// </summary>
internal sealed class GatedCleanupPlatform(ICleanupPlatform inner) : ICleanupPlatform
{
    private readonly ManualResetEventSlim _gate = new(initialState: true);

    /// <summary>Set while looking into an item is allowed; reset to hold the check.</summary>
    public ManualResetEventSlim Gate => _gate;

    /// <summary>How many looks reached the gate, so that a test knows the check is held there.</summary>
    public int Entered;

    public PlatformKind Kind => inner.Kind;
    public bool IsSupported => inner.IsSupported;
    public string HomeFolder => inner.HomeFolder;
    public string TempFolder => inner.TempFolder;
    public string UserToken => inner.UserToken;
    public bool RunsElevated => inner.RunsElevated;
    public int UncheckedProcesses => inner.UncheckedProcesses;

    public bool BelongsToCurrentUser(string path) => inner.BelongsToCurrentUser(path);

    public InUseAnswer InUse(string path)
    {
        Interlocked.Increment(ref Entered);
        _gate.Wait();
        return inner.InUse(path);
    }

    public bool IsProcessRunning(int processId) => inner.IsProcessRunning(processId);

    public string? DeviceOf(string path) => inner.DeviceOf(path);

    public Shared.Core.TreeUsageReport Measure(string path, Func<string, bool>? onEntry, CancellationToken cancellation) =>
        inner.Measure(path, onEntry, cancellation);
}

/// <summary>
/// A cleanup tab over a temporary world, made by the factory the way termex makes it. The UI-thread work of the tab (the results of a check and of a
/// deletion) is queued, and <see cref="Pump"/> runs it on the test's thread, so that a test decides when each result arrives. Questions are answered
/// by the test: with <see cref="AutoAnswer"/> at once, else held in <see cref="Pending"/>.
/// </summary>
internal sealed class CleanupSessionFixture : IDisposable
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    private readonly IApplication _app;
    private readonly List<CleanupSession> _sessions = [];
    private readonly ConcurrentQueue<Action> _queue = new();
    private readonly CleanupWorld _world = new();
    private readonly GatedCleanupPlatform _gated;
    private readonly CleanupEditorFactory _factory;

    public CleanupSessionFixture()
    {
        _app = Application.Create();
        _app.Init("ansi");
        _gated = new GatedCleanupPlatform(_world.Platform);
        _factory = new CleanupEditorFactory(EnvironmentFor, Now);
        Host = new FakeCleanupHost(_app);
    }

    // The clock of the tabs and of the checks: the world's, unless a test sets another.
    private DateTime Now() => Clock?.Invoke() ?? _world.Now;

    /// <summary>The temporary world the tab scans and deletes in.</summary>
    public CleanupWorld World => _world;

    /// <summary>The config file of the world.</summary>
    public string ConfigPath => Path.Combine(_world.Root, "cleanup.json");

    /// <summary>The host of the tab.</summary>
    public FakeCleanupHost Host { get; }

    /// <summary>The platform of every check of the fixture. Its gate holds a check when reset.</summary>
    public GatedCleanupPlatform Gated => _gated;

    /// <summary>Every question asked, with its title, message and buttons.</summary>
    public List<(string Title, string Message, string[] Choices)> Asked { get; } = [];

    /// <summary>The answer to every question, by its buttons, or null to hold the question in <see cref="Pending"/>.</summary>
    public Func<string[], int?>? AutoAnswer { get; set; }

    /// <summary>The callback of the last question held by <see cref="AutoAnswer"/> being null.</summary>
    public Action<int?>? Pending { get; set; }

    /// <summary>The answers of the questions asked application-modally (<see cref="CleanupSession.AskNow"/>), in order.</summary>
    public Queue<int?> NowAnswers { get; } = new();

    /// <summary>The messages the tab reported as errors instead of showing them.</summary>
    public List<string> Reports { get; } = [];

    /// <summary>The clock of the tabs, which is the world's unless a test sets another one.</summary>
    public Func<DateTime>? Clock { get; set; }

    /// <summary>Writes the config file of the world.</summary>
    public void WriteConfig(string text) => File.WriteAllText(ConfigPath, text);

    /// <summary>A config that selects or unselects the goBuildTemp category, with the schema and the version.</summary>
    public static string ConfigSelecting(bool selected) =>
        "{\n  \"$schema\": \"" + CleanupConfig.SchemaUri + "\",\n  \"version\": 1,\n  \"categories\": { \"goBuildTemp\": { \"selected\": " +
        (selected ? "true" : "false") + " } }\n}\n";

    /// <summary>
    /// Opens the tab over the config of the world, with the fixture's hooks. A missing file gives the defaults, as the creation says (Ask by default),
    /// and nothing is written.
    /// </summary>
    public CleanupSession Open(FileCreation creation = FileCreation.Ask)
    {
        var session = (CleanupSession)_factory.Open(Host, ConfigPath, creation)!;
        Hook(session);
        _sessions.Add(session);
        return session;
    }

    /// <summary>Opens the tab over a file of the world's folder, for the tests that need another path.</summary>
    public CleanupSession OpenAt(string path, FileCreation creation = FileCreation.None)
    {
        var session = (CleanupSession)_factory.Open(Host, path, creation)!;
        Hook(session);
        _sessions.Add(session);
        return session;
    }

    /// <summary>The factory the tabs are made by.</summary>
    public CleanupEditorFactory Factory => _factory;

    /// <summary>A tab over a host that has no files, for the tests of the path it cannot show.</summary>
    public CleanupSession OpenWithPlainHost()
    {
        var plain = new PlainCleanupHost(_app);
        var session = (CleanupSession)_factory.Open(plain, ConfigPath, FileCreation.Ask)!;
        Hook(session);
        _sessions.Add(session);
        return session;
    }

    /// <summary>Runs the queued UI-thread work, in order, on the calling thread.</summary>
    public void Pump()
    {
        while (_queue.TryDequeue(out Action? action))
        {
            action();
        }
    }

    /// <summary>Pumps until the condition holds, and fails the test when it does not hold in time.</summary>
    public void WaitUntil(Func<bool> condition, string because)
    {
        DateTime deadline = DateTime.UtcNow + Bound;
        while (true)
        {
            Pump();
            if (condition())
            {
                return;
            }

            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Timed out waiting for {because}.");
            }

            Thread.Sleep(5);
        }
    }

    /// <summary>A question the tab asked, which the test answers through <see cref="Answer"/> when it was held.</summary>
    public void Answer(int? choice)
    {
        Action<int?>? pending = Pending ?? throw new InvalidOperationException("No question is held.");
        Pending = null;
        pending(choice);
    }

    // The environment of a check: the world's, on the gated platform, with the clock of the fixture.
    private CleanupEnvironment EnvironmentFor(string? configPath) =>
        new(_gated, Now, null, _world.Current, configPath) { GitCeiling = _world.Root };

    private void Hook(CleanupSession session)
    {
        session.Dispatch = _queue.Enqueue;
        session.Ask = (owner, title, message, choices, chosen) =>
        {
            Asked.Add((title, message, choices));
            if (AutoAnswer is { } answer)
            {
                chosen(answer(choices));
            }
            else
            {
                Pending = chosen;
            }
        };
        session.AskNow = (title, message, choices) =>
        {
            Asked.Add((title, message, choices));
            return NowAnswers.Count > 0 ? NowAnswers.Dequeue() : null;
        };
        session.Report = Reports.Add;
    }

    public void Dispose()
    {
        // A check held at the gate would wait forever once its test has failed, so the gate is opened before anything is disposed.
        _gated.Gate.Set();
        foreach (CleanupSession session in _sessions)
        {
            session.Dispose();
        }

        _app.Dispose();
        _world.Dispose();
    }
}
