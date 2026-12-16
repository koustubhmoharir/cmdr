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
        ForegroundActions.WaitForEnter(stream);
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
            ConfirmShell = (_, answered) => answered(true),
            ReportError = message => error = message,
            ReleaseTerminal = () => throw new NotSupportedException("unsupported test driver")
        };
        actions.Request(TerminalAction.OpenShell, Path.GetTempPath(), null);
        Assert.Contains("Could not run program", error);
    }

    [Fact]
    public void CommandPreservesTextAsOneArgumentAndUsesRequestedDirectory()
    {
        const string command = "printf '%s' 'hello world'";
        var start = ForegroundActions.CreateStartInfo(TerminalAction.RunCommand, Path.GetTempPath(), command);
        Assert.Equal(Path.GetTempPath(), start.WorkingDirectory);
        Assert.Equal(OperatingSystem.IsWindows() ? "/c" : "-c", start.ArgumentList[0]);
        Assert.Equal(command, start.ArgumentList[1]);
        Assert.False(start.UseShellExecute);
        Assert.False(start.RedirectStandardInput);
        Assert.False(start.RedirectStandardOutput);
        Assert.False(start.RedirectStandardError);
    }

    [Fact]
    public void ShellHasNoImplicitArguments()
    {
        var start = ForegroundActions.CreateStartInfo(TerminalAction.OpenShell, Path.GetTempPath(), null);
        Assert.Empty(start.ArgumentList);
    }

    [Fact]
    public void InterpreterReceivesWorkingDirectory()
    {
        string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var start = ForegroundActions.CreateStartInfo(TerminalAction.RunCommand, dir,
                OperatingSystem.IsWindows() ? "echo ok>result.txt" : "printf ok > result.txt");
            using var process = Process.Start(start)!;
            Assert.True(process.WaitForExit(10000));
            Assert.Equal(0, process.ExitCode);
            Assert.Equal("ok", File.ReadAllText(Path.Combine(dir, "result.txt")).Trim());
        }
        finally { Directory.Delete(dir, true); }
    }
}
