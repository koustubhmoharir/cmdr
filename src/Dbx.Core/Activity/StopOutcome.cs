namespace Dbx.Core.Activity;

/// <summary>
/// The result of a cancel or kill. A permission refusal is an outcome, not an exception, so the view can show the server's words.
/// </summary>
/// <param name="Kind">What became of the request.</param>
/// <param name="Message">The server's message for <see cref="StopKind.NotAllowed"/>; null otherwise.</param>
public sealed record StopOutcome(StopKind Kind, string? Message)
{
    /// <summary>The outcome of a request the server carried out.</summary>
    public static StopOutcome Done() => new(StopKind.Done, null);

    /// <summary>The outcome of a request for a session that no longer exists.</summary>
    public static StopOutcome Gone() => new(StopKind.Gone, null);

    /// <summary>The outcome of a request the server refused.</summary>
    /// <param name="message">The server's message.</param>
    public static StopOutcome NotAllowed(string message) => new(StopKind.NotAllowed, message);
}
