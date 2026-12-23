namespace Mdedit.Core.Asciidoc;

/// <summary>The kinds of delimited block.</summary>
internal enum DelimiterKind
{
    /// <summary><c>--</c></summary>
    Open,

    /// <summary><c>----</c></summary>
    Listing,

    /// <summary><c>....</c></summary>
    Literal,

    /// <summary><c>====</c></summary>
    Example,

    /// <summary><c>****</c></summary>
    Sidebar,

    /// <summary><c>____</c></summary>
    Quote,

    /// <summary><c>++++</c></summary>
    Pass,

    /// <summary><c>|===</c>, <c>,===</c>, <c>:===</c> or <c>!===</c></summary>
    Table,

    /// <summary><c>////</c></summary>
    Comment,

    /// <summary>Three backticks, with a language.</summary>
    Fenced,
}

/// <summary>The kinds of list.</summary>
internal enum ListKind
{
    Unordered,
    Ordered,
    Description,
    Callout,
}

/// <summary>A list item line.</summary>
/// <param name="Kind">The kind of list.</param>
/// <param name="Marker">
/// What the items of one list share: the marker of a bullet item, the style of an ordered one (<c>1.</c> stands for every
/// written number), <c>&lt;1&gt;</c> for a callout, the delimiter of a description term.
/// </param>
/// <param name="MarkerStart">Where the marker starts in the line's content; for a description, where the term starts.</param>
/// <param name="MarkerLength">The length of the marker as written; for a description, of the term.</param>
/// <param name="TextStart">Where the item's text starts in the line's content, or -1 for a term with no text on its line.</param>
internal readonly record struct ListMatch(ListKind Kind, string Marker, int MarkerStart, int MarkerLength, int TextStart);

/// <summary>Recognises the lines that start or end a construct. Each rule reads one line's content, without trailing blanks.</summary>
internal static class LineRules
{
    /// <summary>The kind of the delimited block that a line opens, or null. The same line closes it (three backticks for a fence).</summary>
    public static DelimiterKind? Delimiter(ReadOnlySpan<char> line)
    {
        if (line.Length < 2)
        {
            return null;
        }

        if (line.Length == 2)
        {
            return line is "--" ? DelimiterKind.Open : null;
        }

        if (line.StartsWith("```"))
        {
            // The language follows the fence; a fence of four backticks is not one.
            return line.Length > 3 && line[3] == '`' ? null : DelimiterKind.Fenced;
        }

        if (line.Length < 4)
        {
            return null;
        }

        DelimiterKind? kind = line[0] switch
        {
            '-' => DelimiterKind.Listing,
            '.' => DelimiterKind.Literal,
            '=' => DelimiterKind.Example,
            '*' => DelimiterKind.Sidebar,
            '_' => DelimiterKind.Quote,
            '+' => DelimiterKind.Pass,
            '/' => DelimiterKind.Comment,
            '|' or ',' or ':' or '!' => DelimiterKind.Table,
            _ => null,
        };
        if (kind is null)
        {
            return null;
        }

        char tail = kind == DelimiterKind.Table ? '=' : line[0];
        return Chars.Repeats(line, tail, 1) == line.Length - 1 ? kind : null;
    }

    /// <summary>Whether a line is a block attribute line, <c>[…]</c>, or a block anchor, <c>[[…]]</c>.</summary>
    public static bool IsBlockAttributes(ReadOnlySpan<char> line)
    {
        if (line.Length < 2 || line[0] != '[' || line[^1] != ']')
        {
            return false;
        }

        if (line.Length == 2)
        {
            return true;
        }

        if (line[1] == '[')
        {
            return TryBlockAnchor(line, out _, out _);
        }

        char first = line[1];
        return Chars.IsWord(first) || first is '.' or '#' or '%' or '{' or ',' or '"' or '\'';
    }

    /// <summary><c>[[id]]</c> or <c>[[id,reftext]]</c> alone on a line; the empty <c>[[]]</c> gives an empty id.</summary>
    public static bool TryBlockAnchor(ReadOnlySpan<char> line, out string id, out string? reftext)
    {
        id = string.Empty;
        reftext = null;
        if (line.Length < 4 || !line.StartsWith("[[") || !line.EndsWith("]]"))
        {
            return false;
        }

        ReadOnlySpan<char> inner = line[2..^2];
        if (inner.IsEmpty)
        {
            return true;
        }

        int length = Chars.IdLength(inner, 0);
        if (length == 0)
        {
            return false;
        }

        id = inner[..length].ToString();
        if (length == inner.Length)
        {
            return true;
        }

        if (inner[length] != ',')
        {
            return false;
        }

        ReadOnlySpan<char> rest = inner[(length + 1)..].TrimStart(' ');
        reftext = rest.ToString();
        return !rest.IsEmpty;
    }

    /// <summary>A block title, <c>.Title</c>.</summary>
    public static bool IsBlockTitle(ReadOnlySpan<char> line)
    {
        if (line.Length < 2 || line[0] != '.')
        {
            return false;
        }

        int index = line[1] == '.' ? 2 : 1;
        return index < line.Length && line[index] is not (' ' or '\t' or '.');
    }

