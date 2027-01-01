using Dbx.Core.Config;
using Dbx.Core.TransactionLogs;

namespace Dbx.Tui;

/// <summary>
/// Reads the transaction logs of a SQL Server's databases for the Transaction logs tab, and truncates them. The window holds one per
/// configuration, made with the configuration's opener, as the activity loader is. Tests substitute fakes, driven by gates.
/// </summary>
internal interface ITransactionLogLoader
{
    /// <summary>True when the connection's provider has transaction logs to truncate (SQL Server). Opens no connection.</summary>
    /// <param name="spec">The connection.</param>
    bool Supports(ConnectionSpec spec);

    /// <summary>Reads the transaction logs of the server's user databases.</summary>
    /// <param name="spec">The connection whose server to read.</param>
    /// <param name="token">Cancels the load.</param>
    /// <returns>The databases. Errors are a <see cref="Dbx.Core.DbxException"/> in the task; cancellation cancels the task.</returns>
    Task<IReadOnlyList<TransactionLogInfo>> LoadAsync(ConnectionSpec spec, CancellationToken token);

    /// <summary>Truncates one database's log (see <see cref="TransactionLogLoader.TruncateAsync"/>).</summary>
    /// <param name="spec">The connection.</param>
    /// <param name="database">The database's name.</param>
    /// <param name="mayBreakChain">True when the user accepts that the log backup chain ends.</param>
    /// <param name="token">Cancels the work. The task ends only after the recovery model has been set back.</param>
    Task<TruncateOutcome> TruncateAsync(ConnectionSpec spec, string database, bool mayBreakChain, CancellationToken token);
}

/// <summary>The loader of the application: a <see cref="TransactionLogLoader"/> of the configuration.</summary>
internal sealed class CoreTransactionLogLoader : ITransactionLogLoader
{
    private readonly TransactionLogLoader _loader;

    /// <summary>Wraps a loader.</summary>
    /// <param name="loader">The core loader of the configuration.</param>
    /// <exception cref="ArgumentNullException"><paramref name="loader"/> is <c>null</c>.</exception>
    public CoreTransactionLogLoader(TransactionLogLoader loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        _loader = loader;
    }

    /// <inheritdoc/>
    public bool Supports(ConnectionSpec spec) => _loader.Supports(spec);

    /// <inheritdoc/>
    public Task<IReadOnlyList<TransactionLogInfo>> LoadAsync(ConnectionSpec spec, CancellationToken token) => _loader.LoadAsync(spec, token);

    /// <inheritdoc/>
    public Task<TruncateOutcome> TruncateAsync(ConnectionSpec spec, string database, bool mayBreakChain, CancellationToken token) =>
        _loader.TruncateAsync(spec, database, mayBreakChain, token);
}
