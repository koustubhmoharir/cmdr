namespace Csvedit.Core.Formulas;

/// <summary>The lexical kinds of a formula.</summary>
internal enum FormulaTokenKind
{
    /// <summary>The end of the formula.</summary>
    End,
    /// <summary>An unexpected character or unclosed string.</summary>
    Invalid,
    /// <summary>The leading equals sign.</summary>
    Equal,
    /// <summary>A comparison operator.</summary>
    NotEqual, Less, LessEqual, Greater, GreaterEqual,
    /// <summary>A postfix percentage operator.</summary>
    Percent,
    /// <summary>A numeric literal.</summary>
    Number,
    /// <summary>A quoted string.</summary>
    String,
    /// <summary>A function name or reference endpoint.</summary>
    Word,
    /// <summary>A broken reference literal.</summary>
    BrokenReference,
    /// <summary>A range separator.</summary>
    Colon,
    /// <summary>A function argument separator.</summary>
    Comma,
    /// <summary>An opening parenthesis.</summary>
    Open,
    /// <summary>A closing parenthesis.</summary>
    Close,
    /// <summary>An addition operator or positive sign.</summary>
    Plus,
    /// <summary>A subtraction operator or negative sign.</summary>
    Minus,
    /// <summary>A multiplication operator.</summary>
    Multiply,
    /// <summary>A division operator.</summary>
    Divide,
    /// <summary>An exponentiation operator.</summary>
    Power,
    /// <summary>A concatenation operator.</summary>
    Concat,
}

/// <summary>A token's kind and its span in the source.</summary>
/// <param name="Kind">The lexical kind.</param>
/// <param name="Position">The zero-based UTF-16 position.</param>
/// <param name="Length">The number of UTF-16 code units in the token.</param>
internal readonly record struct FormulaToken(FormulaTokenKind Kind, int Position, int Length);

/// <summary>Reads the tokens of a formula, skipping whitespace outside strings.</summary>
internal sealed class FormulaLexer(string text)
{
    /// <summary>The next source position to scan.</summary>
    private int _position;

    /// <summary>Reads the next token or reports the end of the source.</summary>
    internal FormulaToken Next()
    {
        while (_position < text.Length && char.IsWhiteSpace(text[_position]))
        {
            _position++;
        }

        int start = _position;
        if (start == text.Length)
        {
            return new(FormulaTokenKind.End, start, 0);
        }

        char ch = text[_position++];
        FormulaTokenKind kind = ch switch
        {
            '=' => FormulaTokenKind.Equal,
            '<' => ReadComparison(FormulaTokenKind.Less, FormulaTokenKind.LessEqual, FormulaTokenKind.NotEqual),
            '>' => ReadComparison(FormulaTokenKind.Greater, FormulaTokenKind.GreaterEqual, FormulaTokenKind.Greater),
            '%' => FormulaTokenKind.Percent,
            ':' => FormulaTokenKind.Colon,
            ',' => FormulaTokenKind.Comma,
            '(' => FormulaTokenKind.Open,
            ')' => FormulaTokenKind.Close,
            '+' => FormulaTokenKind.Plus,
            '-' => FormulaTokenKind.Minus,
            '*' => FormulaTokenKind.Multiply,
            '/' => FormulaTokenKind.Divide,
            '^' => FormulaTokenKind.Power,
            '&' => FormulaTokenKind.Concat,
            '"' => ReadString(),
            '#' when text.AsSpan(start).StartsWith("#REF!", StringComparison.OrdinalIgnoreCase) => ReadBrokenReference(start),
            _ when char.IsAsciiLetter(ch) || ch == '$' => ReadWord(),
            _ when char.IsAsciiDigit(ch) || ch == '.' => ReadNumber(ch),
            _ => FormulaTokenKind.Invalid,
        };
        return new(kind, start, _position - start);
    }

    private FormulaTokenKind ReadComparison(FormulaTokenKind plain, FormulaTokenKind equal, FormulaTokenKind alternate)
    {
        if (_position < text.Length && text[_position] == '=') { _position++; return equal; }
        if (plain == FormulaTokenKind.Less && _position < text.Length && text[_position] == '>') { _position++; return alternate; }
        return plain;
    }

    /// <summary>Reads a string through its closing quote, passing over doubled quotes.</summary>
    private FormulaTokenKind ReadString()
    {
        while (_position < text.Length)
        {
            if (text[_position++] != '"')
            {
                continue;
            }

            if (_position == text.Length || text[_position] != '"')
            {
                return FormulaTokenKind.String;
            }

            _position++;
        }

        return FormulaTokenKind.Invalid;
    }

    /// <summary>Consumes the remainder of a broken reference literal.</summary>
    private FormulaTokenKind ReadBrokenReference(int start)
    {
        _position = start + "#REF!".Length;
        return FormulaTokenKind.BrokenReference;
    }

    /// <summary>Reads a function name or reference endpoint as one contiguous token.</summary>
    private FormulaTokenKind ReadWord()
    {
        while (_position < text.Length && (char.IsAsciiLetterOrDigit(text[_position]) || text[_position] == '$'))
        {
            _position++;
        }

        return FormulaTokenKind.Word;
    }

    /// <summary>Reads a numeric token, leaving validity and finiteness to the parser.</summary>
    private FormulaTokenKind ReadNumber(char first)
    {
        ReadDigits();
        if (first != '.' && _position < text.Length && text[_position] == '.')
        {
            _position++;
            ReadDigits();
        }

        if (_position < text.Length && text[_position] is 'E' or 'e')
        {
            _position++;
            if (_position < text.Length && text[_position] is '+' or '-')
            {
                _position++;
            }

            ReadDigits();
        }

        return FormulaTokenKind.Number;
    }

    /// <summary>Consumes consecutive ASCII digits.</summary>
    private void ReadDigits()
    {
        while (_position < text.Length && char.IsAsciiDigit(text[_position]))
        {
            _position++;
        }
    }
}
