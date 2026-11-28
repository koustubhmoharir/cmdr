namespace Logvu.Core.Config;

/// <summary>
/// A logvu configuration file could not be read, parsed or validated. The message names the file and, for a setting, the
/// JSON path of the offending value. Besides the message the application prints, it carries the parts a configuration check
/// needs to report the problem where it is: <see cref="Detail"/>, <see cref="Pointer"/> and <see cref="OnKey"/>.
/// </summary>
public sealed class LogvuConfigException : Exception
{
    /// <summary>Creates an exception whose <see cref="Detail"/> is the message and which has no <see cref="Pointer"/>.</summary>
    /// <param name="message">The message, naming the configuration file.</param>
    public LogvuConfigException(string message) : base(message)
    {
        Detail = message;
    }

    /// <summary>Creates an exception whose <see cref="Detail"/> is the message and which has no <see cref="Pointer"/>.</summary>
    /// <param name="message">The message, naming the configuration file.</param>
    /// <param name="innerException">The exception that caused this one.</param>
    public LogvuConfigException(string message, Exception innerException) : base(message, innerException)
    {
        Detail = message;
    }

    /// <summary>Creates an exception with the given detail and pointer.</summary>
    /// <param name="message">The message the application prints.</param>
    /// <param name="detail">The message without the <c>Configuration file '&lt;path&gt;': </c> prefix, or for malformed JSON the parser's detail.</param>
    /// <param name="pointer">An RFC 6901 pointer to the value the problem is about, or null when there is none.</param>
    /// <param name="onKey">True when the problem is about the member named by the pointer's last segment (a style name), not its value.</param>
    /// <param name="innerException">The exception that caused this one, or null.</param>
    public LogvuConfigException(string message, string detail, string? pointer, bool onKey = false, Exception? innerException = null)
        : base(message, innerException)
    {
        Detail = detail;
        Pointer = pointer;
        OnKey = onKey;
    }

    /// <summary>
    /// The problem without the <c>Configuration file '&lt;path&gt;': </c> prefix that <see cref="Exception.Message"/> may start with. For
    /// malformed JSON it is the parser's text, without the file and position. Equal to the message when there is no prefix.
    /// </summary>
    public string Detail { get; }

    /// <summary>
    /// An RFC 6901 JSON pointer to the value the problem is about (in the file that was read), or null when the problem has no
    /// location in the document. The empty string is the root value.
    /// </summary>
    public string? Pointer { get; }

    /// <summary>
    /// True when the problem is about the member that <see cref="Pointer"/> names (a style name, or an unknown member), rather than
    /// the value it holds. The parent object of the pointer has that key.
    /// </summary>
    public bool OnKey { get; }
}
