using System.Globalization;
using Cfgedit.Core.Schema.Keywords;

namespace Cfgedit.Core.Schema;

/// <summary>
/// The schema places that apply at one instance place. <see cref="Schemas"/> are the object schemas that all apply (boolean <c>true</c> adds
/// nothing). <see cref="Groups"/> are groups of alternatives: the kept branches of one <c>anyOf</c> / <c>oneOf</c>, or the <c>then</c> and
/// <c>else</c> of an <c>if</c> whose condition is unknown. Each branch of a group is a place of its own, and one of them applies. <see cref="All"/>
/// is every object schema of the place, the groups' branches included, for the members and the names it has.
/// </summary>
internal sealed class Place
{
    /// <summary>Creates the place.</summary>
    public Place(
        Instance? value,
        IReadOnlyList<SchemaLocation> schemas,
        bool notAllowed,
        IReadOnlyList<Combinator> combinators,
        IReadOnlyList<IReadOnlyList<Place>> groups,
        IReadOnlyList<SchemaLocation> described)
    {
        Value = value;
        Schemas = schemas;
        NotAllowed = notAllowed;
        Combinators = combinators;
        Groups = groups;
        Described = described;
        All = [.. schemas, .. groups.SelectMany(group => group.SelectMany(branch => branch.All))];
        AllDescribed = [.. described, .. groups.SelectMany(group => group.SelectMany(branch => branch.AllDescribed))];
    }

    /// <summary>The value at the place, or null when it does not exist.</summary>
    public Instance? Value { get; }

    /// <summary>The object schemas that all apply, in the order they were met.</summary>
    public IReadOnlyList<SchemaLocation> Schemas { get; }

    /// <summary>The groups of alternatives. Exactly one branch of each group applies.</summary>
    public IReadOnlyList<IReadOnlyList<Place>> Groups { get; }

    /// <summary>Every object schema of the place: <see cref="Schemas"/> and those of every group's branches.</summary>
    public IReadOnlyList<SchemaLocation> All { get; }

    /// <summary>
    /// The schemas that describe the place, in the order met: every schema of <see cref="Schemas"/>, and the annotation-only ones, a legacy
    /// (draft-04 to draft-07) schema object whose <c>$ref</c> ignores its siblings for validation while its annotations (title, description,
    /// deprecation) still describe the place. A referencing schema comes before the schema it refers to. Only the help reads this list: the
    /// annotation-only schemas take no part in validation, the names, the kinds or the skeleton.
    /// </summary>
    public IReadOnlyList<SchemaLocation> Described { get; }

    /// <summary><see cref="Described"/> and that of every group's branches, the place's own first.</summary>
    public IReadOnlyList<SchemaLocation> AllDescribed { get; }

    /// <summary>
    /// True when no value is allowed here: a boolean <c>false</c> schema applies, or every branch of a group is not allowed here.
    /// </summary>
    public bool NotAllowed { get; }

    /// <summary>The <c>anyOf</c> and <c>oneOf</c> keywords that were expanded here, in the order met.</summary>
    public IReadOnlyList<Combinator> Combinators { get; }
}

/// <summary>An <c>anyOf</c> or <c>oneOf</c> keyword, with the location of each of its branches.</summary>
internal sealed record Combinator(SchemaLocation Owner, string Keyword, IReadOnlyList<SchemaLocation> Branches);

/// <summary>
/// The walk that finds the subschemas that apply at an instance place. It starts at the root schema and alternates two steps: expand in place
/// (<c>$ref</c>, <c>$dynamicRef</c>, <c>$recursiveRef</c>, <c>allOf</c>, <c>anyOf</c> / <c>oneOf</c> filtered by the value, <c>if</c>,
/// <c>dependentSchemas</c> / <c>dependencies</c> whose trigger is present) and descend to a member or an item. Which keywords exist is decided by
/// the dialect and the active vocabularies, from the keyword tables the compiler uses. Every evaluation the walk makes shares one step budget.
/// </summary>
internal sealed class ApplicableSchemas
{
    private readonly JsonSchemaSet _set;
    private readonly Instance _root;
    private readonly EvaluationRun _run;

    // The alternatives being expanded on the current path. An alternative that leads back to itself (a branch that refers to its own
    // keyword) is not expanded again, so the walk ends.
    private readonly HashSet<string> _expanding = new(StringComparer.Ordinal);

