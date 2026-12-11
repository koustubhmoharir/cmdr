using Dbx.Core.Activity;
using Dbx.Core.Config;
using Dbx.Core.Providers;
using Dbx.Tui;

namespace Dbx.Tests;

/// <summary>
/// One load of the fake activity loader: the spec and token it was given, and a gate that the test completes with <see cref="Complete"/> or
/// <see cref="Fail"/>. The gate does not follow the token: a load the view cancelled still completes when the test says so, and the view drops it.
/// </summary>
internal sealed class FakeActivityLoad
{
    /// <summary>Creates the record of a load.</summary>
    /// <param name="spec">The connection asked for.</param>
    /// <param name="token">The token of the load.</param>
    public FakeActivityLoad(ConnectionSpec spec, CancellationToken token)
    {
        Spec = spec;
        Token = token;
        Gate = new TaskCompletionSource<ActivitySnapshot>();
    }

    /// <summary>The connection the load was asked for.</summary>
    public ConnectionSpec Spec { get; }

    /// <summary>The token of the load.</summary>
    public CancellationToken Token { get; }

    /// <summary>The gate of the load's task.</summary>
    public TaskCompletionSource<ActivitySnapshot> Gate { get; }

    /// <summary>Completes the load with the sessions, in the order given, and the visibility.</summary>
    /// <param name="sessions">The sessions.</param>
    /// <param name="visibility">How much the login may see.</param>
    public void Complete(IEnumerable<SessionActivity> sessions, ActivityVisibility visibility = ActivityVisibility.Full) =>
        Gate.TrySetResult(new ActivitySnapshot(sessions.ToList(), visibility));

    /// <summary>Fails the load with a <see cref="Dbx.Core.DbxException"/> of the message.</summary>
    /// <param name="message">The message.</param>
    public void Fail(string message) => Gate.TrySetException(new Dbx.Core.DbxException(message));
}

/// <summary>
/// One stop asked of the fake activity loader: a cancel or a kill, the session, the token, and a gate that the test completes with the outcome.
/// </summary>
internal sealed class FakeStop
{
    /// <summary>Creates the record of a stop.</summary>
    /// <param name="cancel">True for a cancel of the query, false for a kill.</param>
    /// <param name="sessionId">The session asked for.</param>
    /// <param name="token">The token of the stop.</param>
    public FakeStop(bool cancel, int sessionId, CancellationToken token)
    {
        Cancel = cancel;
        SessionId = sessionId;
        Token = token;
        Gate = new TaskCompletionSource<StopOutcome>();
    }

    /// <summary>True for a cancel of the query, false for a kill.</summary>
    public bool Cancel { get; }

    /// <summary>The session asked for.</summary>
    public int SessionId { get; }

    /// <summary>The token of the stop.</summary>
    public CancellationToken Token { get; }

    /// <summary>The gate of the stop's task.</summary>
    public TaskCompletionSource<StopOutcome> Gate { get; }

    /// <summary>Completes the stop with the outcome.</summary>
    /// <param name="outcome">The outcome.</param>
    public void Complete(StopOutcome outcome) => Gate.TrySetResult(outcome);
}

/// <summary>
/// An activity loader whose loads and stops end when the test says so. Each is recorded in order. Whether a single query can be cancelled
/// (PostgreSQL) is set by the test.
/// </summary>
internal sealed class FakeActivityLoader : IActivityLoader
{
    /// <summary>The loads asked of this loader, in order.</summary>
    public List<FakeActivityLoad> Loads { get; } = [];

    /// <summary>The stops asked of this loader, in order.</summary>
    public List<FakeStop> Stops { get; } = [];

    /// <summary>What the fake provider can do: whether one query can be cancelled.</summary>
    public bool CanCancel { get; set; } = true;

    /// <inheritdoc/>
    public bool Supports(ConnectionSpec spec) => true;

    /// <inheritdoc/>
    public bool CanCancelQuery(ConnectionSpec spec) => CanCancel;

    /// <inheritdoc/>
    public Task<ActivitySnapshot> LoadAsync(ConnectionSpec spec, CancellationToken token)
    {
        var load = new FakeActivityLoad(spec, token);
        Loads.Add(load);
        return load.Gate.Task;
    }

    /// <inheritdoc/>
    public Task<StopOutcome> CancelQueryAsync(ConnectionSpec spec, int sessionId, CancellationToken token)
    {
        var stop = new FakeStop(cancel: true, sessionId, token);
        Stops.Add(stop);
        return stop.Gate.Task;
    }

    /// <inheritdoc/>
    public Task<StopOutcome> KillSessionAsync(ConnectionSpec spec, int sessionId, CancellationToken token)
    {
        var stop = new FakeStop(cancel: false, sessionId, token);
        Stops.Add(stop);
        return stop.Gate.Task;
    }
}

/// <summary>Builders of the session records the tests use, and the configurations of the providers.</summary>
internal static class ActivityFixtures
{
    /// <summary>A session, with the given state and the other fields; the query text is the one given.</summary>
    public static SessionActivity Session(
        int id,
        string? database = "sales",
        string? user = "app",
        ActivityState state = ActivityState.Running,
        string stateText = "active",
        TimeSpan? elapsed = null,
        DateTimeOffset? started = null,
        DateTimeOffset? connected = null,
        string? query = null,
        string? wait = null,
        params int[] blockedBy) =>
        new(id, database, user, "10.0.0.7", "psql", state, stateText, wait, blockedBy, elapsed, started, connected, query, QueryHidden: false);

    /// <summary>The PostgreSQL provider of the fakes, as the connections of the tests use it.</summary>
    public static ProviderInfo PostgreSql => KnownProviders.PostgreSql;

    /// <summary>The SQL Server provider of the fakes.</summary>
    public static ProviderInfo SqlServer => KnownProviders.SqlServer;
}
