using System.Diagnostics;
using Dbx.Core.Activity;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Providers;
using Dbx.Core.Tests.Connections;

namespace Dbx.Core.Tests.Activity;

/// <summary>Helpers for the activity integration tests: the loader, the connection to the test database, and polling for a session.</summary>
internal static class ActivityTestSupport
{
    /// <summary>How long a test waits for the server to show a session in the state it expects.</summary>
    public static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(15);

    /// <summary>A loader over a configuration that holds no connections; the tests pass their own specs.</summary>
    public static ActivityLoader Loader() => new(new ConnectionOpener(ConnectionFixtures.Config(null)));

    /// <summary>The connection to the test database on the given provider.</summary>
    public static ConnectionSpec Spec(ProviderInfo provider, string connectionString) =>
        new(TestDatabases.Database, provider.InvariantName, provider, connectionString, [], []);

    /// <summary>
    /// Loads the sessions until the session with the id is found and matches, or the wait limit passes. Returns the last snapshot and the
    /// session as last seen (null when the server never showed it).
    /// </summary>
    public static async Task<(ActivitySnapshot Snapshot, SessionActivity? Session)> WaitForAsync(
        ActivityLoader loader,
        ConnectionSpec spec,
        int sessionId,
        Func<SessionActivity, bool> match)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            ActivitySnapshot snapshot = await loader.LoadAsync(spec, CancellationToken.None);
            SessionActivity? session = snapshot.Sessions.FirstOrDefault(candidate => candidate.SessionId == sessionId);
            // A login that sees only its own sessions never sees the other one: waiting would only add the wait limit to the run.
            if ((session is not null && match(session)) || snapshot.Visibility == ActivityVisibility.OwnSessionsOnly || clock.Elapsed > WaitLimit)
            {
                return (snapshot, session);
            }

            await Task.Delay(200);
        }
    }

    /// <summary>Loads the sessions until the session with the id is no longer listed, or the wait limit passes. True when it is gone.</summary>
    public static async Task<bool> WaitUntilGoneAsync(ActivityLoader loader, ConnectionSpec spec, int sessionId)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            ActivitySnapshot snapshot = await loader.LoadAsync(spec, CancellationToken.None);
            if (snapshot.Sessions.All(candidate => candidate.SessionId != sessionId))
            {
                return true;
            }

            if (clock.Elapsed > WaitLimit)
            {
                return false;
            }

            await Task.Delay(200);
        }
    }
}
