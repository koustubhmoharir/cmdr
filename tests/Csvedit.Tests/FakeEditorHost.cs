using Csvedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;

namespace Csvedit.Tests;

/// <summary>
/// The host a tab's window is given in the tests. Its Quit and Close stop the running window (as the host's quit and the closing of a tab end
/// its window), its Browse is counted, and the sessions it is asked to close are recorded. <see cref="Window"/> is set by the rig once the window is made, since the
/// window is given the host in its constructor.
/// </summary>
internal sealed class FakeEditorHost(IApplication app) : IEditorHost, IEditorHostFilePath
{
    public IApplication App { get; } = app;

    /// <summary>The window the host stops with Quit, or null before the rig sets it.</summary>
    public MainWindow? Window { get; set; }

    public int QuitCount { get; private set; }
    public int BrowseCount { get; private set; }
    public List<IEditorSession> Closed { get; } = [];

    public int FilePathCount { get; private set; }

    public void ShowFilePathMenu() => FilePathCount++;

    public void Browse() => BrowseCount++;

    public void Quit()
    {
        QuitCount++;
        if (Window is not null)
        {
            App.RequestStop(Window);
        }
    }

    public void Close(IEditorSession session)
    {
        Closed.Add(session);
        if (Window is not null)
        {
            App.RequestStop(Window);
        }
    }

    public void Navigate(string path, string? fragment)
    {
    }

    public void History(bool forward)
    {
    }
}
