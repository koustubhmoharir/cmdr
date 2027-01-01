namespace Dbx.Core.TransactionLogs;

/// <summary>The recovery model of a SQL Server database.</summary>
public enum RecoveryModel
{
    /// <summary>The log is reused after each checkpoint; there are no log backups.</summary>
    Simple,

    /// <summary>As <see cref="Full"/>, with minimal logging of bulk operations.</summary>
    BulkLogged,

    /// <summary>The log is kept until it is backed up, once a log backup chain has started.</summary>
    Full,
}

/// <summary>Whether a database has a chain of log backups that a change of the recovery model would break.</summary>
public enum LogBackupChain
{
    /// <summary>No chain: the recovery model is SIMPLE, or no full backup has started one. The log truncates on checkpoint.</summary>
    None,

    /// <summary>A chain has started: the log is kept until it is backed up.</summary>
    InUse,

    /// <summary>The server did not say. Treated as <see cref="InUse"/>.</summary>
    Unknown,
}

/// <summary>The transaction log of one database, and whether it can be truncated.</summary>
/// <param name="Database">The database's name.</param>
/// <param name="RecoveryModel">The recovery model.</param>
/// <param name="TotalBytes">The size of all log files together; null when it could not be read.</param>
/// <param name="UsedBytes">The used part of the log files; null when it could not be read.</param>
/// <param name="Chain">Whether there is a log backup chain.</param>
/// <param name="ReuseWait">Why the server last could not reuse the log (<c>log_reuse_wait_desc</c>); null when nothing holds it.</param>
/// <param name="Reason">Why the log cannot be truncated; null when it can.</param>
public sealed record TransactionLogInfo(
    string Database,
    RecoveryModel RecoveryModel,
    long? TotalBytes,
    long? UsedBytes,
    LogBackupChain Chain,
    string? ReuseWait,
    string? Reason);
