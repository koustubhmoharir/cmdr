using System.Globalization;

namespace Dbx.Core.TransactionLogs;

/// <summary>
/// The SQL text of the transaction log feature. Identifiers cannot be parameters, so a database name is written between brackets with
/// <c>]</c> doubled. The name only ever stands outside string literals: what runs inside a database is the literal batch of
/// <c>[db].sys.sp_executesql</c>, which refers to the database as the current one, so the connection's own database never changes.
/// </summary>
internal static class TransactionLogSql
{
    /// <summary>The engine edition of the server; 5 is Azure SQL Database.</summary>
    public const string EngineEdition = "select cast(serverproperty('EngineEdition') as int)";

    // System databases (master, tempdb, model, msdb and the distribution database) are left out.
    private const string DatabasesHead = """
        select d.name,
               cast(d.recovery_model as int) as recovery_model,
               d.state_desc,
               d.log_reuse_wait_desc,
               case when d.source_database_id is null then 0 else 1 end as is_snapshot,
               case when d.replica_id is null and d.group_database_id is null then 0 else 1 end as in_availability_group,
               case when m.mirroring_guid is null then 0 else 1 end as is_mirrored,
               cast(d.is_in_standby as int) as is_in_standby,
               cast(d.is_read_only as int) as is_read_only,
               isnull(has_dbaccess(d.name), 0) as is_accessible,
               case when r.database_id is null then 0 else 1 end as has_recovery_status,
               case when r.last_log_backup_lsn is null then 0 else 1 end as has_log_backup_lsn
        from sys.databases as d
        left join sys.database_recovery_status as r on r.database_id = d.database_id
        left join sys.database_mirroring as m on m.database_id = d.database_id
        where d.database_id > 4 and d.is_distributor = 0

        """;

    /// <summary>Every user database, by name.</summary>
    public const string Databases = DatabasesHead + "order by d.name";

    /// <summary>The user database named <c>@name</c>.</summary>
    public const string OneDatabase = DatabasesHead + "and d.name = @name";

    /// <summary>The recovery model of the database named <c>@name</c>, as <c>sys.databases</c> numbers it.</summary>
    public const string RecoveryModelOf = "select cast(recovery_model as int) from sys.databases where name = @name";

    /// <summary>A database name as a bracketed identifier.</summary>
    public static string Quote(string database) => "[" + database.Replace("]", "]]") + "]";

    /// <summary>Whether the login is db_owner in the database, and the total and used bytes of its log files.</summary>
    public static string LogFiles(string database) => InDatabase(
        database,
        "select cast(isnull(is_rolemember('db_owner'), 0) as int), "
        + "sum(cast(size as bigint)) * 8192, "
        + "sum(cast(fileproperty(name, 'SpaceUsed') as bigint)) * 8192 "
        + "from sys.database_files where type = 1");

    /// <summary>The file ids of the database's log files.</summary>
    public static string LogFileIds(string database) =>
        InDatabase(database, "select file_id from sys.database_files where type = 1 order by file_id");

    /// <summary>A checkpoint of the database.</summary>
    public static string Checkpoint(string database) => InDatabase(database, "checkpoint");

    /// <summary>
    /// Shrinks one log file as far as it goes. The target is 1 MB: a target of 0 is the same as none, which only returns the file to the
    /// size it was created with, while 1 MB makes the server go down to the smallest size its virtual log files allow.
    /// </summary>
    public static string ShrinkFile(string database, int fileId) =>
        InDatabase(database, "dbcc shrinkfile (" + fileId.ToString(CultureInfo.InvariantCulture) + ", 1) with no_infomsgs");

    /// <summary>The statement that sets the recovery model of a database.</summary>
    public static string SetRecovery(string database, RecoveryModel model)
    {
        string keyword = model switch
        {
            RecoveryModel.Simple => "SIMPLE",
            RecoveryModel.BulkLogged => "BULK_LOGGED",
            RecoveryModel.Full => "FULL",
            _ => throw new ArgumentOutOfRangeException(nameof(model), model, null),
        };
        return "ALTER DATABASE " + Quote(database) + " SET RECOVERY " + keyword;
    }

    // Runs a batch with the database as the current one. The batch is a string literal, so its quotes are doubled.
    private static string InDatabase(string database, string batch) =>
        "exec " + Quote(database) + ".sys.sp_executesql N'" + batch.Replace("'", "''") + "'";
}