    /// <summary>Creates a walk over the document's root instance. One walk is one budget: a public call makes one.</summary>
    public ApplicableSchemas(JsonSchemaSet set, Instance root)
    {
        _set = set;
        _root = root;
        _run = new EvaluationRun(JsonSchemaEvaluator.DefaultMaxKeywordEvaluations);
    }

    /// <summary>The place at a path of member names and item indexes (already unescaped), from the root.</summary>
    public Place WalkTo(IReadOnlyList<string> tokens)
    {
        Place place = Expand([_set.RootLocation], _root, null);
        foreach (string token in tokens)
        {
            place = Descend(place, token, null);
        }

        return place;
    }

    /// <summary>
    /// The place of one member or item of <paramref name="parent"/>. When the parent does not exist, its kind is not known, so both the
    /// member rules and the item rules apply to a token that could be either. <paramref name="selection"/> chooses one branch of an
    /// <c>anyOf</c> / <c>oneOf</c> keyword (by <see cref="SelectionKey"/>) and is used by the variants of an array.
    /// The child is not allowed only when the parent's own schemas forbid it, or when every branch of one of the parent's groups forbids it:
    /// a member that one alternative allows is allowed, whichever other alternatives forbid it.
    /// </summary>
    public Place Descend(Place parent, string token, IReadOnlyDictionary<string, int>? selection)
    {
        Instance? parentValue = parent.Value;
        Instance? childValue = ChildValue(parentValue, token, ParseIndex(token));
        Place merged = Expand(SeedsOf(parent.All, parentValue, token), childValue, selection);
        if (parent.Groups.Count == 0)
        {
            return merged;
        }

        bool forbidden = Expand(SeedsOf(parent.Schemas, parentValue, token), childValue, selection).NotAllowed;
        foreach (IReadOnlyList<Place> group in parent.Groups)
        {
            if (group.All(branch => Descend(branch, token, selection).NotAllowed))
            {
                forbidden = true;
            }
        }

        return forbidden == merged.NotAllowed
            ? merged
            : new Place(childValue, merged.Schemas, forbidden, merged.Combinators, merged.Groups, merged.Described);
    }

    // The schemas a member or an item token descends to, from each of the given schema places, for a parent whose kind is the given value's.
    private List<SchemaLocation> SeedsOf(IEnumerable<SchemaLocation> locations, Instance? parentValue, string token)
    {
        bool unknown = parentValue is null;
        bool isObject = parentValue?.Kind == InstanceKind.Object;
        bool isArray = parentValue?.Kind == InstanceKind.Array;
        int? index = ParseIndex(token);
        var seeds = new List<SchemaLocation>();
        foreach (SchemaLocation location in locations)
        {
            if (unknown || isObject)
            {
                AddMemberSchemas(location, token, seeds);
            }

            if ((unknown || isArray) && index is int position)
            {
                AddItemSchemas(location, position, seeds);
            }
        }

        return seeds;
    }

    /// <summary>
    /// The names the place requires: the <c>required</c> lists of its schemas, the <c>dependentRequired</c> lists (and the array form of
    /// <c>dependencies</c>) whose trigger member is present. Each name once, in the order met.
    /// </summary>
    public IReadOnlyList<string> RequiredNames(Place place)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(Instance list)
        {
            foreach (Instance item in list.Items)
            {
                if (item.Kind == InstanceKind.String && seen.Add(item.String!))
                {
                    names.Add(item.String!);
                }
            }
        }

        foreach (SchemaLocation location in place.All)
        {
            Instance json = location.Json;
            if (Has(location, "required") && json.TryGetMember("required", out Instance? required) && required.Kind == InstanceKind.Array)
            {
                Add(required);
            }

            if (place.Value is not { Kind: InstanceKind.Object } value)
            {
                continue;
            }

            if (Has(location, "dependentRequired")
                && json.TryGetMember("dependentRequired", out Instance? map)
                && map.Kind == InstanceKind.Object)
            {
                foreach (string key in map.Keys)
                {
                    if (value.TryGetMember(key, out _) && map.TryGetMember(key, out Instance? list) && list.Kind == InstanceKind.Array)
                    {
                        Add(list);
                    }
                }
            }

            if (Has(location, "dependencies")
                && json.TryGetMember("dependencies", out Instance? dependencies)
                && dependencies.Kind == InstanceKind.Object)
            {
                foreach (string key in dependencies.Keys)
                {
                    if (value.TryGetMember(key, out _)
                        && dependencies.TryGetMember(key, out Instance? list)
                        && list.Kind == InstanceKind.Array)
                    {
                        Add(list);
                    }
                }
            }
        }

