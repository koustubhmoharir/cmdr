using Cfgedit.Core.Schema;
using Shared.Tui;

namespace Cfgedit.Tui;

/// <summary>
/// The rows of the schema lists: the property list of an object (<c>name  * description</c>, the <c>*</c> for a required name, a space
/// otherwise; a deprecated name is dim) and the variant list of an array (<c>title  description</c>). Pure: no Terminal.Gui types. A row is
/// cut to the width with an ellipsis, by display width. A description is shown on one line: its white space, line breaks included, is
/// collapsed to single spaces.
/// </summary>
internal static class SuggestionRows
{
    /// <summary>The last row of the property list, which opens the plain Add dialog for a key the list does not name.</summary>
    public const string OtherKey = "Other key…";

    /// <summary>The widest a name column gets; a longer name pushes its own row's description right.</summary>
    internal const int NameColumnLimit = 24;

    /// <summary>
    /// The rows of an object's property list, in the suggestions' order, then <see cref="OtherKey"/> when the object allows other names. Row i
    /// (for i below the number of suggestions) is suggestion i; the row after them is <see cref="OtherKey"/>. The list is empty when there are
    /// no suggestions and no other names.
    /// </summary>
    /// <param name="suggestions">The suggestions of the object.</param>
    /// <param name="width">The width the rows are cut to, in columns.</param>
    public static IReadOnlyList<ListRow> Properties(ChildSuggestions suggestions, int width)
    {
        ArgumentNullException.ThrowIfNull(suggestions);
        var rows = new List<ListRow>();

        // The names are padded to the widest (at most NameColumnLimit columns), so the marks and descriptions line up.
        int nameWidth = Math.Min(
            NameColumnLimit,
            suggestions.Suggestions.Select(suggestion => TextWidth.Columns(suggestion.Name)).DefaultIfEmpty(0).Max());
        foreach (Suggestion suggestion in suggestions.Suggestions)
        {
            string name = TextWidth.Columns(suggestion.Name) <= nameWidth ? TextWidth.Fit(suggestion.Name, nameWidth) : suggestion.Name;
            string text = name + "  " + (suggestion.Required ? "*" : " ") + OneLine(suggestion.Help.Description, " ");
            rows.Add(new ListRow(Cut(text.TrimEnd(), width), suggestion.Help.Deprecated is not null));
        }

        if (suggestions.OtherNames)
        {
            rows.Add(new ListRow(OtherKey, Dim: false));
        }

        return rows;
    }

    /// <summary>
    /// The rows of an array's variants, in the schema's order: <c>title  description</c> (the description on one line; no description, the
    /// title alone). Row i is variant i.
    /// </summary>
    /// <param name="suggestions">The suggestions of the array.</param>
    /// <param name="width">The width the rows are cut to, in columns.</param>
    public static IReadOnlyList<ListRow> Variants(ChildSuggestions suggestions, int width)
    {
        ArgumentNullException.ThrowIfNull(suggestions);
        return suggestions.Variants
            .Select(variant => new ListRow(Cut(variant.Title + OneLine(variant.Help.Description, "  "), width), Dim: false))
            .ToList();
    }

    // A description on one line, prefixed with the separator when there is text. Line breaks and runs of white space are one space.
    private static string OneLine(string? description, string separator)
    {
        if (description is null)
        {
            return string.Empty;
        }

        string text = string.Join(' ', description.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length == 0 ? string.Empty : separator + text;
    }

    private static string Cut(string text, int width) => TextWidth.Truncate(text, Math.Max(0, width));
}
