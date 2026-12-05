using Shared.Core;

namespace Dbx.Core.Config;

/// <summary>
/// A dbx configuration file could not be read, parsed or validated. The message names the file and the first problem; it carries
/// every error in <see cref="Problems"/>, so that a check can show them all at their pointers. Like the message, no problem names
/// a password or a resolved secret value.
/// </summary>
public sealed class DbxConfigException : DbxException
{
    /// <summary>
    /// Creates the exception from the file's errors, in the order the file gives them.
    /// </summary>
    /// <param name="message">The message the application prints: the file, the first problem, and how many more there are.</param>
    /// <param name="detail">The first problem without the file prefix.</param>
    /// <param name="pointer">An RFC 6901 pointer to the value the first problem is about, or null when it has no location.</param>
    /// <param name="onKey">True when the first problem is about a member name rather than its value.</param>
    /// <param name="problems">Every error found. Never empty.</param>
    /// <param name="innerException">The exception that caused this one, or null.</param>
    public DbxConfigException(
        string message,
        string detail,
        string? pointer,
        bool onKey,
        IReadOnlyList<ConfigCheckProblem> problems,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Detail = detail;
        Pointer = pointer;
        OnKey = onKey;
        Problems = problems;
    }

    /// <summary>The first problem, without the <c>Configuration file '&lt;path&gt;': </c> prefix that <see cref="Exception.Message"/> starts with.</summary>
    public string Detail { get; }

    /// <summary>An RFC 6901 pointer to the value of the first problem, or null when the problem has no location in the document.</summary>
    public string? Pointer { get; }

    /// <summary>True when the first problem is about the member that <see cref="Pointer"/> names, rather than its value.</summary>
    public bool OnKey { get; }

    /// <summary>Every error the file has, in the order the file gives them. Warnings are not included: they never stop a load.</summary>
    public IReadOnlyList<ConfigCheckProblem> Problems { get; }
}
