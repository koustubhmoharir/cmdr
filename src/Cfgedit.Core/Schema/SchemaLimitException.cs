namespace Cfgedit.Core.Schema;

/// <summary>
/// A schema evaluation hit one of its bounds: a schema recursion on the same value, the keyword-evaluation budget, or the nesting
/// limit. The schema is hostile or too large, not the instance.
/// </summary>
public sealed class SchemaLimitException : CfgeditException
{
    /// <summary>Creates the exception.</summary>
    /// <param name="message">What bound was hit, and where.</param>
    public SchemaLimitException(string message) : base(message)
    {
    }
}
