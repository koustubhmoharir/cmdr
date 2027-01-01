using System.Data.Common;
using Dbx.Core.Config;
using Dbx.Core.Connections;

namespace Dbx.Core.TransactionLogs;

/// <summary>
/// The truncation steps on a SQL Server, over one connection of its own that can be replaced. <see cref="ReadStateAsync"/> must be
/// called first: it takes the database's name as the server writes it.
/// </summary>
internal sealed class SqlServerTruncateSteps : ITruncateSteps, IAsyncDisposable
{
    // Attempts at the first read when the pool hands out ended connections.
    private const int MaxAttempts = 3;

    private readonly ConnectionOpener opener;
    private readonly ConnectionSpec spec;
    private OpenedConnection? opened;
    private string database;

    public SqlServerTruncateSteps(ConnectionOpener opener, ConnectionSpec spec, string database)
    {
        this.opener = opener;
        this.spec = spec;
        this.database = database;
    }

    private DbConnection Connection => opened?.Connection ?? throw new InvalidOperationException("there is no open connection");

    public async Task<TransactionLogInfo?> ReadStateAsync(CancellationToken token)
    {
        for (int attempt = 1; ; attempt++)
        {
            await ReconnectAsync(token).ConfigureAwait(false);
            try
            {
                IReadOnlyList<TransactionLogInfo> found =
                    await SqlServerTransactionLogs.ReadAsync(Connection, spec.Name, database, token).ConfigureAwait(false);
                if (found.Count == 0)
                {
                    return null;
                }

                database = found[0].Database;
                return found[0];
            }
            catch (DbException) when (!token.IsCancellationRequested && attempt < MaxAttempts
                && Connection.State != System.Data.ConnectionState.Open)
            {
                // The connection was ended by the server; retry on a new one.
            }
        }
    }

    public Task SetSimpleAsync(CancellationToken token) =>
        ExecuteAsync(TransactionLogSql.SetRecovery(database, RecoveryModel.Simple), 0, token);

    public async Task ShrinkPassAsync(CancellationToken token)
    {
        var files = new List<int>();
        await using (DbCommand command = SqlServerTransactionLogs.Command(Connection, TransactionLogSql.LogFileIds(database)))
        await using (DbDataReader reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                files.Add(reader.GetInt32(0));
            }
        }

        await ExecuteAsync(TransactionLogSql.Checkpoint(database), 0, token).ConfigureAwait(false);
        foreach (int file in files)
        {
            await ExecuteAsync(TransactionLogSql.ShrinkFile(database, file), 0, token).ConfigureAwait(false);
        }
    }

    public async Task<(long? TotalBytes, string? ReuseWait)> ReadLogAsync(CancellationToken token)
    {
        LogFilesRow files = await SqlServerTransactionLogs.ReadLogFilesAsync(Connection, database, token).ConfigureAwait(false);
        await using DbCommand command = SqlServerTransactionLogs.Command(
            Connection, "select log_reuse_wait_desc from sys.databases where name = @name", name: database);
        string? wait = await command.ExecuteScalarAsync(token).ConfigureAwait(false) as string;
        return (files.TotalBytes, TransactionLogMapping.ReuseWaitOf(wait));
    }

    public async Task<RecoveryModel> ReadRecoveryModelAsync(CancellationToken token)
    {
        await using DbCommand command =
            SqlServerTransactionLogs.Command(Connection, TransactionLogSql.RecoveryModelOf, name: database);
        return await command.ExecuteScalarAsync(token).ConfigureAwait(false) is int number
            ? TransactionLogMapping.ModelOf(number)
            : throw new DbxException("the database no longer exists");
    }

    public Task RestoreRecoveryModelAsync(RecoveryModel model, CancellationToken token) =>
        ExecuteAsync(TransactionLogSql.SetRecovery(database, model), SqlServerTransactionLogs.TimeoutSeconds, token);

    public async Task ReconnectAsync(CancellationToken token)
    {
        await DisposeAsync().ConfigureAwait(false);
        opened = await opener.OpenAsync(spec, token).ConfigureAwait(false);
    }

    /// <summary>Closes the connection. A failure to close is dropped: it must not replace the outcome of the work.</summary>
    public async ValueTask DisposeAsync()
    {
        OpenedConnection? old = opened;
        opened = null;
        if (old is null)
        {
            return;
        }

        try
        {
            await old.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException)
        {
        }
    }

    private async Task ExecuteAsync(string sql, int timeoutSeconds, CancellationToken token)
    {
        await using DbCommand command = SqlServerTransactionLogs.Command(Connection, sql, timeoutSeconds);
        await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
    }
}
