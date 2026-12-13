using Cmdr.Core.Processes;

namespace Cmdr.Tui;

/// <summary>What Enter does to one target, as far as the hint is concerned.</summary>
/// <param name="State">The process state of the command.</param>
/// <param name="HasLeftovers">Whether processes may be left over after the leader exited (a positive or unknown count).</param>
/// <param name="CanStart">Whether the command may be started now.</param>
internal readonly record struct EnterTarget(ProcessState State, bool HasLeftovers, bool CanStart);

/// <summary>
/// The word shown after "Enter" in the hint bar. Mirrors <c>Session.Activate</c>: when any target is stopping or exited
/// with leftovers, Enter kills; otherwise it starts the startable targets, unless their group's sequence is already
/// running. Pure.
/// </summary>
internal static class EnterHint
{
    /// <summary>
    /// "Kill", "Start", or null when Enter would do nothing for these targets.
    /// <paramref name="startBlocked"/> is true when the group refuses a start as a whole: a sequential group whose sequence is running,
    /// or an exclusive group row.
    /// </summary>
    public static string? Describe(IEnumerable<EnterTarget> targets, bool startBlocked)
    {
        ArgumentNullException.ThrowIfNull(targets);

        bool kill = false;
        bool start = false;
        foreach (EnterTarget target in targets)
        {
            if (target.State == ProcessState.Stopping || (target.State == ProcessState.Exited && target.HasLeftovers))
            {
                kill = true;
            }
            else if (target.CanStart)
            {
                start = true;
            }
        }

        if (kill)
        {
            return "Kill";
        }

        return start && !startBlocked ? "Start" : null;
    }
}
