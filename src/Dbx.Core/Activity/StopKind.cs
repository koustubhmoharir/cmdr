namespace Dbx.Core.Activity;

/// <summary>What became of a request to cancel a query or to kill a session.</summary>
public enum StopKind
{
    /// <summary>The server did what was asked.</summary>
    Done,

    /// <summary>The server refused, because the login lacks the permission. The message is the server's.</summary>
    NotAllowed,

    /// <summary>The session no longer exists, so there was nothing to cancel or kill.</summary>
    Gone,
}
