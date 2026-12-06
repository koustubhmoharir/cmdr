namespace Dbx.Core.Language;

/// <summary>
/// What the editor offers at a caret: the range that an item replaces, the items (texts to insert, already cased), and whether the popup
/// opens by itself.
/// </summary>
/// <param name="Start">The offset where the replaced range starts: the word before the caret, or the name after a placeholder sigil.</param>
/// <param name="Length">The length of the replaced range, up to the caret. May be zero.</param>
/// <param name="Items">The texts to insert, in display order, never empty.</param>
/// <param name="OpensAutomatically">Whether the popup opens by itself: in a placeholder always, in code once two letters are typed.</param>
public sealed record CompletionResult(int Start, int Length, IReadOnlyList<string> Items, bool OpensAutomatically);

/// <summary>
/// The completion offered at a caret of query text (Dbx.Core, pure: no Terminal.Gui). Two contexts: a template placeholder, and code.
/// </summary>
/// <remarks>
/// <para>
/// <b>Placeholder context</b> comes first, whatever the lexical state, because placeholders work inside strings and comments too. The
/// caret is in it when the nearest <c>{{</c> on its line that is not written <c>\{{</c> has no <c>}}</c> between it and the caret. The
/// text after <c>{{</c> is a sigil and a name: <c>.</c>, <c>.#</c> and <c>.^</c> offer the connection's variables; <c>@</c> offers the
/// parameter names used elsewhere in the text as <c>{{@name</c> (the one at the caret excluded); <c>^</c> offers <c>now</c>,
/// <c>true</c> and <c>false</c>. A bare <c>{{</c>, <c>{{#</c> and a name with a character other than a letter, digit or underscore offer
/// nothing, and inside a placeholder the code context is never used. The popup is wanted in a placeholder as soon as the sigil is typed,
/// so <see cref="CompletionResult.OpensAutomatically"/> is always true there.
/// </para>
/// <para>
/// <b>Code context</b>: the scanner's state at the caret is code, and the caret ends a word (letters, digits and underscores, not starting
/// with a digit, with no word character after the caret). The items are the dialect's keywords, functions and types that start with the
/// word, ignoring case. They are upper case when the word has letters and all of them are upper case, else lower case. The popup opens by
/// itself at two or more letters. An empty word offers nothing.
/// </para>
/// <para>
/// Nothing is offered when there are no items, or when the only item equals the typed word ignoring case.
/// </para>
/// </remarks>
public static class SqlCompletion
{
    /// <summary>The words that the placeholder context offers after the <c>^</c> sigil.</summary>
    private static readonly string[] KeywordPlaceholders = ["now", "true", "false"];

    /// <summary>
    /// The completion at a caret, or null when nothing applies.
    /// </summary>
    /// <param name="text">The text of the editor, as the whole document.</param>
    /// <param name="caret">The caret offset, from 0 to the text's length.</param>
    /// <param name="vocabulary">The vocabulary of the dialect: <see cref="SqlVocabulary.SqlServer"/> or <see cref="SqlVocabulary.PostgreSql"/>.</param>
    /// <param name="variables">The connection's variable names, for <c>{{.key}}</c>.</param>
    /// <returns>The completion, or null.</returns>
    public static CompletionResult? Complete(string text, int caret, SqlVocabulary vocabulary, IReadOnlyCollection<string> variables)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(vocabulary);
        ArgumentNullException.ThrowIfNull(variables);
        ArgumentOutOfRangeException.ThrowIfNegative(caret);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(caret, text.Length);

        int open = FindOpenPlaceholder(text, caret);
        if (open >= 0)
        {
            return CompletePlaceholder(text, caret, open, variables);
        }

