namespace Cfgedit.Core.Schema.Keywords;

// Keywords that apply subschemas to the instance or to its children. Every subschema is evaluated through Site.Run, so errors
// from it are reported in place, and evaluation paths follow the keyword and token that led to it.

/// <summary><c>$ref</c>: evaluates the target, with the target's errors reported under <c>/$ref</c> in the evaluation path.</summary>
internal sealed class RefKeyword : SchemaKeyword
{
    private readonly SchemaNode _target;

    private RefKeyword(SchemaNode target) : base("$ref")
    {
        _target = target;
    }

    public static SchemaKeyword Compile(CompileContext context, Instance value)
    {
        if (value.Kind != InstanceKind.String)
        {
            throw context.Error("$ref", "must be a string");
        }

        SchemaLocation target = context.Index.Resolve(context.Location, value.String!);
        return new RefKeyword(context.Index.NodeAt(target));
    }

    public override bool Evaluate(Site site) => site.Apply(_target, site.Path.Child(Name));
}

/// <summary><c>allOf</c>: every branch must pass. Each branch's errors are reported in place.</summary>
internal sealed class AllOfKeyword : SchemaKeyword
{
    private readonly SchemaNode[] _branches;

    private AllOfKeyword(SchemaNode[] branches) : base("allOf")
    {
        _branches = branches;
    }

    public static SchemaKeyword Compile(CompileContext context, Instance value) =>
        new AllOfKeyword(context.Subschemas("allOf", value));

    public override bool Evaluate(Site site)
    {
        JsonPath path = site.Path.Child(Name);
        bool valid = true;
        for (int index = 0; index < _branches.Length; index++)
        {
            if (!site.Apply(_branches[index], path.Child(index)))
            {
                valid = false;
            }
        }

        return valid;
    }
}

/// <summary>
/// <c>anyOf</c>: one branch must pass. Evaluation stops at the first branch that passes, so a passing <c>anyOf</c> reports nothing. A
/// failing one reports one error with every branch's errors in its detail. When a collector reads the annotations, every branch is
/// evaluated, so that the annotations of all passing branches count.
/// </summary>
internal sealed class AnyOfKeyword : SchemaKeyword
{
    private readonly SchemaNode[] _branches;
    private readonly IReadOnlyList<string?> _titles;

    private AnyOfKeyword(SchemaNode[] branches) : base("anyOf")
    {
        _branches = branches;
        _titles = TitlesOf(branches);
    }

    /// <summary>The <c>title</c> of each branch, in order: the string title of the branch schema, or null when it has none.</summary>
    internal static IReadOnlyList<string?> TitlesOf(SchemaNode[] branches) =>
        branches.Select(branch => branch.Location.Json.Kind == InstanceKind.Object
            && branch.Location.Json.TryGetMember("title", out Instance? title)
            && title.Kind == InstanceKind.String
                ? title.String
                : null).ToArray();

    public static SchemaKeyword Compile(CompileContext context, Instance value) =>
        new AnyOfKeyword(context.Subschemas("anyOf", value));

    public override bool Evaluate(Site site)
    {
        JsonPath path = site.Path.Child(Name);
        var branches = new List<IReadOnlyList<SchemaError>>(_branches.Length);
        bool passed = false;
        for (int index = 0; index < _branches.Length; index++)
        {
            var errors = new List<SchemaError>();
            Annotations? child = site.Annotations is null ? null : new Annotations();
            if (site.Run.Evaluate(_branches[index], site.Instance, path.Child(index), site.At, errors, child))
            {
                // A passing branch reports nothing but its warnings, and they still count.
                site.Errors.AddRange(errors.Where(error => error.Severity == SchemaSeverity.Warning));
                if (site.Annotations is null)
                {
                    return true;
                }

                passed = true;
                site.Merge(child);
            }

            branches.Add(errors);
        }

        return passed || site.Fail(this, new SchemaErrorDetail { Branches = branches, BranchTitles = _titles });
    }
}

/// <summary>
/// <c>oneOf</c>: exactly one branch must pass. Every branch is evaluated, so the passing ones are known. A failing one reports one error
/// with every branch's errors and the indexes of the passing branches in its detail.
/// </summary>
internal sealed class OneOfKeyword : SchemaKeyword
{
    private readonly SchemaNode[] _branches;
    private readonly IReadOnlyList<string?> _titles;

