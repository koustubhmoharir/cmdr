using Shared.Processes;

namespace Shared.Processes.Tests;

/// <summary>The helper mode of a program's command line (runs on every OS; the helper itself only on Windows).</summary>
public class CtrlCHelperArgumentsTests
{
    [Theory]
    [InlineData("")]
    [InlineData("--version")]
    [InlineData("--send-ctrl-c-now 4")]
    [InlineData("dir --send-ctrl-c 4")]
    public void TryRun_returns_null_for_arguments_that_are_not_the_helpers(string commandLine)
    {
        Assert.Null(CtrlCHelperArguments.TryRun(Split(commandLine), "termex"));
    }

    [Fact]
    public void TryRun_off_Windows_refuses_the_helper_with_exit_code_1()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Equal(1, CtrlCHelperArguments.TryRun(["--send-ctrl-c", "4242"], "cmdr"));
    }

    [Fact]
    public void TryRun_rejects_null_arguments_and_an_empty_program_name()
    {
        Assert.Throws<ArgumentNullException>(() => CtrlCHelperArguments.TryRun(null!, "cmdr"));
        Assert.Throws<ArgumentException>(() => CtrlCHelperArguments.TryRun(["--version"], ""));
    }

    [Fact]
    public void Pid_reads_the_process_id_after_the_flag()
    {
        Assert.Equal(4242, CtrlCHelperArguments.Pid(["--send-ctrl-c", "4242"]));
    }

    [Theory]
    [InlineData("--send-ctrl-c")]
    [InlineData("--send-ctrl-c 4x")]
    [InlineData("--send-ctrl-c -1")]
    [InlineData("--send-ctrl-c 1 2")]
    [InlineData("--send-ctrl-c 99999999999")]
    [InlineData("4242 --send-ctrl-c")]
    public void Pid_is_null_for_any_other_shape_or_a_pid_that_is_not_a_plain_number(string commandLine)
    {
        Assert.Null(CtrlCHelperArguments.Pid(Split(commandLine)));
    }

    private static string[] Split(string commandLine) => commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}
