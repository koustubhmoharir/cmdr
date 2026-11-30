using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Shared.Tui;

namespace Cfgedit.Tui;

/// <summary>
/// The text of the F1 help of a place, of one value, and the lines of the detail pane of a place. Pure: no Terminal.Gui types. The help is
/// written as lines, one group of lines per topic, with a blank line between the groups; each line is wrapped by display width.
/// </summary>
internal static class HelpContent
{
    // The six JSON type names of the schema language (boolean stands for true and false): a schema that allows all of them has no type restriction.
    private const int JsonTypeNames = 6;

    /// <summary>True when the help says nothing about the place: no title, description, type restriction, allowed value, default, example, constraint,
    /// flag or deprecation.</summary>
    /// <param name="help">The help of the place.</param>
    public static bool IsEmpty(SchemaHelp help)
    {
        ArgumentNullException.ThrowIfNull(help);
        return help.Title is null && help.Description is null && !help.NotAllowed && help.Types.Count == 0
            && TypeNames(help.Kinds).Count >= JsonTypeNames && help.Allowed.Count == 0 && help.Default is null
            && help.Examples.Count == 0 && help.Constraints.Count == 0 && help.PatternEscapes.Count == 0 && !help.Required && help.Deprecated is null && !help.ReadOnly;
    }

