namespace Shared.Core;

/// <summary>
/// How serious a configuration problem is. An error means the application would reject the document; a warning means it would
/// load it but the value is suspicious.
/// </summary>
public enum ConfigCheckSeverity
{
    /// <summary>
    /// The application would reject the document.
    /// </summary>
    Error,

    /// <summary>
    /// The application would load the document, but the value is suspicious.
    /// </summary>
    Warning,
}

/// <summary>
/// A problem found in a configuration document.
/// </summary>
/// <param name="Severity">How serious the problem is.</param>
/// <param name="Message">The problem, as the application words it.</param>
/// <param name="Pointer">
/// An RFC 6901 JSON pointer to the value the problem is about, or to the member's key when <paramref name="OnKey"/> is true. The
/// empty string is the root value. Null means the whole document.
/// </param>
/// <param name="OnKey">True when the problem is about a member's name (a dictionary key) rather than its value.</param>
public sealed record ConfigCheckProblem(ConfigCheckSeverity Severity, string Message, string? Pointer, bool OnKey = false);
