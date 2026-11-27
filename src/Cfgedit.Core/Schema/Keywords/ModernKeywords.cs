namespace Cfgedit.Core.Schema.Keywords;

// Keywords that exist only from 2019-09 or 2020-12: the 2020-12 tuple and items, the dynamic references, the dependent keywords and the
// unevaluated keywords. Each one that reads or writes an annotation says so in its evaluation.

/// <summary>2020-12 <c>prefixItems</c>: the schema of each leading item. Its annotation is the count of the items it evaluated.</summary>
internal sealed class PrefixItemsKeyword : SchemaKeyword
{
    private readonly SchemaNode[] _tuple;

    private PrefixItemsKeyword(SchemaNode[] tuple) : base("prefixItems")
    {
        _tuple = tuple;
    }

    public static SchemaKeyword Compile(CompileContext context, Instance value) =>
        new PrefixItemsKeyword(context.Subschemas("prefixItems", value));

    public override bool Evaluate(Site site)
    {
        if (site.Instance.Kind != InstanceKind.Array)
        {
            return true;
        }

        int count = Math.Min(site.Instance.Items.Count, _tuple.Length);
        site.Annotations?.AddPrefix(count);
        JsonPath path = site.Path.Child(Name);
        bool valid = true;
        for (int index = 0; index < count; index++)
        {
            if (!site.Run.Evaluate(_tuple[index], site.Instance.Items[index], path.Child(index), site.At.Child(index), site.Errors))
            {
                valid = false;
            }
        }

        return valid;
    }
}

/// <summary>
/// 2020-12 <c>items</c>: a single schema, applied to every item after the <c>prefixItems</c>. The array form is not a 2020-12 keyword, so it
/// is an error. It applies to all the items it covers, so its annotation is "all".
/// </summary>
internal sealed class ItemsAfterPrefixKeyword : SchemaKeyword
{
    private readonly SchemaNode _schema;
    private readonly int _prefix;

    private ItemsAfterPrefixKeyword(SchemaNode schema, int prefix) : base("items")
    {
        _schema = schema;
        _prefix = prefix;
    }

    public static SchemaKeyword Compile(CompileContext context, Instance value)
    {
        int prefix = context.Schema.TryGetMember("prefixItems", out Instance? tuple) && tuple.Kind == InstanceKind.Array ? tuple.Items.Count : 0;
        return new ItemsAfterPrefixKeyword(context.Subschema("items", value), prefix);
    }

    public override bool Evaluate(Site site)
    {
        if (site.Instance.Kind != InstanceKind.Array)
        {
            return true;
        }

        site.Annotations?.AddAllItems();
        JsonPath path = site.Path.Child(Name);
        bool valid = true;
        for (int index = _prefix; index < site.Instance.Items.Count; index++)
        {
            if (!site.Run.Evaluate(_schema, site.Instance.Items[index], path, site.At.Child(index), site.Errors))
            {
                valid = false;
            }
        }

        return valid;
    }
}

/// <summary>
/// 2020-12 <c>$dynamicRef</c>. It resolves statically to its target. When the target is a dynamic anchor (its <c>$dynamicAnchor</c> has the
/// reference's name), the outermost resource in the dynamic scope that defines an anchor of that name is the target instead.
/// </summary>
internal sealed class DynamicRefKeyword : SchemaKeyword
{
    private readonly SchemaIndex _index;
    private readonly SchemaNode _staticTarget;
    private readonly string? _anchor;

    private DynamicRefKeyword(SchemaIndex index, SchemaNode staticTarget, string? anchor) : base("$dynamicRef")
    {
        _index = index;
        _staticTarget = staticTarget;
        _anchor = anchor;
    }

    public static SchemaKeyword Compile(CompileContext context, Instance value)
    {
        if (value.Kind != InstanceKind.String)
        {
            throw context.Error("$dynamicRef", "must be a string");
        }

        SchemaLocation target = context.Index.Resolve(context.Location, value.String!, "$dynamicRef");
        return new DynamicRefKeyword(context.Index, context.Index.NodeAt(target), PlainAnchorName(value.String!));
    }

    public override bool Evaluate(Site site)
    {
        SchemaNode target = _staticTarget;
        if (_anchor is not null && IsDynamicAnchorTarget(target.Location))
        {
            foreach (SchemaLocation resource in site.Run.DynamicScope)
            {
                SchemaLocation? found = _index.DynamicAnchor(resource.BaseUri, _anchor);
                if (found is not null)
                {
                    target = _index.NodeAt(found);
                    break;
                }
            }
        }

        return site.Apply(target, site.Path.Child(Name));
    }