    /// <summary>
    /// The lines of the help at a width: the title and the description, the type, the allowed values with their descriptions, the default and the
    /// examples, the constraints, the flags (required, deprecated, read-only), and the schema's location. Blank lines separate the groups.
    /// </summary>
    /// <param name="help">The help of the place.</param>
    /// <param name="width">The width in columns each line is wrapped to. Less than one gives one column.</param>
    public static IReadOnlyList<string> Lines(SchemaHelp help, int width)
    {
        ArgumentNullException.ThrowIfNull(help);
        int columns = Math.Max(1, width);
        var groups = new List<List<string>>();

        var text = new List<string>();
        if (help.Title is { Length: > 0 } title)
        {
            text.AddRange(Wrapped(title, columns));
        }

        if (help.Description is { Length: > 0 } description)
        {
            text.AddRange(Wrapped(description, columns));
        }

        groups.Add(text);
        groups.Add(Wrapped("Type: " + TypeText(help), columns).ToList());

        if (help.Allowed.Count > 0)
        {
            var allowed = new List<string>();
            foreach (AllowedValue value in help.Allowed)
            {
                string line = "  " + ValueRows.Display(value.Json);
                if (!string.IsNullOrWhiteSpace(value.Description))
                {
                    line += "  " + string.Join(' ', value.Description.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                }

                allowed.AddRange(Wrapped(line, columns));
            }

            groups.Add(new List<string> { "Allowed values:" }.Concat(allowed).ToList());
        }

        var values = new List<string>();
        if (help.Default is { } defaultJson)
        {
            values.AddRange(Wrapped("Default: " + ValueRows.Display(defaultJson), columns));
        }

        if (help.Examples.Count > 0)
        {
            values.AddRange(Wrapped("Examples: " + string.Join(", ", help.Examples.Select(ValueRows.Display)), columns));
        }

        if (values.Count > 0)
        {
            groups.Add(values);
        }

        if (help.Constraints.Count > 0)
        {
            groups.Add(Wrapped("Constraints: " + string.Join(", ", help.Constraints), columns).ToList());
        }

        if (help.PatternEscapes.Count > 0)
        {
            groups.Add(PatternEscapeLines(help.PatternEscapes, columns));
        }

        var flags = new List<string>();
        if (help.Required)
        {
            flags.Add("Required.");
        }

        if (help.Deprecated is { } deprecated)
        {
            flags.AddRange(Wrapped(DeprecatedText(deprecated), columns));
        }

        if (help.ReadOnly)
        {
            flags.Add("Read-only.");
        }

        if (flags.Count > 0)
        {
            groups.Add(flags);
        }

        if (help.SchemaUri is { Length: > 0 } location)
        {
            groups.Add(Wrapped("Schema: " + location, columns).ToList());
        }

        var lines = new List<string>();
        foreach (List<string> group in groups.Where(group => group.Count > 0))
        {
            if (lines.Count > 0)
            {
                lines.Add(string.Empty);
            }

            lines.AddRange(group);
        }

        return lines;
    }

    /// <summary>
    /// The lines of the detail pane of a place: the description wrapped to the width (its white space collapsed), then a blank line, then the
    /// type, the default when there is one, <c>Required.</c> when it is required, and the deprecation. Without a description there is no blank
    /// line. Pure: the pane takes these lines as they are; the cutting to its height is the caller's.
    /// </summary>
    /// <param name="help">The help of the place.</param>
    /// <param name="width">The width in columns each line is wrapped to. Less than one gives one column.</param>
    public static IReadOnlyList<string> Pane(SchemaHelp help, int width)
    {
        ArgumentNullException.ThrowIfNull(help);
        int columns = Math.Max(1, width);
        var lines = new List<string>();

        string description = Collapsed(help.Description);
        if (description.Length > 0)
        {
            lines.AddRange(Wrapped(description, columns));
            lines.Add(string.Empty);
        }

        lines.AddRange(Wrapped("Type: " + TypeText(help), columns));
        if (help.Default is { } defaultJson)
        {
            lines.AddRange(Wrapped("Default: " + ValueRows.Display(defaultJson), columns));
        }

        if (help.Required)
        {
            lines.AddRange(Wrapped("Required.", columns));
        }

        if (help.Deprecated is { } deprecated)
        {
            lines.AddRange(Wrapped(DeprecatedText(deprecated), columns));
        }

        return lines;
    }

    /// <summary>
    /// The lines of the help of one value that a schema describes (its own description, shown by F1 on the value): the value as the tree shows it
    /// on the first line, then a blank line, then the description wrapped to the width (its white space collapsed). Without a description there is
    /// no blank line and no description, so the value alone is the help.
    /// </summary>
    /// <param name="display">The value as the tree shows it.</param>
    /// <param name="description">The value's description, or null or blank.</param>
    /// <param name="width">The width in columns each line is wrapped to. Less than one gives one column.</param>
    public static IReadOnlyList<string> ValueLines(string display, string? description, int width)
    {
        ArgumentNullException.ThrowIfNull(display);
        int columns = Math.Max(1, width);
        var lines = new List<string>(Wrapped(display, columns));
        string text = Collapsed(description);
        if (text.Length > 0)
        {
            lines.Add(string.Empty);
            lines.AddRange(Wrapped(text, columns));
        }

        return lines;
    }

    // The group that names the escapes a pattern still shows: the heading, then one line per escape with the names in one column.
    private static List<string> PatternEscapeLines(IReadOnlyList<(string Escape, string Name)> escapes, int columns)
    {
        int widest = escapes.Max(escape => escape.Escape.Length);
        var lines = new List<string> { "In the pattern:" };
        foreach ((string escape, string name) in escapes)
        {
            lines.AddRange(Wrapped("  " + escape.PadRight(widest) + "  " + name, columns));
        }

        return lines;
    }

    // The text of a deprecation: the plain word when the schema gives no message, else the message with its full stop.
    private static string DeprecatedText(string deprecated) =>
        deprecated == "deprecated" ? "Deprecated." : "Deprecated: " + deprecated.TrimEnd('.') + ".";

    /// <summary>The text with its white space collapsed to single spaces, or empty when there is none.</summary>
    /// <param name="text">The text, or null.</param>
    internal static string Collapsed(string? text) =>
        text is null ? string.Empty : string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string TypeText(SchemaHelp help)
    {
        if (help.NotAllowed)
        {
            return "none (not allowed here)";
        }

        if (help.Types.Count > 0)
        {
            return string.Join(" or ", help.Types);
        }

        List<string> names = TypeNames(help.Kinds);
        return names.Count >= JsonTypeNames ? "any" : string.Join(" or ", names);
    }

    // The distinct type names of the kinds, in their order: true and false are one name, boolean.
    private static List<string> TypeNames(IReadOnlyList<JsonValueKind> kinds) =>
        kinds.Select(NameOf).Distinct(StringComparer.Ordinal).ToList();

    private static string NameOf(JsonValueKind kind) => kind switch
    {
        JsonValueKind.String => "string",
        JsonValueKind.Number => "number",
        JsonValueKind.True or JsonValueKind.False => "boolean",
        JsonValueKind.Null => "null",
        JsonValueKind.Object => "object",
        JsonValueKind.Array => "array",
        _ => "undefined",
    };

    private static IReadOnlyList<string> Wrapped(string text, int width) => TextWidth.Wrap(text, width);
}
