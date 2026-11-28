using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;

namespace Cfgedit.Tui;

/// <summary>
/// The kinds of YAML and TOML values as the schema sees them: a schema's instance has JSON kinds, and each format's kinds map onto them (a
/// TOML date-time is a string, a YAML number is a number, a TOML integer or float is a number that the schema's <c>integer</c> or <c>number</c>
/// type tells apart). Pure: no Terminal.Gui types.
/// </summary>
internal static class FormatKinds
{
    /// <summary>The YAML kinds a place allows, from the help's JSON kinds (a boolean is both true and false; integer and float are number).</summary>
    /// <param name="help">The help of the place.</param>
    public static IReadOnlyCollection<YamlNewKind> YamlAllowed(SchemaHelp help)
    {
        ArgumentNullException.ThrowIfNull(help);
        var kinds = new HashSet<YamlNewKind>();
        foreach (JsonValueKind kind in help.Kinds)
        {
            switch (kind)
            {
                case JsonValueKind.String:
                    kinds.Add(YamlNewKind.String);
                    break;
                case JsonValueKind.Number:
                    kinds.Add(YamlNewKind.Number);
                    break;
                case JsonValueKind.True or JsonValueKind.False:
                    kinds.Add(YamlNewKind.Boolean);
                    break;
                case JsonValueKind.Null:
                    kinds.Add(YamlNewKind.Null);
                    break;
                case JsonValueKind.Object:
                    kinds.Add(YamlNewKind.Mapping);
                    break;
                case JsonValueKind.Array:
                    kinds.Add(YamlNewKind.Sequence);
                    break;
            }
        }

        return kinds;
    }

    /// <summary>
    /// The TOML kinds a place allows. A number is an integer when the schema's type list has <c>integer</c>, a float when it has <c>number</c>
    /// (both when no type restricts it); a date-time is a string with a <c>date-time</c>, <c>date</c> or <c>time</c> format. TOML has no null.
    /// </summary>
    /// <param name="help">The help of the place.</param>
    public static IReadOnlyCollection<TomlNewKind> TomlAllowed(SchemaHelp help)
    {
        ArgumentNullException.ThrowIfNull(help);
        var kinds = new HashSet<TomlNewKind>();
        if (help.Kinds.Contains(JsonValueKind.String))
        {
            kinds.Add(TomlNewKind.String);
            if (HasDateFormat(help))
            {
                kinds.Add(TomlNewKind.DateTime);
            }
        }

        if (help.Kinds.Contains(JsonValueKind.Number))
        {
            if (help.Types.Count == 0)
            {
                kinds.Add(TomlNewKind.Integer);
                kinds.Add(TomlNewKind.Float);
            }
            else
            {
                if (help.Types.Contains("integer"))
                {
                    kinds.Add(TomlNewKind.Integer);
                }

                if (help.Types.Contains("number"))
                {
                    kinds.Add(TomlNewKind.Float);
                }
            }
        }

        if (help.Kinds.Contains(JsonValueKind.True) || help.Kinds.Contains(JsonValueKind.False))
        {
            kinds.Add(TomlNewKind.Boolean);
        }

        if (help.Kinds.Contains(JsonValueKind.Object))
        {
            kinds.Add(TomlNewKind.Table);
        }

        if (help.Kinds.Contains(JsonValueKind.Array))
        {
            kinds.Add(TomlNewKind.Array);
        }

        return kinds;
    }