    // The target is a dynamic anchor when its own $dynamicAnchor has the reference's name.
    private bool IsDynamicAnchorTarget(SchemaLocation location) =>
        location.Json.Kind == InstanceKind.Object
        && location.Json.TryGetMember("$dynamicAnchor", out Instance? name)
        && name.Kind == InstanceKind.String
        && name.String == _anchor;

    // The name of a fragment that is not a JSON pointer ("#meta" names "meta"), or null.
    internal static string? PlainAnchorName(string reference)
    {
        int hash = reference.IndexOf('#', StringComparison.Ordinal);
        if (hash < 0)
        {
            return null;
        }

        string fragment = reference[(hash + 1)..];
        if (fragment.Length == 0 || fragment[0] == '/')
        {
            return null;
        }

        return Uri.UnescapeDataString(fragment);
    }
}

/// <summary>
/// 2019-09 <c>$recursiveRef</c>. It resolves statically to its target. When the target resource has <c>$recursiveAnchor: true</c>, the target
/// is the outermost resource of the dynamic scope that has it, found by walking the scope from the innermost resource outwards and stopping at
/// the first resource without it. A resource outside the stop (the test document, for one) does not block the walk.
/// </summary>
internal sealed class RecursiveRefKeyword : SchemaKeyword
{
    private readonly SchemaIndex _index;
    private readonly SchemaNode _staticTarget;

    private RecursiveRefKeyword(SchemaIndex index, SchemaNode staticTarget) : base("$recursiveRef")
    {
        _index = index;
        _staticTarget = staticTarget;
    }

    public static SchemaKeyword Compile(CompileContext context, Instance value)
    {
        if (value.Kind != InstanceKind.String)
        {
            throw context.Error("$recursiveRef", "must be a string");
        }

        SchemaLocation target = context.Index.Resolve(context.Location, value.String!, "$recursiveRef");
        return new RecursiveRefKeyword(context.Index, context.Index.NodeAt(target));
    }

    public override bool Evaluate(Site site)
    {
        SchemaNode target = _staticTarget;
        if (HasRecursiveAnchor(target.Location.BaseUri))
        {
            Uri? outermost = null;
            IReadOnlyList<SchemaLocation> scope = site.Run.DynamicScope;
            for (int index = scope.Count - 1; index >= 0; index--)
            {
                if (!HasRecursiveAnchor(scope[index].BaseUri))
                {
                    break;
                }

                outermost = scope[index].BaseUri;
            }

            if (outermost is not null && _index.ResourceRoot(outermost) is { } root)
            {
                target = _index.NodeAt(root);
            }
        }

        return site.Apply(target, site.Path.Child(Name));
    }

    // True when the resource root with this base URI declares $recursiveAnchor: true.
    private bool HasRecursiveAnchor(Uri baseUri) =>
        _index.ResourceRoot(baseUri) is { } root
        && root.Json.TryGetMember("$recursiveAnchor", out Instance? flag)
        && flag.Kind == InstanceKind.Boolean
        && flag.Boolean;
}

/// <summary>2019-09 and 2020-12 <c>dependentSchemas</c>: when a property is present, its schema applies to the whole instance.</summary>
internal sealed class DependentSchemasKeyword : SchemaKeyword
{
    private readonly (string Key, SchemaNode Schema)[] _schemas;

    private DependentSchemasKeyword((string Key, SchemaNode Schema)[] schemas) : base("dependentSchemas")
    {
        _schemas = schemas;
    }

    public static SchemaKeyword? Compile(CompileContext context, Instance value)
    {
        if (value.Kind != InstanceKind.Object)
        {
            throw context.Error("dependentSchemas", "must be an object");
        }

        var schemas = new List<(string, SchemaNode)>();
        foreach (string key in value.Keys)
        {
            value.TryGetMember(key, out Instance? schema);
            schemas.Add((key, context.Subschema("dependentSchemas", schema!, key)));
        }

        return new DependentSchemasKeyword(schemas.ToArray());
    }

    public override bool Evaluate(Site site)
    {
        JsonPath path = site.Path.Child(Name);
        bool valid = true;
        foreach ((string key, SchemaNode schema) in _schemas)
        {
            if (site.Instance.TryGetMember(key, out _) && !site.Apply(schema, path.Child(key)))
            {
                valid = false;
            }
        }

        return valid;
    }
}

/// <summary>2019-09 and 2020-12 <c>dependentRequired</c>: when a property is present, the listed names must be present too.</summary>
internal sealed class DependentRequiredKeyword : SchemaKeyword
{
    private readonly (string Key, string[] Names)[] _dependencies;

