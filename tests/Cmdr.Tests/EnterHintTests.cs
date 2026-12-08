using Cmdr.Core.Processes;
using Cmdr.Tui;

namespace Cmdr.Tests;

public sealed class EnterHintTests
{
    private static EnterTarget Startable() => new(ProcessState.NotStarted, false, CanStart: true);
    private static EnterTarget Running() => new(ProcessState.Running, false, CanStart: false);
    private static EnterTarget Stopping() => new(ProcessState.Stopping, false, CanStart: false);
    private static EnterTarget ExitedWithLeftovers() => new(ProcessState.Exited, true, CanStart: false);

    [Fact]
    public void Startable_targets_say_Start()
    {
        Assert.Equal("Start", EnterHint.Describe(new[] { Startable() }, startBlocked: false));
    }

    [Fact]
    public void Stopping_and_leftover_targets_say_Kill()
    {
        Assert.Equal("Kill", EnterHint.Describe(new[] { Stopping() }, startBlocked: false));
        Assert.Equal("Kill", EnterHint.Describe(new[] { ExitedWithLeftovers() }, startBlocked: false));
    }

    [Fact]
    public void When_both_kinds_are_present_Enter_only_kills()
    {
        Assert.Equal("Kill", EnterHint.Describe(new[] { Startable(), Stopping() }, startBlocked: false));
    }

    [Fact]
    public void Exited_without_leftovers_can_be_started()
    {
        var exited = new EnterTarget(ProcessState.Exited, false, CanStart: true);

        Assert.Equal("Start", EnterHint.Describe(new[] { exited }, startBlocked: false));
    }

    [Fact]
    public void Only_running_targets_or_no_targets_show_no_hint()
    {
        Assert.Null(EnterHint.Describe(new[] { Running() }, startBlocked: false));
        Assert.Null(EnterHint.Describe(Array.Empty<EnterTarget>(), startBlocked: false));
    }

    [Fact]
    public void A_running_sequence_refuses_starts_but_still_kills()
    {
        Assert.Null(EnterHint.Describe(new[] { Startable() }, startBlocked: true));
        Assert.Equal("Kill", EnterHint.Describe(new[] { Startable(), Stopping() }, startBlocked: true));
    }

    [Fact]
    public void An_exclusive_group_row_that_refuses_starts_shows_no_start_but_still_kills()
    {
        Assert.Null(EnterHint.Describe(new[] { Startable() }, startBlocked: true));
        Assert.Equal("Kill", EnterHint.Describe(new[] { Startable(), ExitedWithLeftovers() }, startBlocked: true));
    }
}
