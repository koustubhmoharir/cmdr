namespace Dbx.Core.Language;

/// <summary>The lexical states of query text, as the editor's highlighting and completion see them.</summary>
public enum SqlLexicalState
{
    /// <summary>Code: a place where a keyword, a name or a value is written.</summary>
    Code,

    /// <summary>Inside a string literal: <c>'…'</c>, <c>N'…'</c>, <c>E'…'</c> or a dollar-quoted body.</summary>
    String,

    /// <summary>Inside a comment: <c>--</c> to the end of the line, or a block comment (nested).</summary>
    Comment,

    /// <summary>Inside a quoted name: <c>"…"</c> on both dialects, <c>[…]</c> on SQL Server.</summary>
    QuotedName,
}

/// <summary>
/// The lexical state of a position in query text, by the rules of the editor's grammars (<c>SqlServer.xshd</c> and <c>PostgreSql.xshd</c>),
/// made exact where the grammar approximates: a PostgreSQL dollar quote ends only at its own tag.
/// </summary>
/// <remarks>
/// The state at an offset is the state in which a character inserted there would be. Right after an opening quote it is
/// <see cref="SqlLexicalState.String"/>; right after a closing quote, <see cref="SqlLexicalState.Code"/>; inside a line comment it is
/// <see cref="SqlLexicalState.Comment"/> up to the line end. A quote that another quote follows is an escaped pair, so the caret between
/// the two quotes of <c>''</c> is inside the string. Placeholders (<c>{{…}}</c>) do not change the lexical state. The scan reads the whole
/// text as far as the decision needs it, and is linear in the text length.
/// </remarks>
public static class SqlScanner
{
    /// <summary>
    /// The lexical state at an offset of a text: the state of the character before the offset, where a multi-character delimiter counts
    /// as the state it opens or closes (see the remarks).
    /// </summary>
    /// <param name="text">The text, as the whole document.</param>
    /// <param name="offset">The caret offset, from 0 to the text's length.</param>
    /// <param name="dialect">The dialect whose rules apply.</param>
    /// <returns>The state at the offset; <see cref="SqlLexicalState.Code"/> at offset 0.</returns>
    public static SqlLexicalState StateAt(string text, int offset, SqlDialectKind dialect)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, text.Length);

        if (offset == 0)
        {
            return SqlLexicalState.Code;
        }

        int start = 0;
        while (start < text.Length)
        {
            Token token = NextToken(text, start, dialect);

            // The previous tokens end at or before the character before the offset, so that character lies in this token.
            if (offset - 1 < token.End)
            {
                return offset - 1 < token.End - 1 ? token.Inner : token.Last;
            }

            start = token.End;
        }

        return SqlLexicalState.Code;
    }

    /// <summary>Whether a character is part of a word: a letter, a digit or an underscore.</summary>
    /// <param name="c">The character.</param>
    /// <returns>True for a word character.</returns>
    internal static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>The states of one lexical token: its characters take <see cref="Inner"/> except the last, which takes <see cref="Last"/>.</summary>
    /// <param name="End">The offset just after the token.</param>
    /// <param name="Inner">The state of every character of the token but the last.</param>
    /// <param name="Last">The state of the token's last character.</param>
    private readonly record struct Token(int End, SqlLexicalState Inner, SqlLexicalState Last);

    /// <summary>Reads the token that starts at a position. Every token is at least one character long.</summary>
    /// <param name="text">The text.</param>
    /// <param name="i">The position where the token starts.</param>
    /// <param name="dialect">The dialect whose rules apply.</param>
    /// <returns>The token.</returns>
    private static Token NextToken(string text, int i, SqlDialectKind dialect)
    {
        char c = text[i];
        bool hasNext = i + 1 < text.Length;

        if (c == '-' && hasNext && text[i + 1] == '-')
        {
            // A line comment runs to the line end; the line break itself is code.
            int newline = text.IndexOf('\n', i);
            int end = newline < 0 ? text.Length : newline;
            return new Token(end, SqlLexicalState.Comment, SqlLexicalState.Comment);
        }

        if (c == '/' && hasNext && text[i + 1] == '*')
        {
            return BlockComment(text, i);
        }

        if (c == '\'')
        {
            bool backslashEscapes = dialect == SqlDialectKind.PostgreSql && IsEscapeStringPrefix(text, i);
            return Quoted(text, i, '\'', SqlLexicalState.String, backslashEscapes);
        }

        if (c == '"')
        {
            return Quoted(text, i, '"', SqlLexicalState.QuotedName, backslashEscapes: false);
        }

        if (c == '[' && dialect == SqlDialectKind.SqlServer)
        {
            return Quoted(text, i, ']', SqlLexicalState.QuotedName, backslashEscapes: false);
        }

        if (c == '$' && dialect == SqlDialectKind.PostgreSql && DollarQuote(text, i) is { } dollar)
        {
            return dollar;
        }

        return new Token(i + 1, SqlLexicalState.Code, SqlLexicalState.Code);
    }

    /// <summary>
    /// Reads a quoted span from its opening character. A doubled closing character is an escaped one and stays in the span. A backslash
    /// escapes the next character when <paramref name="backslashEscapes"/> is set (PostgreSQL <c>E'…'</c>).
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="start">The position of the opening character.</param>
    /// <param name="close">The closing character.</param>
    /// <param name="state">The state of the span's contents.</param>
    /// <param name="backslashEscapes">Whether a backslash escapes the next character.</param>
    /// <returns>The token; unclosed spans run to the end of the text.</returns>
    private static Token Quoted(string text, int start, char close, SqlLexicalState state, bool backslashEscapes)
    {
        int n = text.Length;
        int j = start + 1;
        while (j < n)
        {
            char ch = text[j];
            if (backslashEscapes && ch == '\\')
            {
                j += 2;
                continue;
            }

            if (ch == close)
            {
                if (j + 1 < n && text[j + 1] == close)
                {
                    j += 2;
                    continue;
                }

                return new Token(j + 1, state, SqlLexicalState.Code);
            }

            j++;
        }

        return new Token(n, state, state);
    }

    /// <summary>
    /// Reads a block comment from its opening <c>/*</c>. Comments nest: each <c>/*</c> inside opens another level, and the comment ends
    /// where the outermost level closes. An unclosed comment runs to the end of the text.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="start">The position of the opening <c>/</c>.</param>
    /// <returns>The token.</returns>
    private static Token BlockComment(string text, int start)
    {
        int n = text.Length;
        int depth = 1;
        int j = start + 2;
        while (j < n)
        {
            if (text[j] == '/' && j + 1 < n && text[j + 1] == '*')
            {
                depth++;
                j += 2;
            }
            else if (text[j] == '*' && j + 1 < n && text[j + 1] == '/')
            {
                depth--;
                j += 2;
                if (depth == 0)
                {
                    return new Token(j, SqlLexicalState.Comment, SqlLexicalState.Code);
                }
            }
            else
            {
                j++;
            }
        }

        return new Token(n, SqlLexicalState.Comment, SqlLexicalState.Comment);
    }

    /// <summary>
    /// Whether the quote at a position is an <c>E'…'</c> string: an <c>E</c> that is not part of a longer word stands just before it.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="quote">The position of the quote.</param>
    /// <returns>True for a PostgreSQL escape string.</returns>
    private static bool IsEscapeStringPrefix(string text, int quote)
    {
        if (quote < 1 || (text[quote - 1] != 'E' && text[quote - 1] != 'e'))
        {
            return false;
        }

        return quote < 2 || !IsWordChar(text[quote - 2]);
    }

    /// <summary>
    /// Reads a PostgreSQL dollar quote at a position, if one starts there: <c>$$</c> or <c>$tag$</c> with a tag of ASCII letters, digits and
    /// underscores that does not start with a digit. A <c>$</c> preceded by a word character or by another <c>$</c> starts nothing, so
    /// <c>a$b$</c> and <c>$1</c> are not dollar quotes. The body ends at the same delimiter, compared exactly (case-sensitive).
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="start">The position of the <c>$</c>.</param>
    /// <returns>The token, or null when no dollar quote starts at the position.</returns>
    private static Token? DollarQuote(string text, int start)
    {
        int n = text.Length;
        if (start > 0 && (IsWordChar(text[start - 1]) || text[start - 1] == '$'))
        {
            return null;
        }

        int j = start + 1;
        if (j < n && IsTagStart(text[j]))
        {
            j++;
            while (j < n && IsTagChar(text[j]))
            {
                j++;
            }
        }

        if (j >= n || text[j] != '$')
        {
            return null;
        }

        string delimiter = text.Substring(start, j - start + 1);
        int close = text.IndexOf(delimiter, j + 1, StringComparison.Ordinal);
        if (close < 0)
        {
            return new Token(n, SqlLexicalState.String, SqlLexicalState.String);
        }

        return new Token(close + delimiter.Length, SqlLexicalState.String, SqlLexicalState.Code);
    }

    /// <summary>Whether a character may start a dollar-quote tag: an ASCII letter or underscore.</summary>
    /// <param name="c">The character.</param>
    /// <returns>True for a tag's first character.</returns>
    private static bool IsTagStart(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_';

    /// <summary>Whether a character may continue a dollar-quote tag: an ASCII letter, digit or underscore.</summary>
    /// <param name="c">The character.</param>
    /// <returns>True for a tag character.</returns>
    private static bool IsTagChar(char c) => IsTagStart(c) || (c >= '0' && c <= '9');
}
