namespace Cmdr.Core.Config;

/// <summary>
/// Thrown when a configuration file cannot be read or parsed. Besides the message the application prints, it carries the parts a
/// configuration check needs to report the problem where it is: <see cref="Detail"/> and <see cref="Pointer"/>.
/// </summary>
public sealed class ConfigException : Exception
{
    /// <summary>Creates an exception whose <see cref="Detail"/> is the message and which has no <see cref="Pointer"/>.</summary>
    public ConfigException(string message) : base(message)
    {
        Detail = message;
    }

    /// <summary>Creates an exception whose <see cref="Detail"/> is the message and which has no <see cref="Pointer"/>.</summary>
    public ConfigException(string message, Exception innerException) : base(message, innerException)
    {
        Detail = message;
    }

    /// <summary>Creates an exception with the given detail and pointer.</summary>
    /// <param name="message">The message the application prints.</param>
    /// <param name="detail">The message without the <c>Configuration file '&lt;path&gt;': </c> prefix, or for malformed JSON the parser's detail.</param>
    /// <param name="pointer">An RFC 6901 pointer to the value the problem is about, or null when there is none.</param>
    public ConfigException(string message, string detail, string? pointer) : base(message)
    {
        Detail = detail;
        Pointer = pointer;
    }

    /// <summary>Creates an exception with the given detail and pointer, and the exception that caused it.</summary>
    /// <param name="message">The message the application prints.</param>
    /// <param name="detail">The message without the file prefix, or the parser's detail for malformed JSON.</param>
    /// <param name="pointer">An RFC 6901 pointer to the value the problem is about, or null when there is none.</param>
    /// <param name="innerException">The exception that caused this one.</param>
    public ConfigException(string message, string detail, string? pointer, Exception innerException) : base(message, innerException)
    {
        Detail = detail;
        Pointer = pointer;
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
}
