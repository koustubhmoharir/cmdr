using System.Globalization;
using Cfgedit.Core.Model;

namespace Cfgedit.Core.Schema;

/// <summary>
/// What the schema says about a place of a document: its help, the members and items it suggests, and the value an add inserts. Made by
/// <see cref="DocumentSchema.Guide"/> from the document's current instance. Places are JSON pointers (RFC 6901) into the instance; a pointer may
/// name a member or item that does not exist yet. Every method is read-only and never throws for a schema or a document: a limit or a schema
/// problem met on the way gives the empty answer.
/// </summary>
public sealed class SchemaGuide
{
    // Skeletons stop adding required members below this depth of nesting.
    private const int MaxSkeletonDepth = 4;

    // A default or const value is copied as a container nested this deep at most; a deeper one gives no skeleton.
    private const int MaxValueDepth = 32;

    private readonly JsonSchemaSet _set;
    private readonly Instance _root;

    // The names of the root's members that the document's schema reference took out before the guide was made (its $schema). They count as
    // present in the root, so they are not suggested or reported missing. Empty when nothing was taken out.
    private readonly IReadOnlyCollection<string> _rootReferenceNames;

    /// <summary>Creates the guide of a root instance.</summary>
    /// <param name="set">The compiled schemas.</param>
    /// <param name="root">The root instance, without the members the reference took out.</param>
    /// <param name="rootReferenceNames">The names taken out of the root, or none.</param>
    internal SchemaGuide(JsonSchemaSet set, Instance root, IReadOnlyCollection<string> rootReferenceNames)
    {
        _set = set;
        _root = root;
        _rootReferenceNames = rootReferenceNames;
    }

    /// <summary>
    /// The help for a place: the title, description, kinds, allowed values, default, examples, constraints and flags that the schemas applying
    /// at the place give, merged. The empty pointer is the root. A pointer that is not valid (RFC 6901) or a schema problem gives
    /// <see cref="SchemaHelp.Empty"/>.
    /// </summary>
    /// <param name="pointer">The JSON pointer of the place, escaped (<c>~0</c>, <c>~1</c>).</param>
    public SchemaHelp Help(string pointer)
    {
        ArgumentNullException.ThrowIfNull(pointer);
        try
        {
            if (!SchemaPointer.TryParseTokens(pointer, out List<string> tokens))
            {
                return SchemaHelp.Empty;
            }

            var walk = new ApplicableSchemas(_set, _root);
            if (tokens.Count == 0)
            {
                return HelpBuilder.Describe(walk.WalkTo(tokens), required: false);
            }

            string name = tokens[^1];
            Place parent = walk.WalkTo(tokens.GetRange(0, tokens.Count - 1));
            bool required = walk.RequiredNames(parent).Contains(name);
            return HelpBuilder.Describe(walk.Descend(parent, name, selection: null), required);
        }
        catch (CfgeditException)
        {
            return SchemaHelp.Empty;
        }
    }

    /// <summary>
    /// The suggestions inside a container: for an object, the members its schema lists that it does not have yet; for an array, the help of a new
    /// item and the variants of that item. Any other value, a place that does not exist, a bad pointer or a schema problem gives
    /// <see cref="ChildSuggestions.Empty"/>.
    /// </summary>
    /// <param name="containerPointer">The JSON pointer of the container, escaped.</param>
    public ChildSuggestions Children(string containerPointer)
    {
        ArgumentNullException.ThrowIfNull(containerPointer);
        try
        {
            if (!SchemaPointer.TryParseTokens(containerPointer, out List<string> tokens))
            {
                return ChildSuggestions.Empty;
            }

            var walk = new ApplicableSchemas(_set, _root);
            Place container = walk.WalkTo(tokens);
            return container.Value?.Kind switch
            {
                InstanceKind.Object => ObjectChildren(walk, container, tokens.Count == 0 ? _rootReferenceNames : []),
                InstanceKind.Array => ArrayChildren(walk, container),
                _ => ChildSuggestions.Empty,
            };
        }
        catch (CfgeditException)
        {
            return ChildSuggestions.Empty;
        }
    }