    private OneOfKeyword(SchemaNode[] branches) : base("oneOf")
    {
        _branches = branches;
        _titles = AnyOfKeyword.TitlesOf(branches);
    }

    public static SchemaKeyword Compile(CompileContext context, Instance value) =>
        new OneOfKeyword(context.Subschemas("oneOf", value));

    public override bool Evaluate(Site site)
    {
        JsonPath path = site.Path.Child(Name);
        var branches = new List<IReadOnlyList<SchemaError>>(_branches.Length);
        var valid = new List<int>();
        Annotations? passing = null;
        List<SchemaError> passingWarnings = [];
        for (int index = 0; index < _branches.Length; index++)
        {
            var errors = new List<SchemaError>();
            Annotations? child = site.Annotations is null ? null : new Annotations();
            if (site.Run.Evaluate(_branches[index], site.Instance, path.Child(index), site.At, errors, child))
            {
                valid.Add(index);
                passing = child;
                passingWarnings = errors.Where(error => error.Severity == SchemaSeverity.Warning).ToList();
            }

            branches.Add(errors);
        }

        if (valid.Count == 1)
        {
            // The one passing branch decides, so its warnings are the keyword's.
            site.Errors.AddRange(passingWarnings);
            site.Merge(passing);
            return true;
        }

        return site.Fail(this, new SchemaErrorDetail { Branches = branches, ValidBranches = valid, BranchTitles = _titles });
    }
}

/// <summary><c>not</c>: the subschema must fail. Its own errors are not reported; <c>not</c> reports one error when it passes.</summary>
internal sealed class NotKeyword : SchemaKeyword
{
    private readonly SchemaNode _subschema;

    private NotKeyword(SchemaNode subschema) : base("not")
    {
        _subschema = subschema;
    }

    public static SchemaKeyword Compile(CompileContext context, Instance value) =>
        new NotKeyword(context.Subschema("not", value));

    public override bool Evaluate(Site site)
    {
        var discarded = new List<SchemaError>();
        if (!site.Run.Evaluate(_subschema, site.Instance, site.Path.Child(Name), site.At, discarded))
        {
            return true;
        }

        return site.Fail(this);
    }
}

/// <summary>
/// <c>if</c> with its <c>then</c> and <c>else</c>: <c>if</c>'s own errors are not reported. The chosen branch decides the result and
/// reports its errors under <c>/then</c> or <c>/else</c>. Without the chosen branch the result passes.
/// </summary>
internal sealed class IfKeyword : SchemaKeyword
{
    private readonly SchemaNode _if;
    private readonly SchemaNode? _then;
    private readonly SchemaNode? _else;

    private IfKeyword(SchemaNode ifSchema, SchemaNode? thenSchema, SchemaNode? elseSchema) : base("if")
    {
        _if = ifSchema;
        _then = thenSchema;
        _else = elseSchema;
    }

    public static SchemaKeyword Compile(CompileContext context, Instance value)
    {
        SchemaNode ifSchema = context.Subschema("if", value);
        SchemaNode? thenSchema = null;
        SchemaNode? elseSchema = null;
        if (context.Schema.TryGetMember("then", out Instance? thenValue))
        {
            thenSchema = context.Subschema("then", thenValue);
        }

        if (context.Schema.TryGetMember("else", out Instance? elseValue))
        {
            elseSchema = context.Subschema("else", elseValue);
        }

        return new IfKeyword(ifSchema, thenSchema, elseSchema);
    }

    public override bool Evaluate(Site site)
    {
        // The annotations of "if" count when it passes; its errors do not.
        Annotations? ifAnnotations = site.Annotations is null ? null : new Annotations();
        bool passed = site.Run.Evaluate(_if, site.Instance, site.Path.Child("if"), site.At, new List<SchemaError>(), ifAnnotations);
        if (passed)
        {
            site.Merge(ifAnnotations);
        }

        SchemaNode? chosen = passed ? _then : _else;
        if (chosen is null)
        {
            return true;
        }

        return site.Apply(chosen, site.Path.Child(passed ? "then" : "else"));
    }
}

/// <summary><c>properties</c>: each named property that the instance has is checked against its schema.</summary>
internal sealed class PropertiesKeyword : SchemaKeyword
{
    private readonly (string Name, SchemaNode Schema)[] _properties;