    /// <summary>A line comment: two slashes, not three or more.</summary>
    public static bool IsLineComment(ReadOnlySpan<char> line) => line.StartsWith("//") && (line.Length == 2 || line[2] != '/');

    /// <summary>A <c>ifdef</c>, <c>ifndef</c>, <c>ifeval</c> or <c>endif</c> directive.</summary>
    public static bool IsConditional(ReadOnlySpan<char> line)
    {
        if (line.IsEmpty || line[^1] != ']' || line[0] is not ('i' or 'e'))
        {
            return false;
        }

        int name = line.StartsWith("ifdef::") ? 7
            : line.StartsWith("ifndef::") ? 8
            : line.StartsWith("ifeval::") ? 8
            : line.StartsWith("endif::") ? 7
            : 0;
        if (name == 0)
        {
            return false;
        }

        ReadOnlySpan<char> rest = line[name..];
        int bracket = rest.IndexOf('[');
        return bracket >= 0 && rest[..bracket].IndexOfAny(' ', '\t') < 0;
    }

    /// <summary>A comment or a conditional directive: a line that is shown dim and takes no part in the structure around it.</summary>
    public static bool IsAside(ReadOnlySpan<char> line) => IsLineComment(line) || IsConditional(line);

    /// <summary>An include directive, <c>include::target[attributes]</c>.</summary>
    /// <param name="line">The line's content.</param>
    /// <param name="targetLength">The length of the target, which starts at 9.</param>
    public static bool TryInclude(ReadOnlySpan<char> line, out int targetLength)
    {
        targetLength = 0;
        if (!line.StartsWith("include::") || line[^1] != ']')
        {
            return false;
        }

        int bracket = line[9..].IndexOf('[');
        if (bracket <= 0 || Chars.IsBlank(line[9]) || Chars.IsBlank(line[9 + bracket - 1]))
        {
            return false;
        }

        targetLength = bracket;
        return true;
    }

    /// <summary>An admonition paragraph, <c>NOTE: text</c>: the length of the label and the blanks after it, or 0.</summary>
    public static int Admonition(ReadOnlySpan<char> line, out string name)
    {
        foreach (string label in (ReadOnlySpan<string>)["NOTE", "TIP", "IMPORTANT", "WARNING", "CAUTION"])
        {
            if (line.StartsWith(label) && line.Length > label.Length + 1 && line[label.Length] == ':' && Chars.IsBlank(line[label.Length + 1]))
            {
                name = label;
                return label.Length + 1 + Chars.Blanks(line, label.Length + 1);
            }
        }

        name = string.Empty;
        return 0;
    }

    /// <summary>A bullet, ordered or callout item, or a description term.</summary>
    public static ListMatch? ListItem(ReadOnlySpan<char> line) =>
        Callout(line) ?? Unordered(line) ?? Ordered(line) ?? Description(line, null);

    /// <summary>A bullet item: <c>-</c>, asterisks or a bullet character, then a blank and the text.</summary>
    public static ListMatch? Unordered(ReadOnlySpan<char> line)
    {
        int start = Chars.Blanks(line);
        if (start >= line.Length)
        {
            return null;
        }

        int length = line[start] switch
        {
            '-' or '\u2022' => 1,
            '*' => Chars.Repeats(line, '*', start),
            _ => 0,
        };
        return length == 0 ? null : Item(line, ListKind.Unordered, line.Slice(start, length).ToString(), start, length);
    }

    /// <summary>An ordered item: <c>.</c>, <c>1.</c>, <c>a.</c> or <c>i)</c>, then a blank and the text.</summary>
    public static ListMatch? Ordered(ReadOnlySpan<char> line)
    {
        int start = Chars.Blanks(line);
        if (start >= line.Length)
        {
            return null;
        }

        char first = line[start];
        if (first == '.')
        {
            int dots = Chars.Repeats(line, '.', start);
            return Item(line, ListKind.Ordered, line.Slice(start, dots).ToString(), start, dots);
        }

        int digits = start;
        while (digits < line.Length && char.IsAsciiDigit(line[digits]))
        {
            digits++;
        }

        if (digits > start)
        {
            return digits < line.Length && line[digits] == '.' ? Item(line, ListKind.Ordered, "1.", start, digits - start + 1) : null;
        }

        int roman = start;
        while (roman < line.Length && "IVXivx".Contains(line[roman]))
        {
            roman++;
        }

        if (roman > start && roman < line.Length && line[roman] == ')')
        {
            return Item(line, ListKind.Ordered, char.IsAsciiLetterLower(first) ? "i)" : "I)", start, roman - start + 1);
        }

        if (char.IsAsciiLetter(first) && start + 1 < line.Length && line[start + 1] == '.')
        {
            return Item(line, ListKind.Ordered, char.IsAsciiLetterLower(first) ? "a." : "A.", start, 2);
        }

        return null;
    }