        return names;
    }

    /// <summary>The key of one keyword of a schema place, which names an alternative in a selection.</summary>
    public static string KeywordKey(SchemaLocation location, string keyword) => location.AbsoluteUri.AbsoluteUri + "|" + keyword;

    /// <summary>The key of one branch choice in a selection: the owner's place and the keyword.</summary>
    public static string SelectionKey(Combinator combinator) => KeywordKey(combinator.Owner, combinator.Keyword);

    // Expands in place until nothing new applies. Each schema place is handled once per expansion. The alternatives it meets become groups.
    private Place Expand(IEnumerable<SchemaLocation> seeds, Instance? value, IReadOnlyDictionary<string, int>? selection)
    {
        var schemas = new List<SchemaLocation>();
        var combinators = new List<Combinator>();
        var groups = new List<IReadOnlyList<Place>>();
        var described = new List<SchemaLocation>();
        var queue = new Queue<SchemaLocation>(seeds);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        bool notAllowed = false;
        while (queue.Count > 0)
        {
            SchemaLocation location = queue.Dequeue();
            if (!visited.Add(location.AbsoluteUri.AbsoluteUri))
            {
                continue;
            }

            Instance json = location.Json;
            if (json.Kind == InstanceKind.Boolean)
            {
                notAllowed |= !json.Boolean;
                continue;
            }

            if (json.Kind != InstanceKind.Object)
            {
                continue;
            }

            // Draft-04 to draft-07: a $ref replaces its siblings. From 2019-09 it is an applicator beside them.
            bool legacy = location.Dialect is SchemaDialect.Draft4 or SchemaDialect.Draft6 or SchemaDialect.Draft7;
            bool hasReferenceKey = json.TryGetMember("$ref", out Instance? reference);
            if (hasReferenceKey && reference!.Kind == InstanceKind.String)
            {
                queue.Enqueue(_set.Resolve(location, reference.String!, "$ref"));
            }

            // Every schema met describes the place. A legacy $ref ignores its siblings for validation; they stay as annotations for the help
            // (the referenced schema follows them).
            described.Add(location);
            if (legacy && hasReferenceKey)
            {
                continue;
            }

            schemas.Add(location);
            EnqueueStatic(location, json, queue);
            EnqueueCombinators(location, json, value, selection, queue, combinators, groups);
            EnqueueIf(location, json, value, selection, queue, groups);
            EnqueueDependent(location, json, value, queue);
        }

        // A group forbids the value only when every one of its branches does: one branch that allows it is the one that applies.
        bool forbiddenByGroup = groups.Any(group => group.All(branch => branch.NotAllowed));
        return new Place(value, schemas, notAllowed || forbiddenByGroup, combinators, groups, described);
    }

    // $dynamicRef and $recursiveRef (resolved statically: the walk has no dynamic scope), and allOf (every branch).
    private void EnqueueStatic(SchemaLocation location, Instance json, Queue<SchemaLocation> queue)
    {
        if (Has(location, "$dynamicRef")
            && json.TryGetMember("$dynamicRef", out Instance? dynamicRef)
            && dynamicRef.Kind == InstanceKind.String)
        {
            queue.Enqueue(_set.Resolve(location, dynamicRef.String!, "$dynamicRef"));
        }

        if (Has(location, "$recursiveRef")
            && json.TryGetMember("$recursiveRef", out Instance? recursiveRef)
            && recursiveRef.Kind == InstanceKind.String)
        {
            queue.Enqueue(_set.Resolve(location, recursiveRef.String!, "$recursiveRef"));
        }

        if (Has(location, "allOf") && json.TryGetMember("allOf", out Instance? list) && list.Kind == InstanceKind.Array)
        {
            for (int index = 0; index < list.Items.Count; index++)
            {
                queue.Enqueue(Sub(location, list.Items[index], SchemaPointer.Append(SchemaPointer.Append(location.Pointer, "allOf"), index)));
            }
        }
    }

    // anyOf and oneOf: a chosen branch, else the branches the value does not contradict (all of them when the value does not exist).
    // One chosen branch is a conjunct; several are a group of alternatives.
    private void EnqueueCombinators(
        SchemaLocation location,
        Instance json,
        Instance? value,
        IReadOnlyDictionary<string, int>? selection,
        Queue<SchemaLocation> queue,
        List<Combinator> combinators,
        List<IReadOnlyList<Place>> groups)
    {
        foreach (string keyword in new[] { "anyOf", "oneOf" })
        {
            if (!Has(location, keyword) || !json.TryGetMember(keyword, out Instance? list) || list.Kind != InstanceKind.Array || list.Items.Count == 0)
            {
                continue;
            }

            var branches = new List<SchemaLocation>(list.Items.Count);
            for (int index = 0; index < list.Items.Count; index++)
            {
                branches.Add(Sub(location, list.Items[index], SchemaPointer.Append(SchemaPointer.Append(location.Pointer, keyword), index)));
            }

            var combinator = new Combinator(location, keyword, branches);
            combinators.Add(combinator);
            IReadOnlyList<SchemaLocation> chosen = branches;
            if (selection is not null
                && selection.TryGetValue(SelectionKey(combinator), out int choice)
                && choice >= 0
                && choice < branches.Count)
            {
                chosen = [branches[choice]];
            }
            else if (value is not null)
            {
                chosen = Viable(branches, value);
            }

            if (chosen.Count == 1)
            {
                queue.Enqueue(chosen[0]);
            }
            else
            {
                var seeds = chosen.Select(branch => (IReadOnlyList<SchemaLocation>)new[] { branch }).ToList();
                AddGroup(groups, SelectionKey(combinator), seeds, value, selection);
            }
        }
    }

    // A branch is dropped when its evaluation on the value contradicts the value, in a way that says the value belongs to another branch (see
    // IsContradiction). Missing required names do not drop a branch: the value may still be being written. When every branch is dropped, all
    // of them apply.
    private List<SchemaLocation> Viable(IReadOnlyList<SchemaLocation> branches, Instance value)
    {
        var kept = new List<SchemaLocation>();
        foreach (SchemaLocation branch in branches)
        {
            var errors = new List<SchemaError>();
            Evaluate(branch, value, errors);
            if (!errors.Any(IsContradiction))
            {
                kept.Add(branch);
            }
        }

        return kept.Count == 0 ? new List<SchemaLocation>(branches) : kept;
    }

    // A contradiction is a failure that the value's own shape causes: a type, const or one-value enum error at the value or at one of its direct
    // members; a not failure at the value itself (the value passes the not's subschema, so the branch excludes it); and an additionalProperties
    // or unevaluatedProperties false that names a member the value has (the branch does not allow a name the value has).
    private static bool IsContradiction(SchemaError error)
    {
        string location = error.InstanceLocation;
        bool atValue = location.Length == 0;
        bool atValueOrMember = atValue || (location[0] == '/' && location.IndexOf('/', 1) < 0);
        if (!atValueOrMember)
        {
            return false;
        }

        if (error.Keyword is "type" or "const" || (error.Keyword == "enum" && error.Detail.Allowed.Count == 1))
        {
            return true;
        }

        if (!atValue)
        {
            return false;
        }

        return error.Keyword == "not"
            || (error.Keyword is "additionalProperties" or "unevaluatedProperties" && error.Detail.Names.Count > 0);
    }

    // if: evaluated on the value. Without a value the condition is unknown, so the branches are alternatives, and a missing branch is no
    // restriction at all (an empty branch).
    private void EnqueueIf(
        SchemaLocation location,
        Instance json,
        Instance? value,
        IReadOnlyDictionary<string, int>? selection,
        Queue<SchemaLocation> queue,
        List<IReadOnlyList<Place>> groups)
    {
        if (!Has(location, "if") || !json.TryGetMember("if", out Instance? condition))
        {
            return;
        }

        SchemaLocation? thenLocation = json.TryGetMember("then", out Instance? thenValue)
            ? Sub(location, thenValue, SchemaPointer.Append(location.Pointer, "then"))
            : null;
        SchemaLocation? elseLocation = json.TryGetMember("else", out Instance? elseValue)
            ? Sub(location, elseValue, SchemaPointer.Append(location.Pointer, "else"))
            : null;
        if (value is null)
        {
            var seeds = new List<IReadOnlyList<SchemaLocation>>
            {
                thenLocation is null ? [] : new[] { thenLocation },
                elseLocation is null ? [] : new[] { elseLocation },
            };
            AddGroup(groups, KeywordKey(location, "if"), seeds, value, selection);
            return;
        }

        bool passes = Evaluate(Sub(location, condition, SchemaPointer.Append(location.Pointer, "if")), value, []);
        Enqueue(passes ? thenLocation : elseLocation, queue);
    }

    // Adds a group of alternatives: each seed list is one branch, expanded as a place of its own. A key already being expanded on this path
    // is not expanded again, so the group is left out.
    private void AddGroup(
        List<IReadOnlyList<Place>> groups,
        string key,
        List<IReadOnlyList<SchemaLocation>> seeds,
        Instance? value,
        IReadOnlyDictionary<string, int>? selection)
    {
        if (!_expanding.Add(key))
        {
            return;
        }

        try
        {
            var places = seeds.Select(branch => Expand(branch, value, selection)).ToList();
            if (places.Count > 0)
            {
                groups.Add(places);
            }
        }
        finally
        {
            _expanding.Remove(key);
        }
    }

    // dependentSchemas (2019-09 and later) and the schema form of dependencies (draft-04 to draft-07): applied when the trigger member is present.
    private void EnqueueDependent(SchemaLocation location, Instance json, Instance? value, Queue<SchemaLocation> queue)
    {
        if (value is null)
        {
            return;
        }

        EnqueueTriggered(location, json, value, "dependentSchemas", queue, schemaOnly: false);
        EnqueueTriggered(location, json, value, "dependencies", queue, schemaOnly: true);
    }

    private void EnqueueTriggered(SchemaLocation location, Instance json, Instance value, string keyword, Queue<SchemaLocation> queue, bool schemaOnly)
    {
        if (!Has(location, keyword) || !json.TryGetMember(keyword, out Instance? map) || map.Kind != InstanceKind.Object)
        {
            return;
        }

        foreach (string key in map.Keys)
        {
            if (value.TryGetMember(key, out _)
                && map.TryGetMember(key, out Instance? schema)
                && (!schemaOnly || schema.Kind is InstanceKind.Object or InstanceKind.Boolean))
            {
                queue.Enqueue(Sub(location, schema, SchemaPointer.Append(SchemaPointer.Append(location.Pointer, keyword), key)));
            }
        }
    }

    // The schemas a member name descends to, as JSON Schema applies them: properties[name] and every matching patternProperties. Only when
    // neither applies, additionalProperties; and only when that is absent too, unevaluatedProperties. A pattern that cannot be translated makes
    // the names it might cover unknown, so the names that are not properties get no schema.
    private void AddMemberSchemas(SchemaLocation location, string name, List<SchemaLocation> seeds)
    {
        Instance json = location.Json;
        if (json.Kind != InstanceKind.Object)
        {
            return;
        }

        bool matched = false;
        if (Has(location, "properties")
            && json.TryGetMember("properties", out Instance? properties)
            && properties.Kind == InstanceKind.Object
            && properties.TryGetMember(name, out Instance? property))
        {
            seeds.Add(Sub(location, property, SchemaPointer.Append(SchemaPointer.Append(location.Pointer, "properties"), name)));
            matched = true;
        }

        bool unknown = false;
        if (Has(location, "patternProperties")
            && json.TryGetMember("patternProperties", out Instance? patterns)
            && patterns.Kind == InstanceKind.Object)
        {
            foreach (string pattern in patterns.Keys)
            {
                if (!TryMatch(pattern, name, out bool isMatch))
                {
                    unknown = true;
                    break;
                }

                if (isMatch && patterns.TryGetMember(pattern, out Instance? schema))
                {
                    seeds.Add(Sub(location, schema, SchemaPointer.Append(SchemaPointer.Append(location.Pointer, "patternProperties"), pattern)));
                    matched = true;
                }
            }
        }

        if (matched || unknown)
        {
            return;
        }

        foreach (string keyword in new[] { "additionalProperties", "unevaluatedProperties" })
        {
            if (Has(location, keyword) && json.TryGetMember(keyword, out Instance? schema))
            {
                seeds.Add(Sub(location, schema, SchemaPointer.Append(location.Pointer, keyword)));
                return;
            }
        }
    }

    // The schemas an item index can descend to: prefixItems[i] (2020-12); else items[i] of the array form, or items (a schema) for every
    // item; else additionalItems past the array form; else unevaluatedItems.
    private void AddItemSchemas(SchemaLocation location, int index, List<SchemaLocation> seeds)
    {
        Instance json = location.Json;
        if (json.Kind != InstanceKind.Object)
        {
            return;
        }

        if (Has(location, "prefixItems")
            && json.TryGetMember("prefixItems", out Instance? prefix)
            && prefix.Kind == InstanceKind.Array
            && index < prefix.Items.Count)
        {
            seeds.Add(Sub(location, prefix.Items[index], SchemaPointer.Append(SchemaPointer.Append(location.Pointer, "prefixItems"), index)));
            return;
        }

        if (Has(location, "items") && json.TryGetMember("items", out Instance? items))
        {
            if (items.Kind != InstanceKind.Array)
            {
                seeds.Add(Sub(location, items, SchemaPointer.Append(location.Pointer, "items")));
                return;
            }

            if (index < items.Items.Count)
            {
                seeds.Add(Sub(location, items.Items[index], SchemaPointer.Append(SchemaPointer.Append(location.Pointer, "items"), index)));
                return;
            }

            if (Has(location, "additionalItems") && json.TryGetMember("additionalItems", out Instance? additional))
            {
                seeds.Add(Sub(location, additional, SchemaPointer.Append(location.Pointer, "additionalItems")));
                return;
            }
        }

        if (Has(location, "unevaluatedItems") && json.TryGetMember("unevaluatedItems", out Instance? unevaluated))
        {
            seeds.Add(Sub(location, unevaluated, SchemaPointer.Append(location.Pointer, "unevaluatedItems")));
        }
    }

    // Evaluates a subschema on a value with the walk's budget. Its errors go to the list.
    private bool Evaluate(SchemaLocation location, Instance value, List<SchemaError> errors) =>
        _run.Evaluate(_set.NodeAt(location), value, JsonPath.Root, JsonPath.Root, errors);

    private static bool TryMatch(string pattern, string name, out bool isMatch)
    {
        try
        {
            isMatch = EcmaRegex.Create(pattern).IsMatch(name);
            return true;
        }
        catch (Exception ex) when (ex is EcmaRegexException or EcmaUntranslatableException)
        {
            isMatch = false;
            return false;
        }
    }

    private SchemaLocation Sub(SchemaLocation location, Instance json, string pointer) => _set.Child(location, pointer, json);

    private static void Enqueue(SchemaLocation? location, Queue<SchemaLocation> queue)
    {
        if (location is not null)
        {
            queue.Enqueue(location);
        }
    }

    /// <summary>
    /// The HAS test: whether the dialect has the keyword (its table lists it) and one of its vocabularies is active in the resource. A keyword
    /// that is not in the table, such as <c>$ref</c> in 2019-09 (which the walk handles itself), is not listed.
    /// </summary>
    internal static bool Has(SchemaLocation location, string keyword)
    {
        foreach (KeywordDefinition definition in KeywordTables.For(location.Dialect))
        {
            if (definition.Name == keyword)
            {
                return (definition.Vocabulary & location.Vocabularies) != 0;
            }
        }

        return false;
    }

    // An array index token: digits without a leading zero, that fits an int.
    private static int? ParseIndex(string token)
    {
        if (token.Length == 0 || (token.Length > 1 && token[0] == '0'))
        {
            return null;
        }

        return int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out int index) ? index : null;
    }

    private static Instance? ChildValue(Instance? parent, string token, int? index)
    {
        if (parent is null)
        {
            return null;
        }

        if (parent.Kind == InstanceKind.Object)
        {
            return parent.TryGetMember(token, out Instance? member) ? member : null;
        }

        if (parent.Kind == InstanceKind.Array && index is int position && position < parent.Items.Count)
        {
            return parent.Items[position];
        }

        return null;
    }
}
