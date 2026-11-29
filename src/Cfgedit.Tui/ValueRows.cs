using System.Text.Json;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Shared.Tui;

// The JSON kinds are the Core's (the tree's and the schema's); System.Text.Json is used only to read a JSON text.
using JsonValueKind = Cfgedit.Core.Model.JsonValueKind;

namespace Cfgedit.Tui;

/// <summary>
/// One value that a schema offers for a JSON value: its JSON text, its kind, the text an editor field takes for it, the text the tree shows for
/// it, its description, and whether it is the schema's default. Pure: no Terminal.Gui types.
/// </summary>
/// <param name="Kind">The JSON kind of the value.</param>
/// <param name="Json">The value's JSON text, as the schema gives it.</param>
/// <param name="FieldText">The text an inline field takes: a string unquoted, any other value as its JSON text.</param>
/// <param name="Display">The value as the tree shows it: a string unquoted, an empty string as <c>""</c>, any other value as its JSON text.</param>
/// <param name="Description">The value's description on one line, or null.</param>
/// <param name="IsDefault">True when the schema's default is this value.</param>
internal sealed record ValueChoice(JsonValueKind Kind, string Json, string FieldText, string Display, string? Description, bool IsDefault);

/// <summary>
/// The values a schema offers for a JSON scalar, and the rows that show them: the value choice list (Enter on a scalar with allowed values) and
/// the suggestions of the inline field (Ctrl+Space: the allowed values, the examples and the default, deduplicated by JSON text). Pure.
/// </summary>
internal static class ValueRows
{
    /// <summary>The last row of the value choice list, which opens the inline field on the value.</summary>
    public const string EditAsText = "Edit as text…";

    /// <summary>The choices of a value choice list: the allowed values that are scalars (a container is not a value a scalar can become), in order.</summary>
    /// <param name="help">The help of the place.</param>
    public static IReadOnlyList<ValueChoice> Scalars(SchemaHelp help)
    {
        ArgumentNullException.ThrowIfNull(help);
        var choices = new List<ValueChoice>();
        foreach (AllowedValue allowed in help.Allowed)
        {
            if (Parse(allowed.Json, allowed.Description) is { Kind: not (JsonValueKind.Object or JsonValueKind.Array) } choice)
            {
                choices.Add(choice);
            }
        }

        return choices;
    }

    /// <summary>
    /// The suggestions of the inline field: the allowed values (with their descriptions), then the examples, then the default. A value that is
    /// already listed (by JSON text) is listed once, and the default is marked on the row it is.
    /// </summary>
    /// <param name="help">The help of the place.</param>
    public static IReadOnlyList<ValueChoice> Suggestions(SchemaHelp help) => SuggestionsWith(help, Parse);

    /// <summary>
    /// The choices of an XML place's value choice list: the allowed values (XSD enumerations), each a string as written in the XML, with its
    /// documentation. The text is the value (an XSD value is not JSON), so there are no kinds to restrict.
    /// </summary>
    /// <param name="help">The help of the attribute or of the text-only element.</param>
    public static IReadOnlyList<ValueChoice> XmlScalars(SchemaHelp help)
    {
        ArgumentNullException.ThrowIfNull(help);
        return help.Allowed.Select(allowed => XmlChoice(allowed.Json, allowed.Description, isDefault: false)).ToList();
    }

    /// <summary>
    /// The suggestions of an XML place's inline field (Ctrl+Space): the same order and rules as <see cref="Suggestions"/>, with the values as
    /// XML text. The examples are the XSD's, which XSD does not have; the list holds the allowed values and the default.
    /// </summary>
    /// <param name="help">The help of the attribute or of the text-only element.</param>
    public static IReadOnlyList<ValueChoice> XmlSuggestions(SchemaHelp help) => SuggestionsWith(help, XmlParse);

    // The rows of a help: the allowed values, the examples, then the default. Parse reads one value's text into its choice.
    private static IReadOnlyList<ValueChoice> SuggestionsWith(SchemaHelp help, Func<string, string?, ValueChoice?> parse)
    {
        ArgumentNullException.ThrowIfNull(help);
        var rows = new List<ValueChoice>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (AllowedValue allowed in help.Allowed)
        {
            Add(rows, seen, allowed.Json, allowed.Description, parse);
        }

        foreach (string example in help.Examples)
        {
            Add(rows, seen, example, null, parse);
        }

        if (help.Default is { } defaultJson)
        {
            int index = rows.FindIndex(row => row.Json == defaultJson);
            if (index >= 0)
            {
                rows[index] = rows[index] with { IsDefault = true };
            }
            else
            {
                Add(rows, seen, defaultJson, null, parse, isDefault: true);
            }
        }

        return rows;
    }

