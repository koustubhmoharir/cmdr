using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;

namespace Cfgedit.Tui;

/// <summary>
/// What an add of a schema skeleton is made from: the guide, the place's pointer, and the place's help (the variant's help for a variant). The
/// TOML integer or float decision and the nulls are read from it, and the members' helps from the guide.
/// </summary>
/// <param name="Guide">The schema guide of the document's root.</param>
/// <param name="Pointer">The place's pointer below the root.</param>
/// <param name="Help">The help of the place.</param>
internal sealed record SkeletonSource(SchemaGuide Guide, string Pointer, SchemaHelp Help);

/// <summary>
/// A node of a skeleton for a YAML or TOML document: the node to insert (its key is set when its parent is keyed) and its members, in order.
/// </summary>
/// <param name="Key">The key in a mapping or table, or null in a sequence or an array.</param>
/// <param name="Node">The node to insert, as the Core's YAML or TOML new node.</param>
/// <param name="Members">The members of a container, or the items of a sequence or array.</param>
internal sealed record SkeletonNode(string? Key, NewNode Node, IReadOnlyList<SkeletonNode> Members);

/// <summary>
/// Turns a <see cref="NewValue"/> from the schema guide into the YAML or TOML node tree that an add inserts. A YAML value takes the kinds of the
/// schema's JSON kinds (a number is a number). A TOML value takes integer or float from the schema's type list (<c>integer</c> is an integer,
/// <c>number</c> a float unless the default is integral), and TOML has no null: a null member is left out with a note, and a null value is
/// refused. Pure: no Terminal.Gui types.
/// </summary>
internal static class FormatSkeletons
{
    /// <summary>The note for a null that TOML cannot write.</summary>
    public const string TomlNoNull = "TOML has no null";

    /// <summary>The YAML node of a skeleton value under a key (null in a sequence), or null when the value cannot be written.</summary>
    /// <param name="value">The skeleton value.</param>
    /// <param name="key">The member's key, or null for an item.</param>
    public static SkeletonNode? Yaml(NewValue value, string? key)
    {
        ArgumentNullException.ThrowIfNull(value);
        YamlNewKind kind;
        string? text = null;
        switch (value.Kind)
        {
            case JsonValueKind.String:
                if (value.Text is null || SkeletonInsert.StringOf(value.Text) is not { } decoded)
                {
                    return null;
                }

                kind = YamlNewKind.String;
                text = decoded;
                break;
            case JsonValueKind.Number when value.Text is not null:
                kind = YamlNewKind.Number;
                text = value.Text;
                break;
            case JsonValueKind.True:
                kind = YamlNewKind.Boolean;
                text = "true";
                break;
            case JsonValueKind.False:
                kind = YamlNewKind.Boolean;
                text = "false";
                break;
            case JsonValueKind.Null:
                kind = YamlNewKind.Null;
                break;
            case JsonValueKind.Object:
                kind = YamlNewKind.Mapping;
                break;
            case JsonValueKind.Array:
                kind = YamlNewKind.Sequence;
                break;
            default:
                return null;
        }

        var members = new List<SkeletonNode>();
        foreach ((string? memberKey, NewValue memberValue) in value.Members)
        {
            SkeletonNode? member = Yaml(memberValue, memberKey);
            if (member is null)
            {
                return null;
            }

            members.Add(member);
        }

        return new SkeletonNode(key, new NewYamlValue(key, kind, text), members);
    }

    /// <summary>
    /// The TOML node of a skeleton value under a key (null in an array), or null when the value cannot be written: a null at the top, which the
    /// caller refuses with <see cref="TomlNoNull"/>. A null member is left out, and <paramref name="notes"/> gets <see cref="TomlNoNull"/> for it.
    /// </summary>
    /// <param name="source">The place: the guide, the pointer and the help of this value.</param>
    /// <param name="value">The skeleton value.</param>
    /// <param name="key">The member's key, or null for an item.</param>
    /// <param name="notes">Gets a note for each member that is left out.</param>
    public static SkeletonNode? Toml(SkeletonSource source, NewValue value, string? key, List<string> notes)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(notes);
        if (value.Kind == JsonValueKind.Null)
        {
            notes.Add(TomlNoNull);
            return null;
        }

        TomlNewKind kind;
        string? text = null;
        switch (value.Kind)
        {
            case JsonValueKind.String:
                if (value.Text is null || SkeletonInsert.StringOf(value.Text) is not { } decoded)
                {
                    return null;
                }

                kind = TomlNewKind.String;
                text = decoded;
                break;
            case JsonValueKind.Number when value.Text is not null:
                (kind, text) = TomlNumber(value.Text, source.Help);
                break;
            case JsonValueKind.True:
                kind = TomlNewKind.Boolean;
                text = "true";
                break;
            case JsonValueKind.False:
                kind = TomlNewKind.Boolean;
                text = "false";
                break;
            case JsonValueKind.Object:
                kind = TomlNewKind.Table;
                break;
            case JsonValueKind.Array:
                kind = TomlNewKind.Array;
                break;
            default:
                return null;
        }

        var members = new List<SkeletonNode>();
        for (int index = 0; index < value.Members.Count; index++)
        {
            (string? memberKey, NewValue memberValue) = value.Members[index];
            if (memberValue.Kind == JsonValueKind.Null)
            {
                notes.Add(TomlNoNull);
                continue;
            }

            // A member's place is its key, or its index in an array (the index among all the items, as the schema counts them).
            string pointer = source.Pointer + "/" + (memberKey is null ? index.ToString(System.Globalization.CultureInfo.InvariantCulture) : SchemaPointers.Escape(memberKey));
            var memberSource = new SkeletonSource(source.Guide, pointer, source.Guide.Help(pointer));
            SkeletonNode? member = Toml(memberSource, memberValue, memberKey, notes);
            if (member is null)
            {
                return null;
            }

            members.Add(member);
        }

        return new SkeletonNode(key, new NewTomlValue(key, kind, text), members);
    }

    /// <summary>The add kind a skeleton node inserts.</summary>
    public static AddKind? AddKindOf(SkeletonNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.Node switch
        {
            NewYamlValue yaml => FormatKinds.AddKindOf(yaml.Kind),
            NewTomlValue toml => FormatKinds.AddKindOf(toml.Kind),
            _ => null,
        };
    }

    // The TOML kind and text of a number. An integer is written as an integer; a float always has a fraction or an exponent. The schema's type
    // list decides: integer is an integer, number a float (unless it has an integral default); with no type list, an integral text is an integer.
    private static (TomlNewKind Kind, string Text) TomlNumber(string text, SchemaHelp help)
    {
        bool integral = !text.Contains('.', StringComparison.Ordinal)
            && !text.Contains('e', StringComparison.Ordinal)
            && !text.Contains('E', StringComparison.Ordinal);
        bool integer = help.Types.Contains("integer");
        bool number = help.Types.Contains("number");
        if (integer && !number)
        {
            return (TomlNewKind.Integer, integral ? text : "0");
        }

        if (number && help.Default is null)
        {
            return (TomlNewKind.Float, integral ? text + ".0" : text);
        }

        return integral ? (TomlNewKind.Integer, text) : (TomlNewKind.Float, text);
    }
}
