using Shared.Tui;
using Terminal.Gui.App;

namespace Logvu.Tests;

/// <summary>
/// The host a tab's controller is given in the tests. It counts the host's keys (Ctrl+Q quits, Ctrl+O browses) and the sessions it is asked
/// to close, and holds the application. It does not stop anything, so a test that needs a stopped window stops it itself.
/// </summary>
internal sealed class FakeEditorHost(IApplication app) : IEditorHost
{
    public IApplication App { get; } = app;

    public int Quits { get; private set; }

    public int Browses { get; private set; }

    public List<IEditorSession> Closed { get; } = [];

    public void Browse() => Browses++;

    public void Quit() => Quits++;

    public void Close(IEditorSession session) => Closed.Add(session);

    public void Navigate(string path, string? fragment)
    {
    }

    public void History(bool forward)
    {
    }
}