    /// <summary>
    /// The value an add inserts at a place: the default when the schema has one; else the empty value of the first allowed kind (<c>""</c>,
    /// <c>0</c>, <c>false</c>, <c>null</c>, an empty object or array). An object also gets its required members, each a skeleton of its own; a
    /// member nested four levels down, or one whose schema is already being built on the same branch, gets none. Null when nothing is allowed
    /// there, or when the schema cannot be read.
    /// </summary>
    /// <param name="pointer">The JSON pointer of the place, escaped. Used when <paramref name="help"/> was not made by this guide.</param>
    /// <param name="help">The help of the place, or of the variant the user chose.</param>
    public NewValue? Skeleton(string pointer, SchemaHelp help)
    {
        ArgumentNullException.ThrowIfNull(pointer);
        ArgumentNullException.ThrowIfNull(help);
        try
        {
            var walk = new ApplicableSchemas(_set, _root);
            Place? place = help.Place;
            if (place is null)
            {
                if (!SchemaPointer.TryParseTokens(pointer, out List<string> tokens))
                {
                    return null;
                }

                place = walk.WalkTo(tokens);
            }

            return Build(walk, place, 0, new HashSet<string>(StringComparer.Ordinal));
        }
        catch (CfgeditException)
        {
            return null;
        }
    }