    /// <summary>
    /// The add dialog's kinds that a place allows, in the dialog's order. JSON keeps its rule (the JSON kinds of the help); YAML and TOML use the
    /// kinds above. Comments are not values, so they are never allowed.
    /// </summary>
    /// <param name="document">The document the add is in.</param>
    /// <param name="offered">The kinds the parent takes, from <see cref="AddKinds.For"/>.</param>
    /// <param name="help">The help of the place.</param>
    public static IReadOnlyList<AddKind> AllowedAdd(ConfigDocument document, IReadOnlyList<AddKind> offered, SchemaHelp help)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(offered);
        ArgumentNullException.ThrowIfNull(help);
        switch (document.Format)
        {
            case YamlFormat:
            {
                IReadOnlyCollection<YamlNewKind> allowed = YamlAllowed(help);
                return offered.Where(kind => YamlKindOf(kind) is { } yaml && allowed.Contains(yaml)).ToList();
            }
            case TomlFormat:
            {
                IReadOnlyCollection<TomlNewKind> allowed = TomlAllowed(help);
                return offered.Where(kind => TomlKindOf(kind) is { } toml && allowed.Contains(toml)).ToList();
            }
            default:
                return AddKinds.Allowed(offered, help.Kinds);
        }
    }

    /// <summary>
    /// The schema's kind of a node that is a value: a JSON value's own kind, a YAML or TOML value's by its kind (a YAML boolean or TOML boolean is
    /// true or false by its text, and a TOML date-time is a string). Null for an alias, a comment and the other nodes, which have no kind here.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="text">The node's value text, as the tree shows it (read for a boolean only).</param>
    public static JsonValueKind? SchemaKindOf(DocNode node, string? text)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.JsonKind is { } json)
        {
            return json;
        }

        switch (node.Kind)
        {
            case NodeKind.YamlMapping:
                return JsonValueKind.Object;
            case NodeKind.YamlSequence:
                return JsonValueKind.Array;
            case NodeKind.YamlScalar:
                return node.YamlKind switch
                {
                    YamlValueKind.Null => JsonValueKind.Null,
                    YamlValueKind.Boolean => IsTrue(text) ? JsonValueKind.True : JsonValueKind.False,
                    YamlValueKind.Integer or YamlValueKind.Float => JsonValueKind.Number,
                    YamlValueKind.String => JsonValueKind.String,
                    _ => null,
                };
            case NodeKind.TomlTable:
                return JsonValueKind.Object;
            case NodeKind.TomlArray:
                return JsonValueKind.Array;
            case NodeKind.TomlScalar:
                return node.TomlKind switch
                {
                    TomlValueKind.Integer or TomlValueKind.Float => JsonValueKind.Number,
                    TomlValueKind.Boolean => IsTrue(text) ? JsonValueKind.True : JsonValueKind.False,
                    null => null,
                    _ => JsonValueKind.String,
                };
            default:
                return null;
        }
    }

    /// <summary>The YAML kind an add kind makes, or null for a kind that is not a YAML value.</summary>
    public static YamlNewKind? YamlKindOf(AddKind kind) => kind switch
    {
        AddKind.YamlString => YamlNewKind.String,
        AddKind.YamlNumber => YamlNewKind.Number,
        AddKind.YamlBoolean => YamlNewKind.Boolean,
        AddKind.YamlNull => YamlNewKind.Null,
        AddKind.YamlMapping => YamlNewKind.Mapping,
        AddKind.YamlSequence => YamlNewKind.Sequence,
        _ => null,
    };

    /// <summary>The TOML kind an add kind makes, or null for a kind that is not a TOML value.</summary>
    public static TomlNewKind? TomlKindOf(AddKind kind) => kind switch
    {
        AddKind.TomlString => TomlNewKind.String,
        AddKind.TomlInteger => TomlNewKind.Integer,
        AddKind.TomlFloat => TomlNewKind.Float,
        AddKind.TomlBoolean => TomlNewKind.Boolean,
        AddKind.TomlDateTime => TomlNewKind.DateTime,
        AddKind.TomlTable => TomlNewKind.Table,
        AddKind.TomlArray => TomlNewKind.Array,
        _ => null,
    };

    /// <summary>The add kind of a YAML kind.</summary>
    public static AddKind AddKindOf(YamlNewKind kind) => kind switch
    {
        YamlNewKind.String => AddKind.YamlString,
        YamlNewKind.Number => AddKind.YamlNumber,
        YamlNewKind.Boolean => AddKind.YamlBoolean,
        YamlNewKind.Null => AddKind.YamlNull,
        YamlNewKind.Mapping => AddKind.YamlMapping,
        YamlNewKind.Sequence => AddKind.YamlSequence,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown kind."),
    };

    /// <summary>The add kind of a TOML kind.</summary>
    public static AddKind AddKindOf(TomlNewKind kind) => kind switch
    {
        TomlNewKind.String => AddKind.TomlString,
        TomlNewKind.Integer => AddKind.TomlInteger,
        TomlNewKind.Float => AddKind.TomlFloat,
        TomlNewKind.Boolean => AddKind.TomlBoolean,
        TomlNewKind.DateTime => AddKind.TomlDateTime,
        TomlNewKind.Table => AddKind.TomlTable,
        TomlNewKind.Array => AddKind.TomlArray,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown kind."),
    };

    // The format-neutral facts a help gives about a date: a string format that is a date or a time.
    private static bool HasDateFormat(SchemaHelp help) =>
        help.Constraints.Any(constraint => constraint is "format date-time" or "format date" or "format time");

    // The YAML and TOML spellings of true that the core schema and TOML read.
    private static bool IsTrue(string? text) => text is "true" or "True" or "TRUE";
}
