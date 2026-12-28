using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;

namespace Mdedit.Tests;

/// <summary>
/// The host a tab's window is given in the tests. Its Quit and Close stop the running window (as the host's quit and the closing of a tab end
/// its window), its Browse is counted, and its Navigate and History are recorded. A Navigate to the window's own file with a fragment goes to the
/// heading, as the tab's session does. <see cref="Window"/> is set by the rig once the window is made, since the window is given the host in its
/// constructor.
/// </summary>
internal sealed class FakeEditorHost(IApplication app) : IEditorHost, IEditorHostFilePath
{
    public IApplication App { get; } = app;

    /// <summary>The window the host stops with Quit or Close, or null before the rig sets it.</summary>
    public MainWindow? Window { get; set; }

    /// <summary>
    /// The full path of the window's file, so that a Navigate to another file with a fragment is kept apart from one to this file. When null, every
    /// Navigate with a fragment goes to the window's heading, as the tests of the window's own headings expect.
    /// </summary>
    public string? WindowPath { get; set; }

    public int QuitCount { get; private set; }
    public int BrowseCount { get; private set; }
    public List<(string Path, string? Fragment)> Navigations { get; } = [];
    public List<bool> Histories { get; } = [];
    public List<IEditorSession> Closed { get; } = [];

    public int FilePathCount { get; private set; }

    public void ShowFilePathMenu() => FilePathCount++;

    public void Browse() => BrowseCount++;

    public void Quit()
    {
        QuitCount++;
        StopWindow();
    }

    public void Close(IEditorSession session)
    {
        Closed.Add(session);
        StopWindow();
    }

    public void Navigate(string path, string? fragment)
    {
        Navigations.Add((path, fragment));
        if (fragment is not null && Window is not null
            && (WindowPath is null || string.Equals(Path.GetFullPath(path), WindowPath, StringComparison.Ordinal)))
        {
            Window.NavigateFragment(fragment);
        }
    }

    public void History(bool forward) => Histories.Add(forward);

    private void StopWindow()
    {
        if (Window is not null)
        {
            App.RequestStop(Window);
        }
    }
}