    private DependentRequiredKeyword((string Key, string[] Names)[] dependencies) : base("dependentRequired")
    {
        _dependencies = dependencies;
    }

    public static SchemaKeyword? Compile(CompileContext context, Instance value)
    {
        if (value.Kind != InstanceKind.Object)
        {
            throw context.Error("dependentRequired", "must be an object");
        }

        var dependencies = new List<(string, string[])>();
        foreach (string key in value.Keys)
        {
            value.TryGetMember(key, out Instance? names);
            if (names!.Kind != InstanceKind.Array)
            {
                throw context.Error("dependentRequired", "must map property names to arrays of property names");
            }

            var required = new List<string>();
            foreach (Instance item in names.Items)
            {
                if (item.Kind != InstanceKind.String)
                {
                    throw context.Error("dependentRequired", "lists property names as strings");
                }

                required.Add(item.String!);
            }

            dependencies.Add((key, required.ToArray()));
        }

        return new DependentRequiredKeyword(dependencies.ToArray());
    }

    public override bool Evaluate(Site site)
    {
        bool valid = true;
        foreach ((string key, string[] required) in _dependencies)
        {
            if (!site.Instance.TryGetMember(key, out _))
            {
                continue;
            }

            var missing = required.Where(name => !site.Instance.TryGetMember(name, out _)).ToList();
            if (missing.Count > 0)
            {
                site.Fail(this, new SchemaErrorDetail { Names = missing, Trigger = key });
                valid = false;
            }
        }

        return valid;
    }
}

/// <summary>
/// <c>unevaluatedItems</c> (2019-09 and 2020-12): applies to each item that no keyword of the same schema object (or of an applicator
/// that passed) evaluated. The annotation is "all", since the keyword covers every item.
/// </summary>
internal sealed class UnevaluatedItemsKeyword : SchemaKeyword
{
    private readonly SchemaNode _schema;

    private UnevaluatedItemsKeyword(SchemaNode schema) : base("unevaluatedItems")
    {
        _schema = schema;
    }

    public override bool ReadsAnnotations => true;

    public static SchemaKeyword Compile(CompileContext context, Instance value) =>
        new UnevaluatedItemsKeyword(context.Subschema("unevaluatedItems", value));

    public override bool Evaluate(Site site)
    {
        if (site.Instance.Kind != InstanceKind.Array)
        {
            return true;
        }

        JsonPath path = site.Path.Child(Name);
        bool valid = true;
        for (int index = 0; index < site.Instance.Items.Count; index++)
        {
            if (site.Annotations is { } annotations && annotations.HasItem(index))
            {
                continue;
            }

            if (!site.Run.Evaluate(_schema, site.Instance.Items[index], path, site.At.Child(index), site.Errors))
            {
                valid = false;
            }
        }

        site.Annotations?.AddAllItems();
        return valid;
    }
}

/// <summary>
/// <c>unevaluatedProperties</c> (2019-09 and 2020-12): applies to each property that no keyword of the same schema object (or of an
/// applicator that passed) evaluated. A boolean <c>false</c> reports the names in one error. The annotation is "all".
/// </summary>
internal sealed class UnevaluatedPropertiesKeyword : SchemaKeyword
{
    private readonly SchemaNode _schema;

    private UnevaluatedPropertiesKeyword(SchemaNode schema) : base("unevaluatedProperties")
    {
        _schema = schema;
    }

    public override bool ReadsAnnotations => true;

    public static SchemaKeyword Compile(CompileContext context, Instance value) =>
        new UnevaluatedPropertiesKeyword(context.Subschema("unevaluatedProperties", value));

    public override bool Evaluate(Site site)
    {
        if (site.Instance.Kind != InstanceKind.Object)
        {
            return true;
        }

        bool Evaluated(string key) => site.Annotations is { } annotations && annotations.HasProperty(key);

        if (_schema.Constant == false)
        {
            var disallowed = site.Instance.Keys.Where(key => !Evaluated(key)).ToList();
            site.Annotations?.AddAllProperties();
            return disallowed.Count == 0 || site.Fail(this, new SchemaErrorDetail { Names = disallowed });
        }

        JsonPath path = site.Path.Child(Name);
        bool valid = true;
        foreach (string key in site.Instance.Keys)
        {
            if (!Evaluated(key)
                && site.Instance.TryGetMember(key, out Instance? value)
                && !site.Run.Evaluate(_schema, value, path, site.At.Child(key), site.Errors))
            {
                valid = false;
            }
        }

        site.Annotations?.AddAllProperties();
        return valid;
    }
}