    private PropertiesKeyword((string Name, SchemaNode Schema)[] properties) : base("properties")
    {
        _properties = properties;
    }

    public static SchemaKeyword? Compile(CompileContext context, Instance value)
    {
        if (value.Kind != InstanceKind.Object)
        {
            throw context.Error("properties", "must be an object");
        }

        var properties = new List<(string, SchemaNode)>();
        foreach (string key in value.Keys)
        {
            value.TryGetMember(key, out Instance? schema);
            properties.Add((key, context.Subschema("properties", schema!, key)));
            context.PropertyNames.Add(key);
        }

        return new PropertiesKeyword(properties.ToArray());
    }

    public override bool Evaluate(Site site)
    {
        JsonPath path = site.Path.Child(Name);
        bool valid = true;
        foreach ((string name, SchemaNode schema) in _properties)
        {
            if (site.Instance.TryGetMember(name, out Instance? value))
            {
                site.Annotations?.AddProperty(name);
                if (!site.Run.Evaluate(schema, value, path.Child(name), site.At.Child(name), site.Errors))
                {
                    valid = false;
                }
            }
        }

        return valid;
    }
}

/// <summary><c>patternProperties</c>: each instance property whose name matches a pattern is checked against its schema.</summary>
internal sealed class PatternPropertiesKeyword : SchemaKeyword
{
    private readonly (string Pattern, EcmaRegex Regex, SchemaNode Schema)[] _patterns;

    private PatternPropertiesKeyword((string Pattern, EcmaRegex Regex, SchemaNode Schema)[] patterns) : base("patternProperties")
    {
        _patterns = patterns;
    }

    public static SchemaKeyword? Compile(CompileContext context, Instance value)
    {
        if (value.Kind != InstanceKind.Object)
        {
            throw context.Error("patternProperties", "must be an object");
        }

        var patterns = new List<(string, EcmaRegex, SchemaNode)>();
        foreach (string pattern in value.Keys)
        {
            EcmaRegex regex;
            try
            {
                regex = EcmaRegex.Create(pattern);
            }
            catch (EcmaRegexException ex)
            {
                throw context.Error("patternProperties", $"has a pattern that is not a valid regular expression: {ex.Message}");
            }
            catch (EcmaUntranslatableException ex)
            {
                // The keyword is skipped, and so is additionalProperties, which depends on the names the patterns cover.
                context.PatternPropertiesUntranslatable = true;
                context.Warn("patternProperties",
                    $"has a pattern that cannot be translated to .NET ({ex.Message}), so the keyword is skipped");
                return null;
            }

            value.TryGetMember(pattern, out Instance? schema);
            context.PatternProperties.Add(regex);
            patterns.Add((pattern, regex, context.Subschema("patternProperties", schema!, pattern)));
        }

        return new PatternPropertiesKeyword(patterns.ToArray());
    }

    public override bool Evaluate(Site site)
    {
        JsonPath path = site.Path.Child(Name);
        bool valid = true;
        foreach ((string pattern, EcmaRegex regex, SchemaNode schema) in _patterns)
        {
            JsonPath patternPath = path.Child(pattern);
            foreach (string key in site.Instance.Keys)
            {
                if (regex.IsMatch(key) && site.Instance.TryGetMember(key, out Instance? value))
                {
                    site.Annotations?.AddProperty(key);
                    if (!site.Run.Evaluate(schema, value, patternPath, site.At.Child(key), site.Errors))
                    {
                        valid = false;
                    }
                }
            }
        }

        return valid;
    }
}

/// <summary>
/// <c>additionalProperties</c>: applies to the properties that <c>properties</c> and <c>patternProperties</c> do not name. A boolean
/// <c>false</c> reports the disallowed names in one error. A <c>true</c> has no effect and is not compiled.
/// </summary>
internal sealed class AdditionalPropertiesKeyword : SchemaKeyword
{
    private readonly HashSet<string>? _names;
    private readonly EcmaRegex[] _patterns;
    private readonly SchemaNode? _schema;
    private readonly bool _everything;

    private AdditionalPropertiesKeyword(HashSet<string>? names, EcmaRegex[] patterns, SchemaNode? schema, bool everything = false)
        : base("additionalProperties")
    {
        _names = names;
        _patterns = patterns;
        _schema = schema;
        _everything = everything;
    }

