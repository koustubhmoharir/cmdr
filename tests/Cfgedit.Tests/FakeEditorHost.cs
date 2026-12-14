using Cfgedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;

namespace Cfgedit.Tests;

/// <summary>
/// The host a tab's window is given in the tests. Its Quit stops the running window (as the host's quit closes the tab), its Browse and Close
/// are counted, and the sessions it is asked to close are recorded. <see cref="Window"/> is set by the rig once the window is made, since the
/// window is given the host in its constructor.
/// </summary>
internal sealed class FakeEditorHost(IApplication app) : IEditorHost
{
    public IApplication App { get; } = app;

    /// <summary>The window the host stops with Quit, or null before the rig sets it.</summary>
    public MainWindow? Window { get; set; }

    public int QuitCount { get; private set; }
    public int BrowseCount { get; private set; }
    public List<IEditorSession> Closed { get; } = [];

    public void Browse() => BrowseCount++;

    public void Quit()
    {
        QuitCount++;
        if (Window is not null)
        {
            App.RequestStop(Window);
        }
    }

    public void Close(IEditorSession session) => Closed.Add(session);

    public void Navigate(string path, string? fragment)
    {
    }

    public void History(bool forward)
    {
    }
}
