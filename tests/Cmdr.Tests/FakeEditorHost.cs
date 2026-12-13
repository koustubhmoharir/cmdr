using Shared.Tui;
using Terminal.Gui.App;

namespace Cmdr.Tests;

/// <summary>
/// The editor host a hosted window is a tab of. It counts the keys that leave the window (Quit, Browse). The other members are not used by the
/// tests of the hosted window, and throw if they are.
/// </summary>
internal sealed class FakeEditorHost(IApplication app) : IEditorHost
{
    public IApplication App { get; } = app;
    public int Quits { get; private set; }
    public int Browses { get; private set; }
    public void Browse() => Browses++;
    public void Quit() => Quits++;
    public void Close(IEditorSession session) => throw new NotSupportedException();
    public void Navigate(string path, string? fragment) => throw new NotSupportedException();
    public void History(bool forward) => throw new NotSupportedException();
}
