using System.Globalization;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema.Keywords;

namespace Cfgedit.Core.Schema;

/// <summary>One value an enum or const allows: its JSON text, and its description when the schema gives one.</summary>
/// <param name="Json">The value as JSON text (a string is quoted).</param>
/// <param name="Description">The description from <c>markdownEnumDescriptions</c> (as plain text) or <c>enumDescriptions</c>, or null.</param>
public sealed record AllowedValue(string Json, string? Description);

/// <summary>
/// What the schema says about one place of the instance, merged over every schema that applies there. Every field is empty, null or false
/// when the schema says nothing about it. <see cref="Kinds"/> is all kinds when nothing restricts the place, and no kind when the place is
/// not allowed (<see cref="NotAllowed"/>) or when the restrictions contradict each other.
/// </summary>
public sealed record SchemaHelp
{
    /// <summary>The help of a place the schema says nothing about, or of a failed answer: nothing set, every kind allowed.</summary>
    public static SchemaHelp Empty { get; } = new();

    /// <summary>The <c>title</c> of the first schema that has one.</summary>
    public string? Title { get; init; }

    /// <summary>
    /// The description: <c>markdownDescription</c> as plain text (see <see cref="MarkdownText.ToPlain"/>) when the schema has one, else
    /// <c>description</c>. The first schema that has either.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>The JSON kinds the place may hold: the intersection of the <c>type</c> keywords and of the kinds of <c>enum</c> / <c>const</c>. <c>boolean</c> is both True and False.</summary>
    public IReadOnlyList<JsonValueKind> Kinds { get; init; } = HelpBuilder.AllKinds;

    /// <summary>
    /// The JSON Schema type names of the restriction, in the order the schema lists them: <c>string</c>, <c>number</c>, <c>integer</c>,
    /// <c>boolean</c>, <c>null</c>, <c>object</c>, <c>array</c>. <c>integer</c> is kept apart from <c>number</c>. Empty when nothing restricts the place.
    /// </summary>
    public IReadOnlyList<string> Types { get; init; } = [];

    /// <summary>The values an <c>enum</c> or <c>const</c> allows, with their descriptions. Empty when none is given.</summary>
    public IReadOnlyList<AllowedValue> Allowed { get; init; } = [];

    /// <summary>The <c>default</c> as JSON text, or null.</summary>
    public string? Default { get; init; }

    /// <summary>The <c>examples</c> as JSON text, without repeats.</summary>
    public IReadOnlyList<string> Examples { get; init; } = [];

    /// <summary>Short texts of the constraints, such as <c>1–65535</c>, <c>≥ 0</c>, <c>pattern ^[a-z]+$</c>, <c>format date</c>, <c>3–20 characters</c> and <c>unique items</c>.</summary>
    public IReadOnlyList<string> Constraints { get; init; } = [];

    /// <summary>
    /// The character escapes that the shown <c>pattern</c> constraints still contain after the visible characters are written out (see
    /// <see cref="PatternText"/>): the escape as written and the name of its character, each character once. Empty when no pattern has one.
    /// </summary>
    public IReadOnlyList<(string Escape, string Name)> PatternEscapes { get; init; } = [];

    /// <summary>True when the parent's schemas require the name (or a triggered <c>dependentRequired</c> does).</summary>
    public bool Required { get; init; }

    /// <summary>The deprecation message, or "deprecated" when only the flag is set; null when the place is not deprecated.</summary>
    public string? Deprecated { get; init; }

    /// <summary>True when the schema marks the place <c>readOnly</c>.</summary>
    public bool ReadOnly { get; init; }

    /// <summary>True when a boolean <c>false</c> schema applies: no value is allowed here.</summary>
    public bool NotAllowed { get; init; }

    /// <summary>The URI of the first schema that applies here (the schema document and the pointer of the schema), or null.</summary>
    public string? SchemaUri { get; init; }

    // The places the help was made from, so that a skeleton can use the same schemas.
    internal Place? Place { get; init; }
}

