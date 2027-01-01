using System.Diagnostics;
using Shared.Tui;
using Terminal.Gui.App;

namespace Termex.Tests;

public class ForegroundTests
{
    [Theory]
    [InlineData("hello\nnext", "next")]
    [InlineData("hello", "")]
    [InlineData("\nnext", "next")]
    public void WaitForEnterDoesNotConsumeFollowingInput(string input, string remaining)
    {
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(input));
        ForegroundProgram.WaitForEnter(stream);
        using var reader = new StreamReader(stream);
        Assert.Equal(remaining, reader.ReadToEnd());
    }

    [Fact]
    public void UnsupportedTerminalReportsFailure()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var workspace = new Workspace(app, [new TextEditorFactory()], Path.GetTempPath(), null);
        string? error = null;
        var actions = new ForegroundActions(app, workspace)
        {
            Host = new FakeTerminal().Host(),
            ConfirmShell = (_, answered) => answered(true),
            ReportError = message => error = message,
            ReleaseTerminal = () => throw new NotSupportedException("unsupported test driver")
        };
        actions.Request(TerminalAction.OpenShell, Path.GetTempPath(), null);
        Assert.Contains("Could not run program", error);
    }

    // The start in this terminal with the shell of the system the test runs on.
    private static ProcessStartInfo Start(TerminalAction action, string directory, string? command)
    {
        var host = new FakeTerminal { Windows = OperatingSystem.IsWindows() }.Host();
        return ForegroundActions.CreateStartInfo(host, action, directory, command, host.Shell());
    }

    [Fact]
    public void CommandPreservesTextAsOneArgumentAndUsesRequestedDirectory()
    {
        const string command = "printf '%s' 'hello world'";
        var start = Start(TerminalAction.RunCommand, Path.GetTempPath(), command);
        Assert.Equal(Path.GetTempPath(), start.WorkingDirectory);
        if (OperatingSystem.IsWindows()) Assert.Equal($"/s /c \"{command}\"", start.Arguments);
        else Assert.Equal(["-c", command], start.ArgumentList);
        Assert.False(start.UseShellExecute);
        Assert.False(start.RedirectStandardInput);
        Assert.False(start.RedirectStandardOutput);
        Assert.False(start.RedirectStandardError);
    }

    [Fact]
    public void ShellHasNoImplicitArguments()
    {
        var start = Start(TerminalAction.OpenShell, Path.GetTempPath(), null);
        Assert.Empty(start.ArgumentList);
    }

    [Fact]
    public void InterpreterReceivesWorkingDirectory()
    {
        string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var start = Start(TerminalAction.RunCommand, dir,
                OperatingSystem.IsWindows() ? "echo ok>result.txt" : "printf ok > result.txt");
            using var process = Process.Start(start)!;
            Assert.True(process.WaitForExit(10000));
            Assert.Equal(0, process.ExitCode);
            Assert.Equal("ok", File.ReadAllText(Path.Combine(dir, "result.txt")).Trim());
        }
        finally { Directory.Delete(dir, true); }
    }
}