    // The keywords that point at each JSON family, in the order they are tried: the first family with a keyword in the applicable schemas
    // comes first in the skeleton's order, then the usual order.
    private static readonly (string Type, string[] Keywords)[] FamilyKeywords =
    [
        ("object", ["properties", "required", "additionalProperties", "patternProperties", "propertyNames", "minProperties", "maxProperties", "dependentRequired", "dependentSchemas", "unevaluatedProperties"]),
        ("array", ["items", "prefixItems", "additionalItems", "contains", "minItems", "maxItems", "uniqueItems", "unevaluatedItems"]),
        ("string", ["minLength", "maxLength", "pattern", "format"]),
        ("number", ["minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "multipleOf"]),
    ];

    // The skeleton's kind order for a place no type restricts: the family of the first keyword found goes first.
    private static IEnumerable<string> PreferredOrderFor(IReadOnlyList<SchemaLocation> schemas)
    {
        foreach ((string type, string[] keywords) in FamilyKeywords)
        {
            bool found = schemas.Any(location => keywords.Any(keyword => ApplicableSchemas.Has(location, keyword) && location.Json.TryGetMember(keyword, out _)));
            if (found)
            {
                return [type, .. HelpBuilder.PreferredOrder];
            }
        }

        return HelpBuilder.PreferredOrder;
    }

    // The suggestions of an object. The names in references are present too: they were taken out of the root (its $schema) and are in the file.
    private static ChildSuggestions ObjectChildren(ApplicableSchemas walk, Place container, IReadOnlyCollection<string> references)
    {
        Instance value = container.Value!;
        IReadOnlyList<string> required = walk.RequiredNames(container);
        var present = new HashSet<string>(value.Keys, StringComparer.Ordinal);
        present.UnionWith(references);
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        foreach (SchemaLocation location in container.All)
        {
            if (!ApplicableSchemas.Has(location, "properties")
                || !location.Json.TryGetMember("properties", out Instance? properties)
                || properties.Kind != InstanceKind.Object)
            {
                continue;
            }

            foreach (string name in properties.Keys)
            {
                if (properties.TryGetMember(name, out Instance? property)
                    && property.Kind == InstanceKind.Object
                    && property.TryGetMember("doNotSuggest", out Instance? flag)
                    && flag.Kind == InstanceKind.Boolean
                    && flag.Boolean)
                {
                    excluded.Add(name);
                }

                if (!present.Contains(name) && seen.Add(name))
                {
                    names.Add(name);
                }
            }
        }

        var suggestions = new List<Suggestion>();
        foreach (string name in names)
        {
            if (excluded.Contains(name))
            {
                continue;
            }

            bool isRequired = required.Contains(name);
            suggestions.Add(new Suggestion(name, HelpBuilder.Describe(walk.Descend(container, name, selection: null), isRequired), isRequired));
        }

        // Required first, then the schema's order, deprecated last.
        List<Suggestion> ordered =
        [
            .. suggestions.Where(suggestion => suggestion.Required),
            .. suggestions.Where(suggestion => !suggestion.Required && suggestion.Help.Deprecated is null),
            .. suggestions.Where(suggestion => !suggestion.Required && suggestion.Help.Deprecated is not null),
        ];
        List<string> missing = required.Where(name => !present.Contains(name)).ToList();
        return new ChildSuggestions(ordered, missing, OtherNames(container.All), null, []);
    }

    private static ChildSuggestions ArrayChildren(ApplicableSchemas walk, Place container)
    {
        string count = container.Value!.Items.Count.ToString(CultureInfo.InvariantCulture);
        Place item = walk.Descend(container, count, selection: null);
        var variants = new List<ArrayVariant>();
        if (item.Combinators.Count > 0)
        {
            Combinator first = item.Combinators[0];
            for (int index = 0; index < first.Branches.Count; index++)
            {
                var selection = new Dictionary<string, int>(StringComparer.Ordinal) { [ApplicableSchemas.SelectionKey(first)] = index };
                Place variant = walk.Descend(container, count, selection);
                string title = StringOf(first.Branches[index].Json, "title") ?? $"variant {index + 1}";
                variants.Add(new ArrayVariant(title, BranchHelp(HelpBuilder.Describe(variant, required: false), first.Branches[index].Json), walk.RequiredNames(variant)));
            }
        }

        return new ChildSuggestions([], [], false, HelpBuilder.Describe(item, required: false), variants);
    }

    // The help of a variant: the merged help of its places, with the branch's own title and description where the branch has them. The
    // description is the markdownDescription as plain text, as HelpBuilder takes it, else the description. The merged help is kept otherwise.
    private static SchemaHelp BranchHelp(SchemaHelp merged, Instance branch)
    {
        string? description = StringOf(branch, "markdownDescription") is { } markdown
            ? MarkdownText.ToPlain(markdown)
            : StringOf(branch, "description");
        return merged with
        {
            Title = StringOf(branch, "title") ?? merged.Title,
            Description = description ?? merged.Description,
        };
    }

    // An object may have names beyond its schema unless a schema closes it (additionalProperties or unevaluatedProperties false) and none of
    // the schemas has patternProperties, whose patterns would admit names.
    private static bool OtherNames(IReadOnlyList<SchemaLocation> schemas)
    {
        bool closed = false;
        bool patterns = false;
        foreach (SchemaLocation location in schemas)
        {
            if (ApplicableSchemas.Has(location, "patternProperties") && location.Json.TryGetMember("patternProperties", out _))
            {
                patterns = true;
            }

            foreach (string keyword in new[] { "additionalProperties", "unevaluatedProperties" })
            {
                if (ApplicableSchemas.Has(location, keyword)
                    && location.Json.TryGetMember(keyword, out Instance? flag)
                    && flag.Kind == InstanceKind.Boolean
                    && !flag.Boolean)
                {
                    closed = true;
                }
            }
        }

        return !closed || patterns;
    }

    // The skeleton of a place. The first allowed kind decides the empty value; an object adds its required members, each built the same way.
    // A member whose schema is already on this branch (a recursive schema) is built without members, so the build stops.
    private static NewValue? Build(ApplicableSchemas walk, Place place, int depth, HashSet<string> ancestors)
    {
        if (place.NotAllowed)
        {
            return null;
        }

        if (DefaultOf(place.All) is { } defaultValue)
        {
            return FromInstance(defaultValue, 0);
        }

        // Without a default, the first value of const or enum: it is valid by definition.
        if (HelpBuilder.AllowedOf(place) is { } allowed)
        {
            if (allowed.Count == 0)
            {
                return null;
            }

            var (value, _) = allowed[0];
            return FromInstance(value, 0);
        }

        List<string>? types = HelpBuilder.RestrictionOf(place);
        if (types is { Count: 0 })
        {
            return null;
        }

        // The listed order, except that null is skipped when another type is allowed. Without a restriction, the family the keywords point at
        // comes first (a variant with only properties and required is an object), then the usual order.
        IEnumerable<string> order = types ?? PreferredOrderFor(place.All);
        string? first = order.FirstOrDefault(name => name != "null") ?? order.FirstOrDefault();
        return first switch
        {
            "string" => new NewValue(JsonValueKind.String, "\"\"", []),
            "number" or "integer" => new NewValue(JsonValueKind.Number, "0", []),
            "boolean" => new NewValue(JsonValueKind.False, "false", []),
            "null" => new NewValue(JsonValueKind.Null, "null", []),
            "array" => new NewValue(JsonValueKind.Array, null, []),
            "object" => ObjectSkeleton(walk, place, depth, ancestors),
            _ => null,
        };
    }

    // A value the schema gives (a default, or the first const or enum value) as a skeleton: a scalar is its JSON text; an object or an array is a
    // container whose members or items are the same, recursively. A repeated key keeps the place of its first member and the value of its
    // last, as most readers take it. Null when a nesting deeper than MaxValueDepth would be needed, or a text cannot be written.
    private static NewValue? FromInstance(Instance value, int depth)
    {
        if (depth > MaxValueDepth)
        {
            return null;
        }

        switch (value.Kind)
        {
            case InstanceKind.Object:
            {
                var members = new List<(string? Key, NewValue Value)>();
                foreach (InstanceMember member in value.Members)
                {
                    NewValue? child = FromInstance(member.Value, depth + 1);
                    if (child is null)
                    {
                        return null;
                    }

                    int earlier = members.FindIndex(pair => pair.Key == member.Key);
                    if (earlier >= 0)
                    {
                        members[earlier] = (member.Key, child);
                    }
                    else
                    {
                        members.Add((member.Key, child));
                    }
                }

                return new NewValue(JsonValueKind.Object, null, members);
            }
            case InstanceKind.Array:
            {
                var items = new List<(string? Key, NewValue Value)>();
                foreach (Instance item in value.Items)
                {
                    NewValue? child = FromInstance(item, depth + 1);
                    if (child is null)
                    {
                        return null;
                    }

                    items.Add((null, child));
                }

                return new NewValue(JsonValueKind.Array, null, items);
            }
            default:
            {
                string? text = HelpBuilder.JsonText(value);
                return text is null ? null : new NewValue(KindOf(value), text, []);
            }
        }
    }

    private static NewValue ObjectSkeleton(ApplicableSchemas walk, Place place, int depth, HashSet<string> ancestors)
    {
        var members = new List<(string? Key, NewValue Value)>();
        if (depth < MaxSkeletonDepth)
        {
            var inner = new HashSet<string>(ancestors, StringComparer.Ordinal);
            foreach (SchemaLocation location in place.All)
            {
                inner.Add(Key(location));
            }

            foreach (string name in SkeletonOrder(walk, place))
            {
                Place child = walk.Descend(place, name, selection: null);
                bool recursive = child.All.Any(location => inner.Contains(Key(location)));
                NewValue? value = Build(walk, child, recursive ? MaxSkeletonDepth : depth + 1, inner);
                if (value is not null)
                {
                    members.Add((name, value));
                }
            }
        }

        return new NewValue(JsonValueKind.Object, null, members);
    }

    // The order of the required members of a skeleton object: the required names that some applicable schema declares in its properties come first,
    // in the order they are first declared (the schemas in location order, each in the order of its properties); the other required names follow in
    // the order RequiredNames gives. So a branch's required name is placed as the schema that declares it places it, not after the names of the branch.
    private static IReadOnlyList<string> SkeletonOrder(ApplicableSchemas walk, Place place)
    {
        IReadOnlyList<string> required = walk.RequiredNames(place);
        var ordered = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (SchemaLocation location in place.All)
        {
            if (!ApplicableSchemas.Has(location, "properties")
                || !location.Json.TryGetMember("properties", out Instance? properties)
                || properties.Kind != InstanceKind.Object)
            {
                continue;
            }

            foreach (string name in properties.Keys)
            {
                if (required.Contains(name) && seen.Add(name))
                {
                    ordered.Add(name);
                }
            }
        }

        foreach (string name in required)
        {
            if (seen.Add(name))
            {
                ordered.Add(name);
            }
        }

        return ordered;
    }

    private static Instance? DefaultOf(IReadOnlyList<SchemaLocation> schemas)
    {
        foreach (SchemaLocation location in schemas)
        {
            if (location.Json.TryGetMember("default", out Instance? value))
            {
                return value;
            }
        }

        return null;
    }

    private static JsonValueKind KindOf(Instance value) => value.Kind switch
    {
        InstanceKind.String => JsonValueKind.String,
        InstanceKind.Number => JsonValueKind.Number,
        InstanceKind.Boolean => value.Boolean ? JsonValueKind.True : JsonValueKind.False,
        InstanceKind.Null => JsonValueKind.Null,
        InstanceKind.Object => JsonValueKind.Object,
        _ => JsonValueKind.Array,
    };

    private static string Key(SchemaLocation location) => location.AbsoluteUri.AbsoluteUri;

    private static string? StringOf(Instance json, string keyword) =>
        json.TryGetMember(keyword, out Instance? value) && value.Kind == InstanceKind.String ? value.String : null;
}
