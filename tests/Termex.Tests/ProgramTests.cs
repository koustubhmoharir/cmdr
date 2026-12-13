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
    public void As_takes_the_ids_of_the_commands_and_logs_editors()
    {
        Assert.True(Program.IsEditorId("cmdr"));
        Assert.True(Program.IsEditorId("logvu"));
        Assert.True(Program.IsEditorId("CMDR"));
        Assert.True(Program.IsEditorId(new CommandEditorFactory().Id));
        Assert.False(Program.IsEditorId("nope"));
    }
}
