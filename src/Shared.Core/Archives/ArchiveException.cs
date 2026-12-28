namespace Shared.Core;

/// <summary>
/// An archive cannot be read or extracted: its content is not one that termex reads, it is damaged, or it is protected by a password.
/// The message is meant for the user. A more specific case derives from it, such as <see cref="ArchiveChangedException"/>.
/// </summary>
public class ArchiveException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message for the user.</param>
    public ArchiveException(string message) : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message for the user.</param>
    /// <param name="innerException">The exception that caused this one.</param>
    public ArchiveException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