/// <summary>Merges the schemas that apply at one place into a <see cref="SchemaHelp"/>, and writes the constraint texts.</summary>
internal static class HelpBuilder
{
    /// <summary>Every kind, in the order a skeleton prefers them when nothing restricts the place.</summary>
    public static readonly IReadOnlyList<JsonValueKind> AllKinds =
        [JsonValueKind.String, JsonValueKind.Number, JsonValueKind.True, JsonValueKind.False, JsonValueKind.Null, JsonValueKind.Object, JsonValueKind.Array];

    // The type names of a restriction that is not given, in the order a skeleton prefers them.
    public static readonly IReadOnlyList<string> PreferredOrder = ["string", "number", "boolean", "null", "object", "array"];

    private static readonly string[] KnownTypes = ["array", "boolean", "integer", "null", "number", "object", "string"];

    /// <summary>Describes a place: the merged help over its schemas.</summary>
    /// <param name="place">The place, with its applicable schemas.</param>
    /// <param name="required">True when the parent requires the place's name.</param>
    public static SchemaHelp Describe(Place place, bool required)
    {
        IReadOnlyList<string>? types = RestrictionOf(place);
        IReadOnlyList<JsonValueKind> kinds;
        IReadOnlyList<string> typeNames;
        if (place.NotAllowed || types is { Count: 0 })
        {
            kinds = [];
            typeNames = [];
        }
        else if (types is null)
        {
            kinds = AllKinds;
            typeNames = [];
        }
        else
        {
            typeNames = types;
            kinds = KindsOf(types);
        }

        string? title = null;
        string? description = null;
        bool readOnly = false;
        bool flaggedDeprecated = false;
        string? deprecationMessage = null;
        var examples = new List<string>();
        var constraints = new List<string>();
        var patternEscapes = new List<(string Escape, string Name)>();

        // The title, description and deprecation message come from the first schema met that has them, the annotation-only schemas of legacy
        // $ref siblings included: as VS Code shows them, a referencing schema's title and description override the referenced schema's.
        foreach (SchemaLocation location in place.AllDescribed)
        {
            Instance json = location.Json;
            title ??= StringOf(json, "title");
            description ??= DescriptionOf(json);
            deprecationMessage ??= StringOf(json, "deprecationMessage");
        }

        foreach (SchemaLocation location in place.All)
        {
            Instance json = location.Json;
            readOnly |= json.TryGetMember("readOnly", out Instance? readOnlyValue) && readOnlyValue.Kind == InstanceKind.Boolean && readOnlyValue.Boolean;
            flaggedDeprecated |= IsFlaggedDeprecated(location);
            AddExamples(json, examples);
            AddConstraints(location, constraints, patternEscapes);
        }

        string? deprecated = deprecationMessage ?? (flaggedDeprecated ? "deprecated" : null);
        return new SchemaHelp
        {
            Title = title,
            Description = description,
            Kinds = kinds,
            Types = typeNames,
            Allowed = AllowedValueList(place),
            Default = DefaultOf(place.All) is { } defaultValue ? JsonText(defaultValue) : null,
            Examples = examples,
            Constraints = constraints,
            PatternEscapes = patternEscapes,
            Required = required,
            Deprecated = deprecated,
            ReadOnly = readOnly,
            NotAllowed = place.NotAllowed,
            SchemaUri = place.All.Count > 0 ? place.All[0].AbsoluteUri.AbsoluteUri : null,
            Place = place,
        };
    }

    /// <summary>
    /// The type names the place may hold, in the order of the first restriction. The schemas that all apply intersect: the <c>type</c>
    /// keywords and the values of <c>enum</c> and <c>const</c>. A group of alternatives contributes the union of its branches' names, which then
    /// intersects with the rest; a branch that restricts nothing makes the group restrict nothing. Null when nothing restricts the place.
    /// </summary>
    public static List<string>? RestrictionOf(Place place)
    {
        if (place.NotAllowed)
        {
            return [];
        }

        List<string>? restriction = FlatRestriction(place.Schemas);
        foreach (IReadOnlyList<Place> group in place.Groups)
        {
            List<string>? union = null;
            bool open = false;
            foreach (Place branch in group)
            {
                List<string>? names = RestrictionOf(branch);
                if (names is null)
                {
                    open = true;
                    break;
                }

                union = union is null ? Normalize(names) : Normalize(union.Concat(names));
            }

            if (open || union is null)
            {
                continue;
            }

            restriction = restriction is null ? union : Restrict(restriction, union);
        }

        return restriction;
    }