    /// <summary>
    /// The index of the choice that is the current value of a node (the kind, and for a string or a number the text), or -1 when none is.
    /// </summary>
    /// <param name="choices">The choices.</param>
    /// <param name="kind">The node's JSON kind.</param>
    /// <param name="text">The node's value text, as the tree shows it.</param>
    public static int IndexOf(IReadOnlyList<ValueChoice> choices, JsonValueKind? kind, string text)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(text);
        bool byText = kind is JsonValueKind.String or JsonValueKind.Number;
        for (int index = 0; index < choices.Count; index++)
        {
            if (choices[index].Kind == kind && (!byText || choices[index].FieldText == text))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>
    /// The choice that the current value of a node is, when that choice has a description: the value's own help (F1 on the value, and the detail
    /// line's description). Null when the value is none of the choices, or the choice it is has no description.
    /// </summary>
    /// <param name="choices">The choices of the place (see <see cref="Scalars"/> and <see cref="XmlScalars"/>).</param>
    /// <param name="kind">The node's JSON kind (see <see cref="IndexOf"/>).</param>
    /// <param name="text">The node's value text, as the tree shows it.</param>
    public static ValueChoice? Described(IReadOnlyList<ValueChoice> choices, JsonValueKind? kind, string text)
    {
        int index = IndexOf(choices, kind, text);
        return index >= 0 && choices[index].Description is not null ? choices[index] : null;
    }

    /// <summary>
    /// A row of a value list: the value as the tree shows it, then <c>(default)</c> for the default. The value's description goes to the row's
    /// <see cref="ListRow.Description"/>, which the detail pane shows.
    /// </summary>
    /// <param name="choice">The value.</param>
    public static ListRow Row(ValueChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        string text = choice.Display + (choice.IsDefault ? " (default)" : string.Empty);
        return new ListRow(text, Dim: false, Description: choice.Description);
    }

    /// <summary>The value of a JSON text as the tree shows it (a string unquoted, an empty string as <c>""</c>), or the text itself when it is not JSON.</summary>
    /// <param name="json">The JSON text.</param>
    public static string Display(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return Parse(json, null) is { } choice ? choice.Display : json;
    }

    // Adds a value unless its JSON text is listed already. A text that is not JSON is skipped (an XML value is never skipped: it is text).
    private static void Add(
        List<ValueChoice> rows, HashSet<string> seen, string json, string? description, Func<string, string?, ValueChoice?> parse, bool isDefault = false)
    {
        if (!seen.Add(json) || parse(json, description) is not { } choice)
        {
            return;
        }

        rows.Add(isDefault ? choice with { IsDefault = true } : choice);
    }

    // An XML value as a choice: a string whose text is the value as written, its empty text shown as "" as an empty JSON string is.
    private static ValueChoice XmlChoice(string text, string? description, bool isDefault) =>
        new(JsonValueKind.String, text, text, text.Length == 0 ? "\"\"" : text, Clean(description), isDefault);

    private static ValueChoice? XmlParse(string text, string? description) => XmlChoice(text, description, isDefault: false);

    private static ValueChoice? Parse(string json, string? description)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            JsonValueKind kind = KindOf(root.ValueKind);
            if (root.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                string text = root.GetString() ?? string.Empty;
                return new ValueChoice(kind, json, text, text.Length == 0 ? "\"\"" : text, Clean(description), false);
            }

            string raw = root.GetRawText();
            return new ValueChoice(kind, json, raw, raw, Clean(description), false);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The kind of a parsed value. A JSON text has one of the seven kinds; anything else is not a value.
    private static JsonValueKind KindOf(System.Text.Json.JsonValueKind kind) => kind switch
    {
        System.Text.Json.JsonValueKind.String => JsonValueKind.String,
        System.Text.Json.JsonValueKind.Number => JsonValueKind.Number,
        System.Text.Json.JsonValueKind.True => JsonValueKind.True,
        System.Text.Json.JsonValueKind.False => JsonValueKind.False,
        System.Text.Json.JsonValueKind.Null => JsonValueKind.Null,
        System.Text.Json.JsonValueKind.Object => JsonValueKind.Object,
        System.Text.Json.JsonValueKind.Array => JsonValueKind.Array,
        _ => throw new JsonException("not a JSON value"),
    };

    // A description on one line: its white space, line breaks included, is one space.
    private static string? Clean(string? description)
    {
        if (description is null)
        {
            return null;
        }

        string text = string.Join(' ', description.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length == 0 ? null : text;
    }
}
