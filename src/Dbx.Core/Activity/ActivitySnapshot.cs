namespace Dbx.Core.Activity;

/// <summary>
/// The sessions of a server at one load, in the order the server gave them, with what the login was allowed to see.
/// </summary>
/// <param name="Sessions">The sessions, other than the one the load runs on.</param>
/// <param name="Visibility">How much of the server the login may see.</param>
public sealed record ActivitySnapshot(IReadOnlyList<SessionActivity> Sessions, ActivityVisibility Visibility);
