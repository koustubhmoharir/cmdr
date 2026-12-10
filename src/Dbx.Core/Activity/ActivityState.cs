namespace Dbx.Core.Activity;

/// <summary>
/// What a session is doing, in the terms every provider maps onto: a query or request running, a transaction open while the session
/// waits for the client, an idle session, or a state dbx does not classify.
/// </summary>
public enum ActivityState
{
    /// <summary>The session is running a query or request.</summary>
    Running,

    /// <summary>The session has a transaction open and is waiting for the client to continue or end it.</summary>
    IdleInTransaction,

    /// <summary>The session is connected and has no query or transaction running.</summary>
    Idle,

    /// <summary>A state that the provider reports and dbx does not classify; <see cref="SessionActivity.StateText"/> names it.</summary>
    Other,
}
