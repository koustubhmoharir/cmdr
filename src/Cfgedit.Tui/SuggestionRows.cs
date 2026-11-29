using Cfgedit.Core.Schema;
using Shared.Tui;

namespace Cfgedit.Tui;

/// <summary>
/// The rows of the schema lists. A name row is the name, padded to the list's name column, then <c>  *</c> when the name is required (a space
/// otherwise, trimmed away). A deprecated name is dim. A variant row is the variant's title. The help of each suggestion goes to the row's
/// <see cref="ListRow.Help"/>, which the detail pane shows, so the row itself stays short. The extra rows (<c>Other key…</c> and the like) are
/// marked <see cref="ListRow.Extra"/>. Pure: no Terminal.Gui types.
/// </summary>
internal static class SuggestionRows
{
    /// <summary>The last row of the property list, which opens the plain Add dialog for a key the list does not name.</summary>
    public const string OtherKey = "Other key…";

    /// <summary>The last row of an XML element list (for an element parent): the Add dialog with the element kind.</summary>
    public const string OtherElement = "Other element…";

    /// <summary>The row of an XML element list that adds a text node (for an element parent): the Add dialog with the text kind.</summary>
    public const string TextRow = "Text…";

    /// <summary>The row of an XML element list that adds a comment: the Add dialog with the comment kind.</summary>
    public const string CommentRow = "Comment…";

    /// <summary>The last row of an XML attribute list, when the element's wildcard allows another name: the attribute prompt.</summary>
    public const string OtherAttribute = "Other attribute…";

    /// <summary>The name of a wildcard element suggestion (<c>xs:any</c>), which names no element.</summary>
    public const string WildcardName = "(any element)";

    /// <summary>The widest a name column gets; a longer name is shown whole and its row's mark is pushed right.</summary>
    internal const int NameColumnLimit = 24;

    /// <summary>
    /// The rows of an object's property list, in the suggestions' order, then <see cref="OtherKey"/> when the object allows other names. Row i
    /// (for i below the number of suggestions) is suggestion i; the row after them is <see cref="OtherKey"/>. The list is empty when there are
    /// no suggestions and no other names.
    /// </summary>
    /// <param name="suggestions">The suggestions of the object.</param>
    public static IReadOnlyList<ListRow> Properties(ChildSuggestions suggestions)
    {
        ArgumentNullException.ThrowIfNull(suggestions);
        var rows = Named(
            suggestions.Suggestions
                .Select(suggestion => (suggestion.Name, suggestion.Required, suggestion.Help, Dim: suggestion.Help.Deprecated is not null))
                .ToList());
        if (suggestions.OtherNames)
        {
            rows.Add(new ListRow(OtherKey, Dim: false, Extra: true));
        }

        return rows;
    }

    /// <summary>
    /// The rows of an array's variants, in the schema's order: the variant's title, with the variant's help for the pane. Row i is variant i.
    /// </summary>
    /// <param name="suggestions">The suggestions of the array.</param>
    public static IReadOnlyList<ListRow> Variants(ChildSuggestions suggestions)
    {
        ArgumentNullException.ThrowIfNull(suggestions);
        return suggestions.Variants.Select(variant => new ListRow(variant.Title, Dim: false, Help: variant.Help)).ToList();
    }

    /// <summary>The last rows of an XML element list: <see cref="OtherElement"/> for an element parent, then <see cref="TextRow"/>, then <see cref="CommentRow"/>.</summary>
    /// <param name="element">True when the parent is an element; a document takes only comments beside its root.</param>
    public static IReadOnlyList<string> ElementExtras(bool element) => element ? [OtherElement, TextRow, CommentRow] : [CommentRow];

    /// <summary>
    /// The rows of an XML element list: each element the schema allows at the position as its name, padded and marked as the properties are (a
    /// wildcard is <c>(any element)</c>), then the <see cref="ElementExtras"/> as extra rows. Row i (below the suggestions' count) is suggestion i;
    /// the rows after them are the extras, in their order.
    /// </summary>
    /// <param name="suggestions">The elements the position allows.</param>
    /// <param name="element">True when the parent is an element, for the extras.</param>
    public static IReadOnlyList<ListRow> Elements(IReadOnlyList<XmlElementSuggestion> suggestions, bool element)
    {
        ArgumentNullException.ThrowIfNull(suggestions);
        var rows = Named(
            suggestions
                .Select(suggestion => (
                    Name: suggestion.Wildcard ? WildcardName : suggestion.Name,
                    suggestion.Required,
                    suggestion.Help,
                    Dim: suggestion.Help.Deprecated is not null))
                .ToList());
        rows.AddRange(ElementExtras(element).Select(extra => new ListRow(extra, Dim: false, Extra: true)));
        return rows;
    }

    /// <summary>
    /// The rows of an XML element's attribute list: each missing attribute as its name, padded and marked as the properties are, then
    /// <see cref="OtherAttribute"/> as an extra row when the element's wildcard allows another name.
    /// </summary>
    /// <param name="suggestions">The attributes the element may get.</param>
    public static IReadOnlyList<ListRow> Attributes(XmlAttributeSuggestions suggestions)
    {
        ArgumentNullException.ThrowIfNull(suggestions);
        var rows = Named(
            suggestions.Suggestions
                .Select(suggestion => (suggestion.Name, suggestion.Required, suggestion.Help, Dim: suggestion.Help.Deprecated is not null))
                .ToList());
        if (suggestions.OtherNames)
        {
            rows.Add(new ListRow(OtherAttribute, Dim: false, Extra: true));
        }

        return rows;
    }

    // The name rows of a list: each name padded to the widest name (at most NameColumnLimit columns), then two spaces and the required mark.
    // The help goes to the row for the pane.
    private static List<ListRow> Named(IReadOnlyList<(string Name, bool Required, SchemaHelp Help, bool Dim)> entries)
    {
        int nameWidth = Math.Min(NameColumnLimit, entries.Select(entry => TextWidth.Columns(entry.Name)).DefaultIfEmpty(0).Max());
        var rows = new List<ListRow>();
        foreach ((string name, bool required, SchemaHelp help, bool dim) in entries)
        {
            string padded = TextWidth.Columns(name) <= nameWidth ? TextWidth.Fit(name, nameWidth) : name;
            rows.Add(new ListRow((padded + "  " + (required ? "*" : " ")).TrimEnd(), dim, Help: help));
        }

        return rows;
    }
}