    // The restriction of schemas that all apply: the intersection of their type keywords and of their enum and const values.
    private static List<string>? FlatRestriction(IReadOnlyList<SchemaLocation> schemas)
    {
        List<string>? restriction = null;
        foreach (SchemaLocation location in schemas)
        {
            Instance json = location.Json;
            if (ApplicableSchemas.Has(location, "type") && json.TryGetMember("type", out Instance? type))
            {
                if (type.Kind == InstanceKind.String)
                {
                    restriction = Restrict(restriction, [type.String!]);
                }
                else if (type.Kind == InstanceKind.Array)
                {
                    restriction = Restrict(restriction, type.Items.Where(item => item.Kind == InstanceKind.String).Select(item => item.String!).ToList());
                }
            }

            if (ApplicableSchemas.Has(location, "enum") && json.TryGetMember("enum", out Instance? allowed) && allowed.Kind == InstanceKind.Array)
            {
                restriction = Restrict(restriction, TypeNamesOf(allowed.Items, location.Dialect));
            }

            if (ApplicableSchemas.Has(location, "const") && json.TryGetMember("const", out Instance? constant))
            {
                restriction = Restrict(restriction, TypeNamesOf([constant], location.Dialect));
            }
        }

        return restriction;
    }

    /// <summary>The kinds of a list of type names, in order, without repeats. <c>boolean</c> gives True and False.</summary>
    public static IReadOnlyList<JsonValueKind> KindsOf(IEnumerable<string> names)
    {
        var kinds = new List<JsonValueKind>();
        foreach (string name in names)
        {
            foreach (JsonValueKind kind in KindsOfName(name))
            {
                if (!kinds.Contains(kind))
                {
                    kinds.Add(kind);
                }
            }
        }

        return kinds;
    }

    private static IEnumerable<JsonValueKind> KindsOfName(string name) => name switch
    {
        "string" => [JsonValueKind.String],
        "number" or "integer" => [JsonValueKind.Number],
        "boolean" => [JsonValueKind.True, JsonValueKind.False],
        "null" => [JsonValueKind.Null],
        "object" => [JsonValueKind.Object],
        "array" => [JsonValueKind.Array],
        _ => [],
    };

    // The intersection of a restriction and another list of type names. "integer" is inside "number", so the intersection of the two keeps "integer".
    private static List<string> Restrict(List<string>? current, IReadOnlyList<string> names)
    {
        List<string> incoming = Normalize(names.Where(name => Array.IndexOf(KnownTypes, name) >= 0));
        if (current is null)
        {
            return incoming;
        }

        var result = new List<string>();
        foreach (string name in current)
        {
            if (incoming.Contains(name)
                || (name == "integer" && incoming.Contains("number"))
                || (name == "number" && incoming.Contains("integer")))
            {
                result.Add(name == "number" && !incoming.Contains("number") ? "integer" : name);
            }
        }

        return Normalize(result);
    }

    // Without repeats; "integer" is dropped beside "number", which already covers it.
    private static List<string> Normalize(IEnumerable<string> names)
    {
        var list = names.Distinct().ToList();
        if (list.Contains("number"))
        {
            list.Remove("integer");
        }

        return list;
    }

    private static List<string> TypeNamesOf(IEnumerable<Instance> values, SchemaDialect dialect)
    {
        var names = new List<string>();
        foreach (Instance value in values)
        {
            string name = value.Kind switch
            {
                InstanceKind.String => "string",
                InstanceKind.Number => NumberSupport.IsInteger(value, dialect) ? "integer" : "number",
                InstanceKind.Boolean => "boolean",
                InstanceKind.Null => "null",
                InstanceKind.Object => "object",
                _ => "array",
            };
            if (!names.Contains(name))
            {
                names.Add(name);
            }
        }

        return names;
    }