    /// <summary>A callout item: <c>&lt;1&gt;</c> or <c>&lt;.&gt;</c> at the start of the line, then a blank and the text.</summary>
    public static ListMatch? Callout(ReadOnlySpan<char> line)
    {
        if (line.Length < 3 || line[0] != '<')
        {
            return null;
        }

        int index = 1;
        if (line[1] == '.')
        {
            index = 2;
        }
        else
        {
            while (index < line.Length && char.IsAsciiDigit(line[index]))
            {
                index++;
            }
        }

        return index > 1 && index < line.Length && line[index] == '>' ? Item(line, ListKind.Callout, "<1>", 0, index + 1) : null;
    }

    /// <summary>
    /// A description term: text, then <c>::</c>, <c>:::</c>, <c>::::</c> or <c>;;</c>, then the end of the line or a blank and the
    /// description.
    /// </summary>
    /// <param name="line">The line's content.</param>
    /// <param name="sibling">The delimiter the term must have, for the next term of a list, or null for any.</param>
    public static ListMatch? Description(ReadOnlySpan<char> line, string? sibling)
    {
        int start = Chars.Blanks(line);
        if (start >= line.Length || (line.StartsWith("//") && (line.Length == 2 || line[2] != '/')))
        {
            return null;
        }

        for (int index = start + 1; index + 1 < line.Length; index++)
        {
            char c = line[index];
            if (c is not (':' or ';') || line[index + 1] != c)
            {
                continue;
            }

            if (c == ';')
            {
                if (sibling is null or ";;" && EndsTerm(line, index + 2))
                {
                    return Term(line, ";;", start, index);
                }

                continue;
            }

            if (sibling is not null)
            {
                // The term before a sibling's delimiter does not end in a colon.
                if (sibling[0] == ':' && line[index - 1] != ':' && line[index..].StartsWith(sibling) && EndsTerm(line, index + sibling.Length))
                {
                    return Term(line, sibling, start, index);
                }

                continue;
            }

            int colons = 2;
            while (colons < 4 && index + colons < line.Length && line[index + colons] == ':')
            {
                colons++;
            }

            for (int length = colons; length >= 2; length--)
            {
                if (EndsTerm(line, index + length))
                {
                    return Term(line, line.Slice(index, length).ToString(), start, index);
                }
            }
        }

        return null;
    }

    /// <summary>An ATX section title, <c>== Title</c> or <c>## Title</c>, optionally with the same marks after it.</summary>
    /// <param name="line">The line's content.</param>
    /// <param name="level">The level: 0 for one mark.</param>
    /// <param name="start">Where the title starts.</param>
    /// <param name="end">Where the title ends.</param>
    public static bool TryAtxTitle(ReadOnlySpan<char> line, out int level, out int start, out int end)
    {
        level = 0;
        start = 0;
        end = line.Length;
        if (line.IsEmpty || line[0] is not ('=' or '#'))
        {
            return false;
        }

        int marks = Chars.Repeats(line, line[0]);
        int blanks = Chars.Blanks(line, marks);
        if (marks > 6 || blanks == 0 || marks + blanks >= line.Length)
        {
            return false;
        }

        level = marks - 1;
        start = marks + blanks;
        if (end - marks - 1 > start && line.EndsWith(line[..marks]) && Chars.IsBlank(line[end - marks - 1]))
        {
            end -= marks;
            while (end > start && Chars.IsBlank(line[end - 1]))
            {
                end--;
            }
        }

        return true;
    }

    /// <summary>A two-line (setext) section title: the title, then an underline of about the same length. Returns the level, or -1.</summary>
    public static int SetextLevel(ReadOnlySpan<char> title, ReadOnlySpan<char> underline)
    {
        if (underline.Length < 2 || title.IsEmpty || title[0] == '.')
        {
            return -1;
        }

        int level = "=-~^+".IndexOf(underline[0]);
        if (level < 0 || Chars.Repeats(underline, underline[0]) != underline.Length || Math.Abs(title.Length - underline.Length) >= 2)
        {
            return -1;
        }

        foreach (char c in title)
        {
            if (char.IsLetterOrDigit(c))
            {
                return level;
            }
        }

        return -1;
    }

    private static ListMatch? Item(ReadOnlySpan<char> line, ListKind kind, string marker, int start, int length)
    {
        int blanks = Chars.Blanks(line, start + length);
        return blanks == 0 || start + length + blanks >= line.Length
            ? null
            : new ListMatch(kind, marker, start, length, start + length + blanks);
    }

    private static bool EndsTerm(ReadOnlySpan<char> line, int index) => index >= line.Length || Chars.IsBlank(line[index]);

    private static ListMatch Term(ReadOnlySpan<char> line, string delimiter, int start, int end)
    {
        int after = end + delimiter.Length;
        int text = after + Chars.Blanks(line, after);
        return new ListMatch(ListKind.Description, delimiter, start, end - start, text < line.Length ? text : -1);
    }
}
