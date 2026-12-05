namespace Dbx.Core.Templates;

/// <summary>
/// A template that cannot be parsed: an unclosed or nested placeholder. The message gives the line
/// and column for the user; <see cref="Offset"/> gives the position for the code.
/// </summary>
public sealed class SqlTemplateException : DbxException
{
    /// <summary>
    /// Creates the exception.
    /// </summary>
    /// <param name="message">The message for the user, with the line and column.</param>
    /// <param name="offset">The zero-based index, in the template text, of the <c>{{</c> at fault.</param>
    public SqlTemplateException(string message, int offset)
        : base(message)
    {
        Offset = offset;
    }

    /// <summary>
    /// The zero-based index, in UTF-16 characters of the template text, of the <c>{{</c> that is
    /// unclosed or that contains a nested <c>{{</c>.
    /// </summary>
    public int Offset { get; }
}
