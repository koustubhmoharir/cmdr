using System.Drawing;
using Shared.Core;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Terminal.Gui.Input;

namespace Shared.Tui.Tests.Files;

/// <summary>A folder under the temporary directory, with the entries the test puts in it. Removed when disposed.</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "fl-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(Root);
    }

    /// <summary>The full path of the folder.</summary>
    public string Root { get; }

    /// <summary>Creates a folder directly in the root and returns its path.</summary>
    public string AddFolder(string name)
    {
        string path = Path.Combine(Root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Creates a file of the given size directly in the root, with a modified time when given, and returns its path.</summary>
    public string AddFile(string name, int size = 0, DateTime? modified = null)
    {
        string path = Path.Combine(Root, name);
        File.WriteAllBytes(path, new byte[size]);
        if (modified is { } time)
        {
            File.SetLastWriteTime(path, time);
        }

        return path;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // A folder that cannot be removed is left for the system's temporary cleaning.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>A clock the test moves by hand. Read from the worker threads too, so the time is kept in one atomic value.</summary>
internal sealed class TestClock
{
    private long _ticks;

    public TestClock(DateTime start) => _ticks = start.Ticks;

    public DateTime Now => new(Interlocked.Read(ref _ticks), DateTimeKind.Unspecified);

    public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
}

/// <summary>
/// The posts a list makes to the UI thread, as a queue the test drains on the UI thread itself. A post is waited for, never polled: nothing is slept.
/// </summary>
internal sealed class UiQueue
{
    private readonly object _lock = new();
    private readonly Queue<Action> _actions = new();
    private readonly ManualResetEventSlim _nonEmpty = new(false);

    /// <summary>The post function to give the list.</summary>
    public Action<Action> Post => action =>
    {
        lock (_lock)
        {
            _actions.Enqueue(action);
            _nonEmpty.Set();
        }
    };

    /// <summary>Waits until a post is queued, failing the test after ten seconds.</summary>
    public void WaitForPost()
    {
        if (!_nonEmpty.Wait(TimeSpan.FromSeconds(10)))
        {
            Assert.Fail("No post arrived from the list's worker.");
        }
    }

    /// <summary>Waits for posts and runs them until the condition holds, failing the test after ten seconds without a post.</summary>
    public void DrainUntil(Func<bool> condition)
    {
        while (!condition())
        {
            WaitForPost();
            Drain();
        }
    }

    /// <summary>Runs every queued post, in order, on the calling thread (the UI thread in the harness).</summary>
    public void Drain()
    {
        while (true)
        {
            Action? next;
            lock (_lock)
            {
                if (_actions.Count == 0)
                {
                    _nonEmpty.Reset();
                    return;
                }

                next = _actions.Dequeue();
            }

            next();
        }
    }
}

/// <summary>Starts applications and runs views in them, as the screen tests do.</summary>
internal static class Host
{
    /// <summary>Creates and initialises an application with the ANSI driver at a size. The caller disposes it.</summary>
    public static IApplication Start(int width, int height)
    {
        // The modified times are drawn in the current culture, and the tests compare them as text.
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        return app;
    }

    /// <summary>
    /// Puts the views in a window and runs the steps on the UI thread, drawing before each, and returns the screens. A single view fills the
    /// window; several views keep the sizes and positions the test gave them, with their height filled.
    /// </summary>
    public static List<TerminalScreen> Run(IApplication app, int width, int height, View[] views, params Action[] steps)
    {
        foreach (View view in views)
        {
            view.Y = 0;
            view.Height = Dim.Fill();
            if (views.Length == 1)
            {
                view.X = 0;
                view.Width = Dim.Fill();
            }
        }

        var window = new Window { BorderStyle = LineStyle.None };
        foreach (View view in views)
        {
            window.Add(view);
        }

        return TerminalHarness.RunWindow(app, window, width, height, steps);
    }

    /// <summary>A mouse event at a screen position, raised through the application as the terminal would send it.</summary>
    public static void Mouse(IApplication app, MouseFlags flags, int x, int y) =>
        app.Mouse.RaiseMouseEvent(new Terminal.Gui.Input.Mouse { Flags = flags, ScreenPosition = new Point(x, y) });

    /// <summary>A key press, as the focused view receives it.</summary>
    public static bool Key(FileListView view, Terminal.Gui.Input.Key key) => view.NewKeyDownEvent(key);
}

/// <summary>A candidate source that gives the entries of an enumeration, so that a test can hold a search between its results.</summary>
internal sealed class EnumeratedSource : IFileCandidateSource
{
    private readonly Func<IEnumerable<FolderEntry>> _entries;

    public EnumeratedSource(Func<IEnumerable<FolderEntry>> entries)
    {
        _entries = entries;
    }

    public EnumeratedSource(params FolderEntry[] entries)
        : this(() => entries)
    {
    }

    public IEnumerable<FolderEntry> Candidates(string folder, FuzzyQuery query, IReadOnlyList<string> excludedFolders, CancellationToken cancellation) =>
        _entries();
}

/// <summary>The search functions a list is given in the tests.</summary>
internal static class Search
{
    /// <summary>A search function that searches the entries the source gives, with the filter the list gives it.</summary>
    public static Func<string, string, IReadOnlyList<string>, Func<FolderEntry, bool>?, FolderSearchRun> Over(IFileCandidateSource source) =>
        (folder, terms, excluded, filter) => FolderSearch.Start(folder, terms, new FolderSearchOptions { Filter = filter, Source = source, ExcludedFolders = excluded });
}

/// <summary>Builds a list with the seams the tests use. Without a grace period given, a read finishes within the grace, so the list applies it at once.</summary>
internal static class Make
{
    public static FileListView View(
        IApplication app,
        Func<string, CancellationToken, FolderContents>? read = null,
        Func<string, string, IReadOnlyList<string>, Func<FolderEntry, bool>?, FolderSearchRun>? search = null,
        Action<Action>? post = null,
        TimeSpan? grace = null,
        TestClock? clock = null,
        TimeSpan? publishInterval = null,
        IReadOnlyList<FileListColumn>? columns = null,
        Func<FolderEntry, FileDetails>? details = null,
        TimeSpan? searchDelay = null) =>
        // Icons are off, whatever fonts the machine has, so that a column of the screen is a character of the row text. A search starts at once
        // unless a test gives a delay.
        new(app, columns, read, search, post, grace ?? TimeSpan.FromSeconds(10), publishInterval, clock is null ? null : () => clock.Now, details, searchDelay ?? TimeSpan.Zero)
        {
            UseNerdIcons = false,
        };
}

/// <summary>Waits for a read the list has handed to the thread pool, and applies it, when the list is loading. Does nothing otherwise.</summary>
internal static class Settle
{
    public static void Loading(FileListView view, UiQueue queue)
    {
        if (view.IsLoading)
        {
            queue.WaitForPost();
            queue.Drain();
        }
    }
}

/// <summary>Builds the entries a fake reader returns, for tests that need entries of an exact name, size and time.</summary>
internal static class Entries
{
    public static FolderEntry File(string folder, string name, long size = 0, DateTime? modified = null) =>
        new(name, Path.Combine(folder, name), false, false, size, modified);

    public static FolderEntry Folder(string folder, string name, DateTime? modified = null) =>
        new(name, Path.Combine(folder, name), true, false, null, modified);
}