    public static SchemaKeyword? Compile(CompileContext context, Instance value)
    {
        if (value.Kind == InstanceKind.Boolean)
        {
            // In draft-04 a boolean is allowed here as well: only schema positions are restricted there.
            if (value.Boolean)
            {
                // From 2019-09 a true still evaluates every property it applies to, which unevaluatedProperties reads.
                return context.IsModern ? new AdditionalPropertiesKeyword(null, [], null, everything: true) : null;
            }

            if (context.PatternPropertiesUntranslatable)
            {
                return SkippedBecauseOfPatterns(context);
            }

            return new AdditionalPropertiesKeyword(new HashSet<string>(context.PropertyNames, StringComparer.Ordinal),
                context.PatternProperties.ToArray(), null);
        }

        if (context.PatternPropertiesUntranslatable)
        {
            return SkippedBecauseOfPatterns(context);
        }

        SchemaNode schema = context.Subschema("additionalProperties", value);
        return new AdditionalPropertiesKeyword(new HashSet<string>(context.PropertyNames, StringComparer.Ordinal),
            context.PatternProperties.ToArray(), schema);
    }

    // additionalProperties needs to know which names patternProperties covers. When one of its patterns cannot be translated, it cannot know,
    // so it is skipped, with a warning, rather than reporting names that the pattern might name.
    private static SchemaKeyword? SkippedBecauseOfPatterns(CompileContext context)
    {
        context.Warn("additionalProperties",
            "is skipped, because a pattern in patternProperties cannot be translated to .NET, so the names it covers are not known");
        return null;
    }

    public override bool Evaluate(Site site)
    {
        if (_everything)
        {
            site.Annotations?.AddAllProperties();
            return true;
        }

        JsonPath path = site.Path.Child(Name);
        if (_schema is null)
        {
            var disallowed = new List<string>();
            foreach (string key in site.Instance.Keys)
            {
                if (!IsNamed(key))
                {
                    disallowed.Add(key);
                }
            }

            return disallowed.Count == 0 || site.Fail(this, new SchemaErrorDetail { Names = disallowed });
        }

        bool valid = true;
        foreach (string key in site.Instance.Keys)
        {
            if (!IsNamed(key) && site.Instance.TryGetMember(key, out Instance? value)
                && !site.Run.Evaluate(_schema, value, path, site.At.Child(key), site.Errors))
            {
                valid = false;
            }
        }

        // The schema applies to every property the others did not name, so all of them are evaluated.
        site.Annotations?.AddAllProperties();
        return valid;
    }

