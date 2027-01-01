namespace Dbx.Core.TransactionLogs;

/// <summary>Maps what was read about a database to what the view shows, including why its log cannot be truncated.</summary>
internal static class TransactionLogMapping
{
    /// <summary>The state in which a database can be read and changed.</summary>
    public const string Online = "ONLINE";

    /// <summary>True when the database's own files can be asked about: it is online and the login can access it.</summary>
    public static bool CanBeRead(DatabaseRow row) => row.State == Online && row.IsAccessible;

    /// <summary>Maps one database.</summary>
    /// <param name="row">The database as <c>sys.databases</c> describes it.</param>
    /// <param name="files">What was read inside the database; null when it was not read or the read failed.</param>
    /// <param name="readError">The server's error when reading inside the database failed; null otherwise.</param>
    public static TransactionLogInfo Map(DatabaseRow row, LogFilesRow? files, string? readError = null)
    {
        RecoveryModel model = ModelOf(row.RecoveryModel);
        return new TransactionLogInfo(
            row.Name,
            model,
            files?.TotalBytes,
            files?.UsedBytes,
            ChainOf(model, row),
            ReuseWaitOf(row.ReuseWait),
            ReasonOf(row, files, readError));
    }

    /// <summary>The recovery model of a <c>sys.databases.recovery_model</c> number.</summary>
    public static RecoveryModel ModelOf(int number) => number switch
    {
        1 => RecoveryModel.Full,
        2 => RecoveryModel.BulkLogged,
        3 => RecoveryModel.Simple,
        _ => throw new DbxException($"unknown recovery model {number}"),
    };

    /// <summary>A <c>log_reuse_wait_desc</c>, with NOTHING as null.</summary>
    public static string? ReuseWaitOf(string? wait) => wait is null or "NOTHING" ? null : wait;

    private static LogBackupChain ChainOf(RecoveryModel model, DatabaseRow row)
    {
        if (model == RecoveryModel.Simple)
        {
            return LogBackupChain.None;
        }

        // The server may hide the value of a database that the login cannot access, which would read as no chain.
        if (!row.HasRecoveryStatus || !row.IsAccessible)
        {
            return LogBackupChain.Unknown;
        }

        return row.HasLogBackupLsn ? LogBackupChain.InUse : LogBackupChain.None;
    }

    // The first that applies wins. A database that none of the server's own columns rules out still needs its files read.
    private static string? ReasonOf(DatabaseRow row, LogFilesRow? files, string? readError)
    {
        if (row.State != Online)
        {
            return $"the database is {row.State}";
        }

        if (row.IsSnapshot)
        {
            return "database snapshot";
        }

        if (row.InAvailabilityGroup)
        {
            return "in an availability group";
        }

        if (row.IsMirrored)
        {
            return "mirrored";
        }

        if (row.IsStandby)
        {
            return "in standby";
        }

        if (row.IsReadOnly)
        {
            return "read-only";
        }

        if (!row.IsAccessible)
        {
            return "not accessible to this login";
        }

        if (readError is not null)
        {
            return "could not be read: " + readError;
        }

        if (files is null || files.TotalBytes is null)
        {
            return "the log files could not be read";
        }

        return files.IsOwner ? null : "needs db_owner";
    }
}

/// <summary>One database as the databases query reads it.</summary>
internal sealed record DatabaseRow(
    string Name,
    int RecoveryModel,
    string State,
    string? ReuseWait,
    bool IsSnapshot,
    bool InAvailabilityGroup,
    bool IsMirrored,
    bool IsStandby,
    bool IsReadOnly,
    bool IsAccessible,
    bool HasRecoveryStatus,
    bool HasLogBackupLsn);

/// <summary>What is read inside a database.</summary>
internal sealed record LogFilesRow(bool IsOwner, long? TotalBytes, long? UsedBytes);
