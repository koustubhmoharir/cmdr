using System.Data;
using System.Data.Common;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Providers;

namespace Dbx.Core.TransactionLogs;

/// <summary>
/// Lists the transaction logs of a SQL Server's databases and truncates them. Each call opens its own connection through the shared
/// <see cref="ConnectionOpener"/> and closes it when done.
/// </summary>
/// <remarks>
/// Errors: cancellation is <see cref="OperationCanceledException"/>; a provider error is a <see cref="DbxException"/> naming the
/// connection, never its connection string. Azure SQL Database is a <see cref="DbxException"/>. A provider other than SQL Server is a
/// <see cref="NotSupportedException"/>; the UI checks <see cref="Supports"/> first. Once a truncation has started to change something,
/// <see cref="TruncateAsync"/> reports every failure in its outcome.
/// </remarks>
public sealed class TransactionLogLoader
{
    // Attempts at a load when the pool hands out ended connections.
    private const int MaxAttempts = 3;

    private readonly ConnectionOpener opener;

    /// <summary>Creates a loader.</summary>
    /// <param name="opener">Opens the connections; shared with the query sessions of the configuration.</param>
    /// <exception cref="ArgumentNullException"><paramref name="opener"/> is null.</exception>
    public TransactionLogLoader(ConnectionOpener opener)
    {
        ArgumentNullException.ThrowIfNull(opener);
        this.opener = opener;
    }

    /// <summary>True for a SQL Server connection. Opens no connection.</summary>
    /// <param name="spec">The connection.</param>
    /// <exception cref="ArgumentNullException"><paramref name="spec"/> is null.</exception>
    public bool Supports(ConnectionSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return spec.ProviderInfo == KnownProviders.SqlServer;
    }

    /// <summary>Reads the transaction logs of the server's user databases, ordered by name.</summary>
    /// <param name="spec">The connection whose server to read.</param>
    /// <param name="token">Cancels the load.</param>
    /// <exception cref="NotSupportedException">The provider is not SQL Server.</exception>
    /// <exception cref="DbxException">The connection could not be opened, the server failed, or it is Azure SQL Database.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
    public async Task<IReadOnlyList<TransactionLogInfo>> LoadAsync(ConnectionSpec spec, CancellationToken token)
    {
        Require(spec);
        for (int attempt = 1; ; attempt++)
        {
            await using OpenedConnection opened = await opener.OpenAsync(spec, token).ConfigureAwait(false);
            try
            {
                return await SqlServerTransactionLogs.ReadAsync(opened.Connection, spec.Name, null, token).ConfigureAwait(false);
            }
            catch (DbException) when (token.IsCancellationRequested)
            {
                throw new OperationCanceledException(token);
            }
            catch (DbException) when (attempt < MaxAttempts && opened.Connection.State != ConnectionState.Open)
            {
                // The connection was ended by the server; retry on a new one.
            }
            catch (DbException ex)
            {
                throw new DbxException(Message(spec, "could not read the transaction logs: " + ex.Message), ex);
            }
        }
    }

    /// <summary>
    /// Truncates one database's log: shrinks its log files as far as they go. With a log backup chain (in use or unknown) this needs
    /// the recovery model set to SIMPLE for the duration, which ends the chain; the original model is set back whatever happens.
    /// </summary>
    /// <param name="spec">The connection.</param>
    /// <param name="database">The database's name.</param>
    /// <param name="mayBreakChain">True when the user accepts that the log backup chain ends.</param>
    /// <param name="token">
    /// Cancels the work. Before anything has changed this may throw; afterwards the outcome is <see cref="TruncateKind.Cancelled"/>.
    /// </param>
    /// <returns>The outcome. Show its <see cref="TruncateOutcome.RestoreStatement"/> whenever it is set.</returns>
    /// <exception cref="NotSupportedException">The provider is not SQL Server.</exception>
    /// <exception cref="DbxException">The connection could not be opened, the state could not be read, or it is Azure SQL Database.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled before anything changed.</exception>
    public async Task<TruncateOutcome> TruncateAsync(ConnectionSpec spec, string database, bool mayBreakChain, CancellationToken token)
    {
        Require(spec);
        ArgumentException.ThrowIfNullOrEmpty(database);
        await using var steps = new SqlServerTruncateSteps(opener, spec, database);
        try
        {
            return await TruncateProcedure.RunAsync(steps, mayBreakChain, TruncateProcedure.RestoreDelay, token).ConfigureAwait(false);
        }
        catch (DbException) when (token.IsCancellationRequested)
        {
            throw new OperationCanceledException(token);
        }
        catch (DbException ex)
        {
            // Only the first read can get here, so nothing has changed.
            throw new DbxException(Message(spec, "could not read the transaction log: " + ex.Message), ex);
        }
    }

    private void Require(ConnectionSpec spec)
    {
        if (!Supports(spec))
        {
            throw new NotSupportedException($"{spec.ProviderInfo.DisplayName} has no transaction log truncation.");
        }
    }

    private static string Message(ConnectionSpec spec, string detail) => $"connection '{spec.Name}': {detail}";
}