        return CompleteCode(text, caret, vocabulary);
    }

    /// <summary>
    /// The position of the <c>{{</c> that the caret is in, on the caret's line: the nearest one not written <c>\{{</c>, when no <c>}}</c> lies
    /// between it and the caret.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="caret">The caret offset.</param>
    /// <returns>The offset of the <c>{{</c>, or -1 when the caret is in no open placeholder.</returns>
    private static int FindOpenPlaceholder(string text, int caret)
    {
        int lineStart = caret > 0 ? text.LastIndexOf('\n', caret - 1) + 1 : 0;

        // Scanning back from the caret: a closing "}}" first means the placeholders before it are closed.
        for (int p = caret - 2; p >= lineStart; p--)
        {
            if (text[p] == '}' && text[p + 1] == '}')
            {
                return -1;
            }

            if (text[p] == '{' && text[p + 1] == '{' && (p == 0 || text[p - 1] != '\\'))
            {
                return p;
            }
        }

        return -1;
    }

    /// <summary>The completion in a placeholder whose <c>{{</c> is at <paramref name="open"/>.</summary>
    /// <param name="text">The text.</param>
    /// <param name="caret">The caret offset.</param>
    /// <param name="open">The offset of the open <c>{{</c>.</param>
    /// <param name="variables">The connection's variable names.</param>
    /// <returns>The completion, or null.</returns>
    private static CompletionResult? CompletePlaceholder(string text, int caret, int open, IReadOnlyCollection<string> variables)
    {
        int bodyStart = open + 2;
        string body = text.Substring(bodyStart, caret - bodyStart);

        string sigil;
        if (body.StartsWith(".#", StringComparison.Ordinal) || body.StartsWith(".^", StringComparison.Ordinal))
        {
            sigil = body[..2];
        }
        else if (body.Length > 0 && (body[0] == '.' || body[0] == '@' || body[0] == '^'))
        {
            sigil = body[..1];
        }
        else
        {
            return null;
        }

        string name = body[sigil.Length..];
        if (name.Any(c => !SqlScanner.IsWordChar(c)))
        {
            return null;
        }

        IReadOnlyList<string> candidates;
        switch (sigil)
        {
            case "." or ".#" or ".^":
                candidates = SortedDistinct(variables);
                break;
            case "@":
                candidates = SortedDistinct(ParameterNames(text, open));
                break;
            default:
                candidates = KeywordPlaceholders;
                break;
        }

        var items = candidates.Where(c => c.StartsWith(name, StringComparison.OrdinalIgnoreCase)).ToList();
        return Offer(bodyStart + sigil.Length, name.Length, items, name, opensAutomatically: true);
    }

    /// <summary>
    /// The parameter names used as <c>{{@name</c> in the text, except the placeholder that starts at <paramref name="exclude"/>. A form
    /// written <c>\{{@name</c> is not a use.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="exclude">The offset of the <c>{{</c> of the placeholder being completed, which is not counted.</param>
    /// <returns>The names, in text order, with repeats.</returns>
    private static List<string> ParameterNames(string text, int exclude)
    {
        var names = new List<string>();
        for (int p = 0; p + 3 < text.Length; p++)
        {
            if (p == exclude || text[p] != '{' || text[p + 1] != '{' || text[p + 2] != '@')
            {
                continue;
            }

            if (p > 0 && text[p - 1] == '\\')
            {
                continue;
            }

            int end = p + 3;
            while (end < text.Length && SqlScanner.IsWordChar(text[end]))
            {
                end++;
            }

            if (end > p + 3)
            {
                names.Add(text.Substring(p + 3, end - p - 3));
            }
        }

        return names;
    }

    /// <summary>The completion in code, at a caret that ends a word.</summary>
    /// <param name="text">The text.</param>
    /// <param name="caret">The caret offset.</param>
    /// <param name="vocabulary">The vocabulary of the dialect, whose lexical rules apply.</param>
    /// <returns>The completion, or null.</returns>
    private static CompletionResult? CompleteCode(string text, int caret, SqlVocabulary vocabulary)
    {
        if (SqlScanner.StateAt(text, caret, vocabulary.Dialect) != SqlLexicalState.Code)
        {
            return null;
        }

        int start = caret;
        while (start > 0 && SqlScanner.IsWordChar(text[start - 1]))
        {
            start--;
        }

        if (start == caret || char.IsDigit(text[start]))
        {
            return null;
        }

        // A word after one of these is not where a keyword goes: a variable (@v, @@v), a temporary table (#t, ##t), a positional
        // parameter ($1) or a member (alias.column, schema.table).
        if (start > 0 && text[start - 1] is '@' or '#' or '$' or '.')
        {
            return null;
        }

        if (caret < text.Length && SqlScanner.IsWordChar(text[caret]))
        {
            return null;
        }

        string word = text.Substring(start, caret - start);
        bool upper = word.Any(c => char.IsLetter(c)) && word.Where(c => char.IsLetter(c)).All(c => char.IsUpper(c));

        var matches = vocabulary.Keywords
            .Concat(vocabulary.Functions)
            .Concat(vocabulary.Types)
            .Where(w => w.StartsWith(word, StringComparison.OrdinalIgnoreCase))
            .Select(w => upper ? w.ToUpperInvariant() : w.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(w => w, StringComparer.Ordinal)
            .ToList();

        return Offer(start, caret - start, matches, word, opensAutomatically: word.Length >= 2);
    }

    /// <summary>
    /// The result for the items, or null when there are none or the only one equals the typed word ignoring case.
    /// </summary>
    /// <param name="start">The start of the replaced range.</param>
    /// <param name="length">The length of the replaced range.</param>
    /// <param name="items">The items.</param>
    /// <param name="typed">The typed word, the text of the replaced range.</param>
    /// <param name="opensAutomatically">Whether the popup opens by itself.</param>
    /// <returns>The result, or null.</returns>
    private static CompletionResult? Offer(int start, int length, IReadOnlyList<string> items, string typed, bool opensAutomatically)
    {
        if (items.Count == 0 || (items.Count == 1 && string.Equals(items[0], typed, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        return new CompletionResult(start, length, items, opensAutomatically);
    }

    /// <summary>The distinct names (ordinal), sorted ignoring case, ties in ordinal order.</summary>
    /// <param name="names">The names.</param>
    /// <returns>The sorted names.</returns>
    private static IReadOnlyList<string> SortedDistinct(IEnumerable<string> names) => names
        .Distinct(StringComparer.Ordinal)
        .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
        .ThenBy(n => n, StringComparer.Ordinal)
        .ToList();
}
