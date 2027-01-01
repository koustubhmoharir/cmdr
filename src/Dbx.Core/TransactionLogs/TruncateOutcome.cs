namespace Dbx.Core.TransactionLogs;

/// <summary>How a truncation of one database's log ended.</summary>
public enum TruncateKind
{
    /// <summary>The log files are smaller than before.</summary>
    Truncated,

    /// <summary>The log files did not get smaller, or the database cannot be truncated; the message says which.</summary>
    NotTruncated,

    /// <summary>The database has (or may have) a log backup chain and the caller did not allow breaking it. Nothing was changed.</summary>
    ChainInUse,

    /// <summary>The server failed; the message is its error.</summary>
    Failed,

    /// <summary>The caller cancelled after the work on the server had started.</summary>
    Cancelled,
}

/// <summary>The result of truncating one database's log.</summary>
/// <param name="Kind">How it ended.</param>
/// <param name="BeforeBytes">The size of the log files before; null when it was not read.</param>
/// <param name="AfterBytes">The size of the log files afterwards; null when nothing was done or it could not be read.</param>
/// <param name="ReuseWait">
/// <c>log_reuse_wait_desc</c> after shrinking, when it is not NOTHING: what still holds the log, such as an open transaction or
/// replication.
/// </param>
/// <param name="Message">The server's error, or why the log was not truncated; null when there is nothing to say.</param>
/// <param name="ChainBroken">
/// True when the recovery model was changed to SIMPLE, which ends the log backup chain: a new full or differential backup is needed
/// before log backups work again. Also true when it could not be established whether the change took effect.
/// </param>
/// <param name="RestoreStatement">
/// Set only when the original recovery model could not be set back: the statement the user must run. Whatever <see cref="Kind"/> is,
/// this must be shown.
/// </param>
public sealed record TruncateOutcome(
    TruncateKind Kind,
    long? BeforeBytes = null,
    long? AfterBytes = null,
    string? ReuseWait = null,
    string? Message = null,
    bool ChainBroken = false,
    string? RestoreStatement = null);