    // The values an enum or a const allows, intersected over the schemas. Each keeps the description of the first list that gives one.
    private static List<(Instance Value, string? Description)>? FlatAllowed(IReadOnlyList<SchemaLocation> schemas)
    {
        List<(Instance Value, string? Description)>? candidates = null;
        foreach (SchemaLocation location in schemas)
        {
            Instance json = location.Json;
            if (ApplicableSchemas.Has(location, "enum") && json.TryGetMember("enum", out Instance? list) && list.Kind == InstanceKind.Array)
            {
                var values = new List<(Instance Value, string? Description)>();
                for (int index = 0; index < list.Items.Count; index++)
                {
                    values.Add((list.Items[index], DescriptionAt(json, index)));
                }

                candidates = Intersect(candidates, values);
            }

            if (ApplicableSchemas.Has(location, "const") && json.TryGetMember("const", out Instance? constant))
            {
                candidates = Intersect(candidates, [(constant, null)]);
            }
        }

        return candidates;
    }

    /// <summary>
    /// The values the place allows through enum and const, with their descriptions; null when no enum or const restricts it. The schemas that
    /// all apply intersect. A group of alternatives contributes the union of its branches' values; a branch with no enum or const makes the group
    /// restrict nothing. A place that is not allowed allows no value.
    /// </summary>
    internal static List<(Instance Value, string? Description)>? AllowedOf(Place place)
    {
        if (place.NotAllowed)
        {
            return [];
        }

        List<(Instance Value, string? Description)>? allowed = FlatAllowed(place.Schemas);
        foreach (IReadOnlyList<Place> group in place.Groups)
        {
            List<(Instance Value, string? Description)>? union = null;
            bool open = false;
            foreach (Place branch in group)
            {
                List<(Instance Value, string? Description)>? values = AllowedOf(branch);
                if (values is null)
                {
                    open = true;
                    break;
                }

                union = union is null ? values : UnionValues(union, values);
            }

            if (open || union is null)
            {
                continue;
            }

            allowed = allowed is null ? union : Intersect(allowed, union);
        }

        return allowed;
    }

    private static List<(Instance Value, string? Description)> UnionValues(
        List<(Instance Value, string? Description)> first,
        List<(Instance Value, string? Description)> second)
    {
        var result = new List<(Instance Value, string? Description)>(first);
        foreach ((Instance value, string? description) in second)
        {
            if (!result.Any(existing => Instance.JsonEquals(existing.Value, value)))
            {
                result.Add((value, description));
            }
        }

        return result;
    }

    private static IReadOnlyList<AllowedValue> AllowedValueList(Place place)
    {
        var result = new List<AllowedValue>();
        List<(Instance Value, string? Description)>? allowed = AllowedOf(place);
        if (allowed is null)
        {
            return result;
        }

        foreach ((Instance value, string? description) in allowed)
        {
            if (JsonText(value) is { } text)
            {
                result.Add(new AllowedValue(text, description));
            }
        }

        return result;
    }

    private static List<(Instance Value, string? Description)> Intersect(
        List<(Instance Value, string? Description)>? current,
        List<(Instance Value, string? Description)> values)
    {
        if (current is null)
        {
            return values;
        }

        var result = new List<(Instance Value, string? Description)>();
        foreach ((Instance value, string? description) in current)
        {
            foreach ((Instance other, string? otherDescription) in values)
            {
                if (Instance.JsonEquals(value, other))
                {
                    result.Add((value, description ?? otherDescription));
                    break;
                }
            }
        }

        return result;
    }

