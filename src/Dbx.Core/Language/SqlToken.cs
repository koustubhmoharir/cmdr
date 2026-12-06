namespace Dbx.Core.Language;

/// <summary>The kinds of code token that <see cref="SqlScanner.Tokens"/> enumerates. Strings, comments and white space are not tokens.</summary>
public enum SqlTokenKind
{
    /// <summary>An unquoted name or keyword: letters, digits and underscores, not starting with a digit.</summary>
    Word,

    /// <summary>A quoted name: <c>"…"</c> on both dialects, <c>[…]</c> on SQL Server. Its value is the unquoted name.</summary>
    QuotedName,

    /// <summary>A dot.</summary>
    Dot,

    /// <summary>A comma.</summary>
    Comma,

    /// <summary>An opening parenthesis.</summary>
    OpenParen,

    /// <summary>A closing parenthesis.</summary>
    CloseParen,

    /// <summary>A semicolon.</summary>
    Semicolon,

    /// <summary>A template placeholder <c>{{…}}</c> in code: opaque, its text is the whole placeholder.</summary>
    Placeholder,

    /// <summary>Any other punctuation or operator, a number, a variable (<c>@v</c>, <c>@@v</c>), a temporary name (<c>#t</c>) or a positional parameter (<c>$1</c>).</summary>
    Other,
}

/// <summary>
/// A code token of query text: its kind, the offsets it covers and its text and value.
/// </summary>
/// <param name="Kind">The kind of the token.</param>
/// <param name="Start">The offset of the token's first character.</param>
/// <param name="End">The offset just after the token's last character.</param>
/// <param name="Text">The characters of the token as written, including the quotes of a quoted name.</param>
/// <param name="Value">The name without quotes for a quoted name (doubled closing characters read once; an unclosed name has the value so far); otherwise the text.</param>
public sealed record SqlToken(SqlTokenKind Kind, int Start, int End, string Text, string Value);
