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
/// made exact where the grammar approximates: a PostgreSQL dollar quote ends only at its own tag. It also enumerates the code tokens of a
/// text, on the same scan, so that the states and the tokens never disagree.
/// </summary>
/// <remarks>
/// The state at an offset is the state in which a character inserted there would be. Right after an opening quote it is
/// <see cref="SqlLexicalState.String"/>; right after a closing quote, <see cref="SqlLexicalState.Code"/>; inside a line comment it is
/// <see cref="SqlLexicalState.Comment"/> up to the line end. A quote that another quote follows is an escaped pair, so the caret between
/// the two quotes of <c>''</c> is inside the string. A template placeholder (<c>{{…}}</c>) in code is opaque: it is one code token, so a quote
/// or a comment mark inside it starts nothing; it is code for the lexical state. The scan reads the whole text as far as the decision
/// needs it, and is linear in the text length.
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
            Piece piece = NextPiece(text, start, dialect);

            // The previous pieces end at or before the character before the offset, so that character lies in this piece.
            if (offset - 1 < piece.End)
            {
                return offset - 1 < piece.End - 1 ? piece.Inner : piece.Last;
            }

            start = piece.End;
        }

        return SqlLexicalState.Code;
    }

    /// <summary>
    /// The code tokens of a text, in order: words, quoted names (with their unquoted values), dots, commas, parentheses, semicolons,
    /// template placeholders and other tokens. White space, strings, comments and dollar-quoted bodies produce no tokens.
    /// </summary>
    /// <param name="text">The text, as the whole document.</param>
    /// <param name="dialect">The dialect whose rules apply.</param>
    /// <returns>The tokens, in text order, never overlapping.</returns>
    public static IReadOnlyList<SqlToken> Tokens(string text, SqlDialectKind dialect)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TokenList(text, dialect);
    }

    /// <summary>The code tokens of a text, as <see cref="Tokens"/> enumerates them.</summary>
    /// <param name="text">The text.</param>
    /// <param name="dialect">The dialect whose rules apply.</param>
    /// <returns>The tokens, in text order.</returns>
    internal static List<SqlToken> TokenList(string text, SqlDialectKind dialect)
    {
        var tokens = new List<SqlToken>();
        int start = 0;
        while (start < text.Length)
        {
            Piece piece = NextPiece(text, start, dialect);
            if (piece.Kind is { } kind)
            {
                string raw = text.Substring(start, piece.End - start);
                string value = kind == SqlTokenKind.QuotedName ? UnquotedValue(text, start, piece) : raw;
                tokens.Add(new SqlToken(kind, start, piece.End, raw, value));
            }

            start = piece.End;
        }

        return tokens;
    }

    /// <summary>Whether a character is part of a word: a letter, a digit or an underscore.</summary>
    /// <param name="c">The character.</param>
    /// <returns>True for a word character.</returns>
    internal static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>
    /// The states of one lexical piece: its characters take <see cref="Inner"/> except the last, which takes <see cref="Last"/>. A piece
    /// with a <see cref="Kind"/> is a code token; the others (white space, strings, comments) are not.
    /// </summary>
    /// <param name="End">The offset just after the piece.</param>
    /// <param name="Inner">The state of every character of the piece but the last.</param>
    /// <param name="Last">The state of the piece's last character.</param>
    /// <param name="Kind">The token kind, or null when the piece is not a token.</param>
    private readonly record struct Piece(int End, SqlLexicalState Inner, SqlLexicalState Last, SqlTokenKind? Kind);

    /// <summary>Reads the piece that starts at a position. Every piece is at least one character long.</summary>
    /// <param name="text">The text.</param>
    /// <param name="i">The position where the piece starts.</param>
    /// <param name="dialect">The dialect whose rules apply.</param>
    /// <returns>The piece.</returns>
    private static Piece NextPiece(string text, int i, SqlDialectKind dialect)
    {
        char c = text[i];
        int n = text.Length;
        bool hasNext = i + 1 < n;

        if (char.IsWhiteSpace(c))
        {
            return new Piece(i + 1, SqlLexicalState.Code, SqlLexicalState.Code, null);
        }

        if (c == '-' && hasNext && text[i + 1] == '-')
        {
            // A line comment runs to the line end; the line break itself is code.
            int newline = text.IndexOf('\n', i);
            int end = newline < 0 ? n : newline;
            return new Piece(end, SqlLexicalState.Comment, SqlLexicalState.Comment, null);
        }

        if (c == '/' && hasNext && text[i + 1] == '*')
        {
            return BlockComment(text, i);
        }

        if (c == '\'')
        {
            bool backslashEscapes = dialect == SqlDialectKind.PostgreSql && IsEscapeStringPrefix(text, i);
            return Quoted(text, i, '\'', SqlLexicalState.String, backslashEscapes, null);
        }

        if (c == '"')
        {
            return Quoted(text, i, '"', SqlLexicalState.QuotedName, backslashEscapes: false, SqlTokenKind.QuotedName);
        }

        if (c == '[' && dialect == SqlDialectKind.SqlServer)
        {
            return Quoted(text, i, ']', SqlLexicalState.QuotedName, backslashEscapes: false, SqlTokenKind.QuotedName);
        }

        if (c == '$' && dialect == SqlDialectKind.PostgreSql && DollarQuote(text, i) is { } dollar)
        {
            return dollar;
        }

        if (c == '{' && hasNext && text[i + 1] == '{' && (i == 0 || text[i - 1] != '\\'))
        {
            return Placeholder(text, i);
        }

        switch (c)
        {
            case '.':
                return Code(i + 1, SqlTokenKind.Dot);
            case ',':
                return Code(i + 1, SqlTokenKind.Comma);
            case '(':
                return Code(i + 1, SqlTokenKind.OpenParen);
            case ')':
                return Code(i + 1, SqlTokenKind.CloseParen);
            case ';':
                return Code(i + 1, SqlTokenKind.Semicolon);
        }

        if (IsWordChar(c))
        {
            // A run of word characters is a word unless it starts with a digit (a number), which is an other token.
            int end = WordEnd(text, i);
            return Code(end, char.IsDigit(c) ? SqlTokenKind.Other : SqlTokenKind.Word);
        }

        if (c is '@' or '#' or '$')
        {
            // Variables (@v, @@v), temporary names (#t, ##t) and positional parameters ($1): the sigil run, then the word characters.
            int j = i;
            while (j < n && text[j] == c)
            {
                j++;
            }

            return Code(WordEnd(text, j), SqlTokenKind.Other);
        }

        return Code(i + 1, SqlTokenKind.Other);
    }

    /// <summary>A code piece of one character or more, ending at <paramref name="end"/>.</summary>
    /// <param name="end">The offset just after the piece.</param>
    /// <param name="kind">The token kind.</param>
    /// <returns>The piece.</returns>
    private static Piece Code(int end, SqlTokenKind kind) => new(end, SqlLexicalState.Code, SqlLexicalState.Code, kind);

    /// <summary>The offset just after the run of word characters that starts at a position (the position itself when there is none).</summary>
    /// <param name="text">The text.</param>
    /// <param name="start">The position where the run starts.</param>
    /// <returns>The offset just after the run.</returns>
    private static int WordEnd(string text, int start)
    {
        int j = start;
        while (j < text.Length && IsWordChar(text[j]))
        {
            j++;
        }

        return j;
    }

    /// <summary>
    /// Reads a template placeholder from its opening <c>{{</c> (not written <c>\{{</c>): to the first <c>}}</c> on its line, or, when there is
    /// none, to the line's end.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="start">The position of the first brace.</param>
    /// <returns>The piece, a code token of kind <see cref="SqlTokenKind.Placeholder"/>.</returns>
    private static Piece Placeholder(string text, int start)
    {
        int bodyStart = start + 2;
        int newline = text.IndexOf('\n', bodyStart);
        int limit = newline < 0 ? text.Length : newline;
        int close = text.IndexOf("}}", bodyStart, limit - bodyStart, StringComparison.Ordinal);
        int end = close < 0 ? limit : close + 2;
        return Code(end, SqlTokenKind.Placeholder);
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
    /// <param name="kind">The token kind of the span, or null when it is not a token.</param>
    /// <returns>The piece; unclosed spans run to the end of the text.</returns>
    private static Piece Quoted(string text, int start, char close, SqlLexicalState state, bool backslashEscapes, SqlTokenKind? kind)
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

                return new Piece(j + 1, state, SqlLexicalState.Code, kind);
            }

            j++;
        }

        return new Piece(n, state, state, kind);
    }

    /// <summary>
    /// The unquoted value of a quoted name piece: the characters between the quotes, with each doubled closing character read once. An
    /// unclosed name has the characters after its opening quote.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="start">The position of the opening quote.</param>
    /// <param name="piece">The piece.</param>
    /// <returns>The value.</returns>
    private static string UnquotedValue(string text, int start, Piece piece)
    {
        char close = text[start] == '[' ? ']' : '"';
        bool closed = piece.Last == SqlLexicalState.Code;
        int contentEnd = closed ? piece.End - 1 : piece.End;
        string content = text.Substring(start + 1, contentEnd - start - 1);
        return content.Replace(new string(close, 2), close.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Reads a block comment from its opening <c>/*</c>. Comments nest: each <c>/*</c> inside opens another level, and the comment ends
    /// where the outermost level closes. An unclosed comment runs to the end of the text.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="start">The position of the opening <c>/</c>.</param>
    /// <returns>The piece.</returns>
    private static Piece BlockComment(string text, int start)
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
                    return new Piece(j, SqlLexicalState.Comment, SqlLexicalState.Code, null);
                }
            }
            else
            {
                j++;
            }
        }

        return new Piece(n, SqlLexicalState.Comment, SqlLexicalState.Comment, null);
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
    /// <returns>The piece, or null when no dollar quote starts at the position.</returns>
    private static Piece? DollarQuote(string text, int start)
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
            return new Piece(n, SqlLexicalState.String, SqlLexicalState.String, null);
        }

        return new Piece(close + delimiter.Length, SqlLexicalState.String, SqlLexicalState.Code, null);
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
