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

    /// <summary>The last rows of an XML element list: <see cref="OtherElement"/> for an element parent, then <see cref="TextRow"/>, then <see cref="CommentRow"/>.</summary>
    /// <param name="element">True when the parent is an element; a document takes only comments beside its root.</param>
    public static IReadOnlyList<string> ElementExtras(bool element) => element ? [OtherElement, TextRow, CommentRow] : [CommentRow];

    /// <summary>
    /// The rows of an XML element list: each element the schema allows at the position as <c>name  * description</c> (the <c>*</c> for a required
    /// element, a wildcard as <c>(any element)</c>), then <see cref="ElementExtras"/>. Row i (below the suggestions' count) is suggestion i; the
    /// rows after them are the extras, in their order.
    /// </summary>
    /// <param name="suggestions">The elements the position allows.</param>
    /// <param name="element">True when the parent is an element, for the extras.</param>
    /// <param name="width">The width the rows are cut to, in columns.</param>
    public static IReadOnlyList<ListRow> Elements(IReadOnlyList<XmlElementSuggestion> suggestions, bool element, int width)
    {
        ArgumentNullException.ThrowIfNull(suggestions);
        var names = suggestions.Select(suggestion => suggestion.Wildcard ? WildcardName : suggestion.Name).ToList();
        var rows = Named(
            names,
            suggestions.Select(suggestion => suggestion.Required).ToList(),
            suggestions.Select(suggestion => suggestion.Help.Description).ToList(),
            width);
        rows.AddRange(ElementExtras(element).Select(extra => new ListRow(extra, Dim: false)));
        return rows;
    }

    /// <summary>
    /// The rows of an XML element's attribute list: each missing attribute as <c>name  * description</c> (the <c>*</c> for a required one), then
    /// <see cref="OtherAttribute"/> when the element's wildcard allows another name.
    /// </summary>
    /// <param name="suggestions">The attributes the element may get.</param>
    /// <param name="width">The width the rows are cut to, in columns.</param>
    public static IReadOnlyList<ListRow> Attributes(XmlAttributeSuggestions suggestions, int width)
    {
        ArgumentNullException.ThrowIfNull(suggestions);
        var rows = Named(
            suggestions.Suggestions.Select(suggestion => suggestion.Name).ToList(),
            suggestions.Suggestions.Select(suggestion => suggestion.Required).ToList(),
            suggestions.Suggestions.Select(suggestion => suggestion.Help.Description).ToList(),
            width);
        if (suggestions.OtherNames)
        {
            rows.Add(new ListRow(OtherAttribute, Dim: false));
        }

        return rows;
    }

    // The name column of a list: the names padded to the widest (at most NameColumnLimit columns), then the required mark and the description.
    private static List<ListRow> Named(IReadOnlyList<string> names, IReadOnlyList<bool> required, IReadOnlyList<string?> descriptions, int width)
    {
        int nameWidth = Math.Min(NameColumnLimit, names.Select(TextWidth.Columns).DefaultIfEmpty(0).Max());
        var rows = new List<ListRow>();
        for (int i = 0; i < names.Count; i++)
        {
            string name = TextWidth.Columns(names[i]) <= nameWidth ? TextWidth.Fit(names[i], nameWidth) : names[i];
            string text = name + "  " + (required[i] ? "*" : " ") + OneLine(descriptions[i], " ");
            rows.Add(new ListRow(Cut(text.TrimEnd(), width), Dim: false));
        }

        return rows;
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