    private bool IsNamed(string key)
    {
        if (_names is not null && _names.Contains(key))
        {
            return true;
        }

        foreach (EcmaRegex pattern in _patterns)
        {
            if (pattern.IsMatch(key))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary><c>items</c>: a single schema for every item, or one schema per position (the tuple form).</summary>
internal sealed class ItemsKeyword : SchemaKeyword
{
    private readonly SchemaNode? _single;
    private readonly SchemaNode[]? _tuple;

    private ItemsKeyword(SchemaNode? single, SchemaNode[]? tuple) : base("items")
    {
        _single = single;
        _tuple = tuple;
    }

    public static SchemaKeyword Compile(CompileContext context, Instance value)
    {
        if (value.Kind == InstanceKind.Array)
        {
            SchemaNode[] tuple = context.Subschemas("items", value);
            context.TupleLength = tuple.Length;
            return new ItemsKeyword(null, tuple);
        }

        return new ItemsKeyword(context.Subschema("items", value), null);
    }

    public override bool Evaluate(Site site)
    {
        if (site.Instance.Kind != InstanceKind.Array)
        {
            return true;
        }

        JsonPath path = site.Path.Child(Name);
        if (_tuple is null)
        {
            site.Annotations?.AddAllItems();
        }
        else
        {
            site.Annotations?.AddPrefix(Math.Min(site.Instance.Items.Count, _tuple.Length));
        }

        bool valid = true;
        for (int index = 0; index < site.Instance.Items.Count; index++)
        {
            SchemaNode? schema = _tuple is null ? _single : index < _tuple.Length ? _tuple[index] : null;
            if (schema is null)
            {
                break;
            }

            JsonPath childPath = _tuple is null ? path : path.Child(index);
            if (!site.Run.Evaluate(schema, site.Instance.Items[index], childPath, site.At.Child(index), site.Errors))
            {
                valid = false;
            }
        }

        return valid;
    }
}

/// <summary>
/// <c>additionalItems</c>: applies to the items past the tuple of an <c>items</c> array. It has no effect without that array. A boolean
/// <c>false</c> reports the extra items in one error whose limit is the tuple length.
/// </summary>
internal sealed class AdditionalItemsKeyword : SchemaKeyword
{
    private readonly SchemaNode? _schema;
    private readonly int _tupleLength;
    private readonly bool _everything;

    private AdditionalItemsKeyword(SchemaNode? schema, int tupleLength, bool everything = false) : base("additionalItems")
    {
        _schema = schema;
        _tupleLength = tupleLength;
        _everything = everything;
    }

    public static SchemaKeyword? Compile(CompileContext context, Instance value)
    {
        if (context.TupleLength < 0)
        {
            return null;
        }

        if (value.Kind == InstanceKind.Boolean)
        {
            if (value.Boolean)
            {
                // From 2019-09 a true still evaluates the items it applies to, which unevaluatedItems reads.
                return context.IsModern ? new AdditionalItemsKeyword(null, context.TupleLength, everything: true) : null;
            }

            return new AdditionalItemsKeyword(null, context.TupleLength);
        }

        return new AdditionalItemsKeyword(context.Subschema("additionalItems", value), context.TupleLength);
    }

    public override bool Evaluate(Site site)
    {
        if (site.Instance.Kind != InstanceKind.Array || site.Instance.Items.Count <= _tupleLength)
        {
            return true;
        }

        if (_everything)
        {
            site.Annotations?.AddAllItems();
            return true;
        }

        if (_schema is null)
        {
            return site.Fail(this, new SchemaErrorDetail { Limit = _tupleLength.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        }

        JsonPath path = site.Path.Child(Name);
        bool valid = true;
        for (int index = _tupleLength; index < site.Instance.Items.Count; index++)
        {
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
/// <c>contains</c>: the number of items that pass must be at least <c>minContains</c> (1 by default; 0 lets it pass with none) and, when
/// <c>maxContains</c> is given, at most that. The bounds are read only from 2019-09 on, and only when the validation vocabulary is active.
/// A failing one reports one error. An empty array fails unless <c>minContains</c> is 0. The matched indexes are annotations.
/// </summary>
internal sealed class ContainsKeyword : SchemaKeyword
{
    private readonly SchemaNode _schema;
    private readonly long _minimum;
    private readonly long? _maximum;
    private readonly bool _explicitMinimum;

    private ContainsKeyword(SchemaNode schema, long minimum, long? maximum, bool explicitMinimum) : base("contains")
    {
        _schema = schema;
        _minimum = minimum;
        _maximum = maximum;
        _explicitMinimum = explicitMinimum;
    }

    public static SchemaKeyword Compile(CompileContext context, Instance value)
    {
        long minimum = 1;
        long? maximum = null;
        bool explicitMinimum = false;
        if (context.IsModern && (context.Location.Vocabularies & Vocabularies.Validation) != 0)
        {
            if (context.Schema.TryGetMember("minContains", out Instance? min))
            {
                minimum = NumberSupport.NonNegativeInteger(context, "minContains", min);
                explicitMinimum = true;
            }

            if (context.Schema.TryGetMember("maxContains", out Instance? max))
            {
                maximum = NumberSupport.NonNegativeInteger(context, "maxContains", max);
            }
        }

        return new ContainsKeyword(context.Subschema("contains", value), minimum, maximum, explicitMinimum);
    }

    public override bool Evaluate(Site site)
    {
        if (site.Instance.Kind != InstanceKind.Array)
        {
            return true;
        }

        JsonPath path = site.Path.Child(Name);
        long matches = 0;
        for (int index = 0; index < site.Instance.Items.Count; index++)
        {
            var discarded = new List<SchemaError>();
            if (site.Run.Evaluate(_schema, site.Instance.Items[index], path, site.At.Child(index), discarded))
            {
                matches++;
                site.Annotations?.AddItem(index);
            }
        }

        // Every item is counted, so the reported count is the true one (a message names it).
        if (matches < _minimum)
        {
            // The failing bound is reported under its own name, as the 2019-09 and 2020-12 output format says; without minContains it is contains.
            // Without minContains the message does not name a count, so the detail is empty.
            return _explicitMinimum
                ? site.Fail("minContains", new SchemaErrorDetail { Count = matches, Limit = _minimum.ToString(System.Globalization.CultureInfo.InvariantCulture) })
                : site.Fail(Name, SchemaErrorDetail.None);
        }

        if (_maximum is { } maximumCount && matches > maximumCount)
        {
            return site.Fail("maxContains", new SchemaErrorDetail { Count = matches, Limit = maximumCount.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        }

        return true;
    }
}

/// <summary>
/// <c>minContains</c> and <c>maxContains</c>: they have no effect of their own, and <c>contains</c> reads them. Their values are checked
/// here, so a malformed one is an error even when it stands alone.
/// </summary>
internal static class ContainsBoundKeyword
{
    public static SchemaKeyword? CompileMinimum(CompileContext context, Instance value)
    {
        NumberSupport.NonNegativeInteger(context, "minContains", value);
        return null;
    }

    public static SchemaKeyword? CompileMaximum(CompileContext context, Instance value)
    {
        NumberSupport.NonNegativeInteger(context, "maxContains", value);
        return null;
    }
}

/// <summary><c>propertyNames</c>: every property name is checked as a string. Errors point at the object.</summary>
internal sealed class PropertyNamesKeyword : SchemaKeyword
{
    private readonly SchemaNode _schema;

    private PropertyNamesKeyword(SchemaNode schema) : base("propertyNames")
    {
        _schema = schema;
    }

    public static SchemaKeyword Compile(CompileContext context, Instance value) =>
        new PropertyNamesKeyword(context.Subschema("propertyNames", value));

    public override bool Evaluate(Site site)
    {
        if (site.Instance.Kind != InstanceKind.Object)
        {
            return true;
        }

        JsonPath path = site.Path.Child(Name);
        bool valid = true;
        foreach (string key in site.Instance.Keys)
        {
            if (!site.Run.Evaluate(_schema, Instance.CreateString(key), path, site.At, site.Errors))
            {
                valid = false;
            }
        }

        return valid;
    }
}

/// <summary>
/// <c>dependencies</c> (draft-04 to draft-07). An array lists the names that must be present when the property is; a schema applies to
/// the whole instance when the property is present.
/// </summary>
internal sealed class DependenciesKeyword : SchemaKeyword
{
    private readonly (string Key, string[] Names)[] _names;
    private readonly (string Key, SchemaNode Schema)[] _schemas;

    private DependenciesKeyword((string Key, string[] Names)[] names, (string Key, SchemaNode Schema)[] schemas) : base("dependencies")
    {
        _names = names;
        _schemas = schemas;
    }

    public static SchemaKeyword? Compile(CompileContext context, Instance value)
    {
        if (value.Kind != InstanceKind.Object)
        {
            throw context.Error("dependencies", "must be an object");
        }

        var names = new List<(string, string[])>();
        var schemas = new List<(string, SchemaNode)>();
        foreach (string key in value.Keys)
        {
            value.TryGetMember(key, out Instance? dependency);
            if (dependency!.Kind == InstanceKind.Array)
            {
                var required = new List<string>();
                foreach (Instance item in dependency.Items)
                {
                    if (item.Kind != InstanceKind.String)
                    {
                        throw context.Error("dependencies", "lists property names as strings");
                    }

                    required.Add(item.String!);
                }

                names.Add((key, required.ToArray()));
            }
            else
            {
                schemas.Add((key, context.Subschema("dependencies", dependency, key)));
            }
        }

        return new DependenciesKeyword(names.ToArray(), schemas.ToArray());
    }

    public override bool Evaluate(Site site)
    {
        bool valid = true;
        foreach ((string key, string[] required) in _names)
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

        JsonPath path = site.Path.Child(Name);
        foreach ((string key, SchemaNode schema) in _schemas)
        {
            if (site.Instance.TryGetMember(key, out _)
                && !site.Run.Evaluate(schema, site.Instance, path.Child(key), site.At, site.Errors))
            {
                valid = false;
            }
        }

        return valid;
    }
}
