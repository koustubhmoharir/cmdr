using Dbx.Core.Catalog;
using Shared.Tui;

namespace Dbx.Tui;

/// <summary>
/// The filter of the Tables and views tab: its words, and which objects they match. A word matches an object when it is contained,
/// ignoring case, in the object's qualified name (<c>schema.name</c>, or the name alone without a schema, which holds the schema and
/// the name too) or in one of its metadata values. Pure.
/// </summary>
internal static class OutlineFilter
{
    /// <summary>How many UTF-16 units of a metadata value are shown before the matching text in a snippet.</summary>
    private const int SnippetContext = 12;

    /// <summary>The words of a filter: separated by white space, with no empty word.</summary>
    /// <param name="filter">The filter text.</param>
    public static IReadOnlyList<string> Words(string filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        return filter.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>The name of an object as the outline shows it: <c>schema.name</c>, or the name alone when there is no schema.</summary>
    /// <param name="obj">The object's identity.</param>
    public static string Qualified(CatalogObjectRef obj) => obj.Schema is null ? obj.Name : obj.Schema + "." + obj.Name;

    /// <summary>Whether every word matches the object, by its name or by one of its metadata values.</summary>
    /// <param name="obj">The object of the listing.</param>
    /// <param name="words">The words of the filter; no words matches every object.</param>
    public static bool Matches(CatalogObject obj, IReadOnlyList<string> words) =>
        words.All(word => MatchesName(obj.Ref, word) || FirstMetadataMatch(obj, word) is not null);

    /// <summary>
    /// The snippet of an object that a word matches only through its metadata: the first such word, and the first metadata value that
    /// holds it, shown as <c>Key: "…value…"</c> from a little before the match. Null when every word matches the name.
    /// </summary>
    /// <param name="obj">The object of the listing.</param>
    /// <param name="words">The words of the filter.</param>
    public static string? Snippet(CatalogObject obj, IReadOnlyList<string> words)
    {
        foreach (string word in words)
        {
            if (MatchesName(obj.Ref, word))
            {
                continue;
            }

            MetadataEntry? entry = FirstMetadataMatch(obj, word);
            if (entry is not null)
            {
                return SnippetText(entry, word);
            }
        }

        return null;
    }

    private static bool MatchesName(CatalogObjectRef obj, string word) =>
        Qualified(obj).Contains(word, StringComparison.OrdinalIgnoreCase);

    private static MetadataEntry? FirstMetadataMatch(CatalogObject obj, string word)
    {
        foreach (MetadataEntry entry in obj.Metadata)
        {
            if (entry.Value.Contains(word, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }

        return null;
    }

    // The window of the value starts a few columns before the match, on a grapheme boundary, so the match is in view when the
    // snippet is cut to the space left. Control characters are cleaned first, so a new line cannot break the snippet.
    private static string SnippetText(MetadataEntry entry, string word)
    {
        string value = TextWidth.Clean(entry.Value);
        int wanted = Math.Max(0, value.IndexOf(word, StringComparison.OrdinalIgnoreCase) - SnippetContext);
        int from = 0;
        foreach ((int offset, int _, int _) in TextWidth.Graphemes(value))
        {
            if (offset > wanted)
            {
                break;
            }

            from = offset;
        }

        string shown = from > 0 ? "…" + value[from..] : value;
        return TextWidth.Clean(entry.Key) + ": \"" + shown + "\"";
    }
}
