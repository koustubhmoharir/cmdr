using System.Reflection;
using Cmdr.Tui;

namespace Termex.Tests;

public sealed class ProgramTests
{
    [Fact]
    public void The_helper_argument_is_answered_before_anything_else()
    {
        // A helper run starts no interface: off Windows it refuses with 1, and the usage error of an unknown option would be 2. On Windows the
        // helper would really run, so this is checked on Linux only.
        if (!OperatingSystem.IsLinux()) return;

        Assert.Equal(1, Program.Run(["--send-ctrl-c", "12"]));
    }

    [Fact]
    public void Version_prints_termex_and_the_informational_version()
    {
        string version = typeof(Program).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        int code = Program.Run(["--version"], stdout, stderr);

        Assert.Equal(0, code);
        Assert.Equal("termex " + version + Environment.NewLine, stdout.ToString());
        Assert.Equal(string.Empty, stderr.ToString());
    }

    [Fact]
    public void The_usage_lists_the_version_option_after_the_editor_line()
    {
        var stderr = new StringWriter();

        int code = Program.Run(["--nope"], new StringWriter(), stderr);

        Assert.Equal(2, code);
        Assert.Contains("       termex --version" + Environment.NewLine, stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void As_takes_the_ids_of_the_commands_and_logs_editors()
    {
        Assert.True(Program.IsEditorId("cmdr"));
        Assert.True(Program.IsEditorId("logvu"));
        Assert.True(Program.IsEditorId("CMDR"));
        Assert.True(Program.IsEditorId(new CommandEditorFactory().Id));
        Assert.False(Program.IsEditorId("cleanup"));
        Assert.False(Program.IsEditorId("nope"));
    }
    [Theory]
    [InlineData("--restore", "--restore")]
    [InlineData("--restore", "--as", "text", "file.txt")]
    [InlineData("--restore", "file-that-does-not-exist")]
    [InlineData("--restore", ".", ".")]
    public void Restore_rejects_invalid_operands(params string[] args)
    {
        var stderr = new StringWriter();
        Assert.Equal(2, Program.Run(args, new StringWriter(), stderr));
        Assert.NotEmpty(stderr.ToString());
    }
}
