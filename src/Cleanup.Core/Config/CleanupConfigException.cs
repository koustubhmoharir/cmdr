namespace Cleanup.Core.Config;

/// <summary>
/// A cleanup configuration file could not be read, parsed or validated. The message names the file and, for a setting, the JSON path of the
/// offending value. <see cref="Detail"/>, <see cref="Pointer"/> and <see cref="OnKey"/> let an editor show the problem where it is.
/// </summary>
public sealed class CleanupConfigException : Exception
{
    /// <summary>Creates an exception whose <see cref="Detail"/> is the message and which has no <see cref="Pointer"/>.</summary>
    public CleanupConfigException(string message) : base(message)
    {
        Detail = message;
    }

    /// <summary>Creates an exception with the given detail and pointer.</summary>
    /// <param name="message">The message the application prints.</param>
    /// <param name="detail">The message without the <c>Configuration file '&lt;path&gt;': </c> prefix.</param>
    /// <param name="pointer">An RFC 6901 pointer to the value the problem is about, or null when there is none.</param>
    /// <param name="onKey">True when the problem is about the member that the pointer names, not the value it holds.</param>
    /// <param name="innerException">The exception that caused this one, or null.</param>
    public CleanupConfigException(string message, string detail, string? pointer, bool onKey = false, Exception? innerException = null)
        : base(message, innerException)
    {
        Detail = detail;
        Pointer = pointer;
        OnKey = onKey;
    }

    /// <summary>The problem without the file prefix that <see cref="Exception.Message"/> may start with.</summary>
    public string Detail { get; }

    /// <summary>An RFC 6901 JSON pointer to the value the problem is about, or null when the problem has no location.</summary>
    public string? Pointer { get; }

    /// <summary>True when the problem is about the member that <see cref="Pointer"/> names, rather than the value it holds.</summary>
    public bool OnKey { get; }
}