    // The description of the enum value at an index: markdownEnumDescriptions (as plain text) first, else enumDescriptions.
    private static string? DescriptionAt(Instance json, int index)
    {
        if (ItemString(json, "markdownEnumDescriptions", index) is { } markdown)
        {
            return MarkdownText.ToPlain(markdown);
        }

        return ItemString(json, "enumDescriptions", index);
    }

    private static string? ItemString(Instance json, string keyword, int index) =>
        json.TryGetMember(keyword, out Instance? list)
        && list.Kind == InstanceKind.Array
        && index < list.Items.Count
        && list.Items[index].Kind == InstanceKind.String
            ? list.Items[index].String
            : null;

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

    private static void AddExamples(Instance json, List<string> examples)
    {
        if (!json.TryGetMember("examples", out Instance? list) || list.Kind != InstanceKind.Array)
        {
            return;
        }

        foreach (Instance item in list.Items)
        {
            if (JsonText(item) is { } text && !examples.Contains(text))
            {
                examples.Add(text);
            }
        }
    }

    // deprecated: true counts in 2019-09 and later with the meta-data vocabulary, as the evaluator's deprecation keyword does.
    private static bool IsFlaggedDeprecated(SchemaLocation location) =>
        location.Dialect is SchemaDialect.Draft201909 or SchemaDialect.Draft202012
        && (location.Vocabularies & Vocabularies.MetaData) != 0
        && location.Json.TryGetMember("deprecated", out Instance? flag)
        && flag.Kind == InstanceKind.Boolean
        && flag.Boolean;

    // The constraints one schema puts on the place, in a fixed order: bounds, multipleOf, lengths and counts, pattern, format, uniqueItems.
    private static void AddConstraints(SchemaLocation location, List<string> constraints, List<(string Escape, string Name)> patternEscapes)
    {
        Instance json = location.Json;
        bool draft4 = location.Dialect == SchemaDialect.Draft4;
        bool exclusiveMinimumFlag = draft4 && json.TryGetMember("exclusiveMinimum", out Instance? minFlag) && minFlag.Kind == InstanceKind.Boolean && minFlag.Boolean;
        bool exclusiveMaximumFlag = draft4 && json.TryGetMember("exclusiveMaximum", out Instance? maxFlag) && maxFlag.Kind == InstanceKind.Boolean && maxFlag.Boolean;

        var lowers = new List<Bound>();
        var uppers = new List<Bound>();
        if (NumberOf(location, "minimum") is { } minimum)
        {
            lowers.Add(new Bound(minimum, exclusiveMinimumFlag));
        }

        if (NumberOf(location, "exclusiveMinimum") is { } exclusiveMinimum)
        {
            lowers.Add(new Bound(exclusiveMinimum, true));
        }

        if (NumberOf(location, "maximum") is { } maximum)
        {
            uppers.Add(new Bound(maximum, exclusiveMaximumFlag));
        }

        if (NumberOf(location, "exclusiveMaximum") is { } exclusiveMaximum)
        {
            uppers.Add(new Bound(exclusiveMaximum, true));
        }

        Bound? lower = Stricter(lowers, lower: true);
        Bound? upper = Stricter(uppers, lower: false);
        if (lower is { } low && upper is { } high && !low.Exclusive && !high.Exclusive)
        {
            Add(constraints, $"{low.Value}–{high.Value}");
        }
        else
        {
            if (lower is { } l)
            {
                Add(constraints, (l.Exclusive ? "> " : "≥ ") + l.Value);
            }

            if (upper is { } u)
            {
                Add(constraints, (u.Exclusive ? "< " : "≤ ") + u.Value);
            }
        }

        if (NumberOf(location, "multipleOf") is { } divisor && divisor.Mantissa.Sign > 0)
        {
            Add(constraints, "multiple of " + divisor);
        }

        AddSize(location, constraints, "minLength", "maxLength", "character", "characters");
        AddSize(location, constraints, "minItems", "maxItems", "item", "items");
        AddSize(location, constraints, "minProperties", "maxProperties", "property", "properties");

        if (ApplicableSchemas.Has(location, "pattern") && StringOf(json, "pattern") is { } pattern)
        {
            string readable = PatternText.Readable(pattern);
            Add(constraints, "pattern " + readable);
            foreach ((string escape, string name) in PatternText.InvisibleEscapes(readable))
            {
                if (!patternEscapes.Any(listed => listed.Name == name))
                {
                    patternEscapes.Add((escape, name));
                }
            }
        }

        if (ApplicableSchemas.Has(location, "format") && StringOf(json, "format") is { } format)
        {
            Add(constraints, "format " + format);
        }

        if (ApplicableSchemas.Has(location, "uniqueItems")
            && json.TryGetMember("uniqueItems", out Instance? unique)
            && unique.Kind == InstanceKind.Boolean
            && unique.Boolean)
        {
            Add(constraints, "unique items");
        }
    }

