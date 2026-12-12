using Terminal.Gui.App;

namespace Shared.Tui.Tests;

public class TerminalHandoffTests
{
    [Fact]
    public void UninitializedApplicationCannotReleaseTerminal()
    {
        using IApplication app = Application.Create();
        Assert.Throws<NotSupportedException>(() => app.ReleaseTerminal());
    }

    [Fact]
    public void NullApplicationIsRejected()
    {
        Assert.Throws<ArgumentNullException>(() => ApplicationTerminalHandoffExtensions.ReleaseTerminal(null!));
    }
}
