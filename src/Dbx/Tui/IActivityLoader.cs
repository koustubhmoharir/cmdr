using Dbx.Core.Activity;
using Dbx.Core.Config;

namespace Dbx.Tui;

/// <summary>
/// Reads the sessions of a connection's server for the Activity tab, and stops a session. The window holds one per configuration, made with the
/// configuration's opener, as the catalog loader is. Tests substitute fakes, driven by gates.
/// </summary>
internal interface IActivityLoader
{
    /// <summary>True when the connection's provider has an activity view. Opens no connection.</summary>
    /// <param name="spec">The connection.</param>
    bool Supports(ConnectionSpec spec);

    /// <summary>True when one session's query can be cancelled (PostgreSQL); otherwise a session can only be killed. Opens no connection.</summary>
    /// <param name="spec">The connection.</param>
    bool CanCancelQuery(ConnectionSpec spec);

    /// <summary>Reads the sessions of the connection's server.</summary>
    /// <param name="spec">The connection whose server to read.</param>
    /// <param name="token">Cancels the load.</param>
    /// <returns>The snapshot. Errors are a <see cref="Dbx.Core.DbxException"/> in the task; cancellation cancels the task.</returns>
    Task<ActivitySnapshot> LoadAsync(ConnectionSpec spec, CancellationToken token);

    /// <summary>Cancels the query a session runs.</summary>
    /// <param name="spec">The connection the session is on.</param>
    /// <param name="sessionId">The session.</param>
    /// <param name="token">Cancels the request.</param>
    /// <returns>The outcome. Errors are a <see cref="Dbx.Core.DbxException"/> in the task; cancellation cancels the task.</returns>
    Task<StopOutcome> CancelQueryAsync(ConnectionSpec spec, int sessionId, CancellationToken token);

    /// <summary>Ends a session and its connection.</summary>
    /// <param name="spec">The connection the session is on.</param>
    /// <param name="sessionId">The session.</param>
    /// <param name="token">Cancels the request.</param>
    /// <returns>The outcome. Errors are a <see cref="Dbx.Core.DbxException"/> in the task; cancellation cancels the task.</returns>
    Task<StopOutcome> KillSessionAsync(ConnectionSpec spec, int sessionId, CancellationToken token);
}

/// <summary>The loader of the application: an <see cref="ActivityLoader"/> of the configuration, which opens its connections through the shared opener.</summary>
internal sealed class CoreActivityLoader : IActivityLoader
{
    private readonly ActivityLoader _loader;

    /// <summary>Wraps a loader.</summary>
    /// <param name="loader">The core loader of the configuration.</param>
    /// <exception cref="ArgumentNullException"><paramref name="loader"/> is <c>null</c>.</exception>
    public CoreActivityLoader(ActivityLoader loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        _loader = loader;
    }

    /// <inheritdoc/>
    public bool Supports(ConnectionSpec spec) => _loader.Supports(spec);

    /// <inheritdoc/>
    public bool CanCancelQuery(ConnectionSpec spec) => _loader.CanCancelQuery(spec);

    /// <inheritdoc/>
    public Task<ActivitySnapshot> LoadAsync(ConnectionSpec spec, CancellationToken token) => _loader.LoadAsync(spec, token);

    /// <inheritdoc/>
    public Task<StopOutcome> CancelQueryAsync(ConnectionSpec spec, int sessionId, CancellationToken token) =>
        _loader.CancelQueryAsync(spec, sessionId, token);

    /// <inheritdoc/>
    public Task<StopOutcome> KillSessionAsync(ConnectionSpec spec, int sessionId, CancellationToken token) =>
        _loader.KillSessionAsync(spec, sessionId, token);
}
