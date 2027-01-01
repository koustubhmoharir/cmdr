namespace Shared.Core.Tests;

public class WindowsTerminalTests
{
    [Theory]
    [InlineData("1", null, true)]
    [InlineData(null, WindowsTerminal.WindowClass, true)]
    [InlineData("", "ConsoleWindowClass", false)]
    [InlineData(null, null, false)]
    public void Windows_Terminal_is_known_by_its_variable_or_its_window(string? session, string? owner, bool expected) =>
        Assert.Equal(expected, WindowsTerminal.Detected(session, () => owner));

    [Fact]
    public void The_program_and_the_escaping()
    {
        Assert.Equal(Path.Combine("data", "Microsoft", "WindowsApps", "wt.exe"), WindowsTerminal.ProgramPath("data"));
        Assert.Equal("a\\;b\\;", WindowsTerminal.Escape("a;b;"));
        Assert.Equal("-x \"é\"", WindowsTerminal.Escape("-x \"é\""));
    }
}
