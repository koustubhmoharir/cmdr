using Dbx.Core.Activity;

namespace Dbx.Core.Tests.Activity;

/// <summary>Builds sessions for the activity tests, with only the fields a test varies set to something other than the defaults.</summary>
internal static class ActivitySamples
{
    /// <summary>A session of the given state, with the given elapsed time in seconds (null when unknown) and query text.</summary>
    public static SessionActivity Session(
        int id,
        ActivityState state,
        double? seconds = null,
        string? database = null,
        string? query = null)
    {
        return new SessionActivity(
            SessionId: id,
            Database: database,
            User: "dbx_test",
            Host: null,
            Program: null,
            State: state,
            StateText: state.ToString(),
            Wait: null,
            BlockedBy: [],
            Elapsed: seconds is { } s ? TimeSpan.FromSeconds(s) : null,
            Started: null,
            Connected: null,
            Query: query,
            QueryHidden: false);
    }
}
