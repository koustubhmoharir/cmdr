using System.Data;
using System.Data.Common;

namespace Dbx.Core.TransactionLogs;

/// <summary>Reads the databases and their logs from a SQL Server connection. The mapping is in <see cref="TransactionLogMapping"/>.</summary>
internal static class SqlServerTransactionLogs
{
    /// <summary>The timeout of a read and of setting the recovery model back, in seconds.</summary>
    public const int TimeoutSeconds = 30;

    private const int AzureSqlDatabase = 5;

    /// <summary>A command with a bounded timeout, or none when <paramref name="timeoutSeconds"/> is 0.</summary>
    public static DbCommand Command(DbConnection connection, string sql, int timeoutSeconds = TimeoutSeconds, string? name = null)
    {
        DbCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = timeoutSeconds;
        if (name is not null)
        {
            DbParameter parameter = command.CreateParameter();
            parameter.ParameterName = "name";
            parameter.Value = name;
            command.Parameters.Add(parameter);
        }

        return command;
    }

    /// <summary>
    /// Reads every user database, or only the one named. A database whose files cannot be read keeps its row, with the server's error as
    /// the reason.
    /// </summary>
    /// <exception cref="DbxException">The server is Azure SQL Database.</exception>
    public static async Task<IReadOnlyList<TransactionLogInfo>> ReadAsync(
        DbConnection connection,
        string connectionName,
        string? database,
        CancellationToken token)
    {
        await using (DbCommand command = Command(connection, TransactionLogSql.EngineEdition))
        {
            if (await command.ExecuteScalarAsync(token).ConfigureAwait(false) is AzureSqlDatabase)
            {
                throw new DbxException($"connection '{connectionName}': truncating transaction logs is not supported on Azure SQL Database");
            }
        }

        var rows = new List<DatabaseRow>();
        string sql = database is null ? TransactionLogSql.Databases : TransactionLogSql.OneDatabase;
        await using (DbCommand command = Command(connection, sql, name: database))
        await using (DbDataReader reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                rows.Add(new DatabaseRow(
                    Name: reader.GetString(0),
                    RecoveryModel: reader.GetInt32(1),
                    State: reader.GetString(2),
                    ReuseWait: reader.IsDBNull(3) ? null : reader.GetString(3),
                    IsSnapshot: reader.GetInt32(4) == 1,
                    InAvailabilityGroup: reader.GetInt32(5) == 1,
                    IsMirrored: reader.GetInt32(6) == 1,
                    IsStandby: reader.GetInt32(7) == 1,
                    IsReadOnly: reader.GetInt32(8) == 1,
                    IsAccessible: reader.GetInt32(9) == 1,
                    HasRecoveryStatus: reader.GetInt32(10) == 1,
                    HasLogBackupLsn: reader.GetInt32(11) == 1));
            }
        }

        var result = new List<TransactionLogInfo>(rows.Count);
        foreach (DatabaseRow row in rows)
        {
            LogFilesRow? files = null;
            string? error = null;
            if (TransactionLogMapping.CanBeRead(row))
            {
                try
                {
                    // A severe error ends the connection; the next database needs it open again.
                    if (connection.State != ConnectionState.Open)
                    {
                        await connection.CloseAsync().ConfigureAwait(false);
                        await connection.OpenAsync(token).ConfigureAwait(false);
                    }

                    files = await ReadLogFilesAsync(connection, row.Name, token).ConfigureAwait(false);
                }
                catch (DbException ex) when (!token.IsCancellationRequested)
                {
                    error = ex.Message;
                }
            }

            result.Add(TransactionLogMapping.Map(row, files, error));
        }

        return result;
    }

    /// <summary>Reads the ownership and log sizes inside one database.</summary>
    public static async Task<LogFilesRow> ReadLogFilesAsync(DbConnection connection, string database, CancellationToken token)
    {
        await using DbCommand command = Command(connection, TransactionLogSql.LogFiles(database));
        await using DbDataReader reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
        await reader.ReadAsync(token).ConfigureAwait(false);
        return new LogFilesRow(
            reader.GetInt32(0) == 1,
            reader.IsDBNull(1) ? null : reader.GetInt64(1),
            reader.IsDBNull(2) ? null : reader.GetInt64(2));
    }
}