    // The lengths or counts of a keyword pair: "3–20 items", "at least 1 item", "at most 20 characters", "exactly 2 items".
    private static void AddSize(SchemaLocation location, List<string> constraints, string minKeyword, string maxKeyword, string singular, string plural)
    {
        JsonNumber? minimum = ApplicableSchemas.Has(location, minKeyword) ? NumberOf(location, minKeyword) : null;
        JsonNumber? maximum = ApplicableSchemas.Has(location, maxKeyword) ? NumberOf(location, maxKeyword) : null;
        if (minimum is { } low && low.Mantissa.Sign < 0)
        {
            minimum = null;
        }

        if (maximum is { } high && high.Mantissa.Sign < 0)
        {
            maximum = null;
        }

        if (minimum is { } min && maximum is { } max)
        {
            if (min.CompareTo(max) == 0)
            {
                Add(constraints, $"exactly {min} {Noun(min, singular, plural)}");
            }
            else
            {
                Add(constraints, $"{min}–{max} {plural}");
            }
        }
        else if (minimum is { } atLeast)
        {
            Add(constraints, $"at least {atLeast} {Noun(atLeast, singular, plural)}");
        }
        else if (maximum is { } atMost)
        {
            Add(constraints, $"at most {atMost} {Noun(atMost, singular, plural)}");
        }
    }

    private static string Noun(JsonNumber count, string singular, string plural) => count.ToString() == "1" ? singular : plural;

    private static void Add(List<string> constraints, string text)
    {
        if (!constraints.Contains(text))
        {
            constraints.Add(text);
        }
    }

    // The tighter of several bounds of one side: the greatest lower bound or the least upper bound. An exclusive bound wins a tie.
    private static Bound? Stricter(List<Bound> bounds, bool lower)
    {
        Bound? best = null;
        foreach (Bound bound in bounds)
        {
            if (best is not { } current)
            {
                best = bound;
                continue;
            }

            int order = bound.Value.CompareTo(current.Value) ?? 0;
            if (lower ? order > 0 : order < 0)
            {
                best = bound;
            }
            else if (order == 0 && bound.Exclusive)
            {
                best = bound;
            }
        }

        return best;
    }

    private static JsonNumber? NumberOf(SchemaLocation location, string keyword)
    {
        if (!ApplicableSchemas.Has(location, keyword)
            || !location.Json.TryGetMember(keyword, out Instance? value)
            || value.Kind != InstanceKind.Number
            || !value.Number.IsFinite)
        {
            return null;
        }

        return value.Number;
    }

    private static string? StringOf(Instance json, string keyword) =>
        json.TryGetMember(keyword, out Instance? value) && value.Kind == InstanceKind.String ? value.String : null;

    // The description of one schema: its markdownDescription as plain text, else its description. Null when it has neither.
    private static string? DescriptionOf(Instance json) =>
        StringOf(json, "markdownDescription") is { } markdown ? MarkdownText.ToPlain(markdown) : StringOf(json, "description");

    /// <summary>The JSON text of a value, or null when JSON cannot write it (a non-finite number).</summary>
    public static string? JsonText(Instance value)
    {
        try
        {
            return InstanceWriter.ToJson(value);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private sealed record Bound(JsonNumber Value, bool Exclusive);
}
