namespace Processes.Core;

/// <summary>What became of one process that was to be ended.</summary>
public enum EndOutcome
{
    /// <summary>It was signalled. It can still be running.</summary>
    Signalled,

    /// <summary>It had ended already, and its PID may have a new owner.</summary>
    Gone,

    /// <summary>The system refused.</summary>
    Denied,

    Failed,

    /// <summary>The system depends on it, or could not say that it does not. Nothing was done.</summary>
    Protected,

    /// <summary>It was to be asked to end, and has no window that could be asked. Nothing was sent.</summary>
    NoWindow,
}

public sealed record EndResult(ProcessKey Key, EndOutcome Outcome, string Message);

/// <summary>Ends processes, those of one system unless it says otherwise.</summary>
public interface IProcessEnder
{
    /// <summary>Ends the processes in the given order, politely or by force. A failure does not stop the others.</summary>
    Task<IReadOnlyList<EndResult>> EndAsync(IReadOnlyList<ProcessKey> keys, bool force, CancellationToken ct);
}
