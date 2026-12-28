namespace Shared.Core;

/// <summary>
/// One word of a <see cref="FuzzyQuery"/>: the word as typed, its lower-case form, and whether it is matched case-sensitively.
/// </summary>
/// <param name="Text">The word as typed. It is not empty and has no spaces.</param>
/// <param name="Folded">The word in lower case, as invariant culture folds it. A case-insensitive word is compared with this.</param>
/// <param name="CaseSensitive">Whether the word has an upper-case letter. Like fzf's smart case, such a word matches only the same case, and a word
/// without one matches either case.</param>
public sealed record FuzzyWord(string Text, string Folded, bool CaseSensitive);

/// <summary>
/// The words of a fuzzy search. It is parsed once, because the same query is matched against thousands of candidates. It is immutable, so
/// one instance can be shared between threads.
/// </summary>
public sealed class FuzzyQuery
{
    private FuzzyQuery(IReadOnlyList<FuzzyWord> words)
    {
        Words = words;
    }

    /// <summary>The words, in the order they were typed. Empty when the query has no words.</summary>
    public IReadOnlyList<FuzzyWord> Words { get; }

    /// <summary>Whether the query has no words. An empty query matches nothing, so that a blank search shows no results.</summary>
    public bool IsEmpty => Words.Count == 0;

    /// <summary>Parses a query: its words are separated by spaces, and empty words are dropped.</summary>
    /// <param name="query">The text typed in the search box.</param>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> is <c>null</c>.</exception>
    public static FuzzyQuery Parse(string query)
    {
        ArgumentNullException.ThrowIfNull(query);

        string[] parts = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var words = new FuzzyWord[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            string text = parts[i];
            words[i] = new FuzzyWord(text, text.ToLowerInvariant(), CaseSensitive: text.Any(char.IsUpper));
        }

        return new FuzzyQuery(words);
    }

    /// <summary>Makes the query of a part of one name: all of it is a single word, its spaces included.</summary>
    /// <param name="text">The typed part of the name. An empty text gives an empty query.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <c>null</c>.</exception>
    public static FuzzyQuery ForName(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new FuzzyQuery(text.Length == 0 ? [] : [new FuzzyWord(text, text.ToLowerInvariant(), CaseSensitive: text.Any(char.IsUpper))]);
    }
}
