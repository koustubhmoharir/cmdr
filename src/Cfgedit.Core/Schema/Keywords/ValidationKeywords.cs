using System.Numerics;

namespace Cfgedit.Core.Schema.Keywords;

/// <summary>Number helpers for the keywords: the draft-04 integer rule, ordering with the non-finite values, and counts.</summary>
internal static class NumberSupport
{
    /// <summary>
    /// True when the value is an integer in the dialect. From draft-06 a number is an integer when its value is whole (<c>1.0</c> counts).
    /// In draft-04 it must also be written without a fraction point or an exponent (hex digits are not an exponent).
    /// </summary>
    public static bool IsInteger(Instance value, SchemaDialect dialect)
    {
        if (value.Kind != InstanceKind.Number || !value.Number.IsInteger)
        {
            return false;
        }

        if (dialect != SchemaDialect.Draft4)
        {
            return true;
        }

        string text = value.NumberText!;
        return text.Contains('x') || text.Contains('X') || text.IndexOfAny(['.', 'e', 'E']) < 0;
    }

    /// <summary>
    /// Orders two numbers, with the infinities at the ends. Returns null when either is NaN, because NaN is not ordered with anything.
    /// </summary>
    public static int? Compare(JsonNumber a, JsonNumber b)
    {
        if (a.IsFinite && b.IsFinite)
        {
            return a.CompareTo(b);
        }

        if (Rank(a) is null || Rank(b) is null)
        {
            return null;
        }

        return Rank(a)!.Value.CompareTo(Rank(b)!.Value);
    }

    /// <summary>A non-negative integer keyword value, clamped to <see cref="long.MaxValue"/> (no count can exceed it).</summary>
    /// <exception cref="CfgeditException">The value is not a non-negative integer for the dialect.</exception>
    public static long NonNegativeInteger(CompileContext context, string keyword, Instance value)
    {
        if (!IsInteger(value, context.Dialect) || value.Number.Mantissa.Sign < 0)
        {
            throw context.Error(keyword, "must be a non-negative integer");
        }

        JsonNumber number = value.Number;
        if (number.Exponent > 18)
        {
            return long.MaxValue;
        }

        BigInteger whole = number.Mantissa * BigInteger.Pow(10, number.Exponent);
        return whole > long.MaxValue ? long.MaxValue : (long)whole;
    }

    /// <summary>The number of Unicode code points: a surrogate pair is one, and a lone surrogate is one.</summary>
    public static int CodePointCount(string text)
    {
        int count = 0;
        for (int index = 0; index < text.Length; index++)
        {
            if (char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                index++;
            }

            count++;
        }

        return count;
    }

    // -1 below, 0 finite, 1 above. Null for NaN.
    private static int? Rank(JsonNumber value)
    {
        if (value.IsFinite)
        {
            return 0;
        }

        string text = value.ToString();
        return text switch
        {
            "Infinity" => 1,
            "-Infinity" => -1,
            _ => null,
        };
    }
}

/// <summary><c>type</c>: the instance must be one of the named types. <c>integer</c> follows the dialect's rule.</summary>
internal sealed class TypeKeyword : SchemaKeyword
{
    private static readonly string[] KnownTypes = ["array", "boolean", "integer", "null", "number", "object", "string"];

    private readonly string[] _types;

    private TypeKeyword(string[] types) : base("type")
    {
        _types = types;
    }

    public static SchemaKeyword Compile(CompileContext context, Instance value)
    {
        var names = new List<string>();
        if (value.Kind == InstanceKind.String)
        {
            names.Add(value.String!);
        }
        else if (value.Kind == InstanceKind.Array)
        {
            foreach (Instance item in value.Items)
            {
                if (item.Kind != InstanceKind.String)
                {
                    throw context.Error("type", "must name types as strings");
                }

                names.Add(item.String!);
            }
        }
        else
        {
            throw context.Error("type", "must be a type name or an array of type names");
        }

        if (names.Count == 0)
        {
            throw context.Error("type", "must name at least one type");
        }

        foreach (string name in names)
        {
            if (Array.IndexOf(KnownTypes, name) < 0)
            {
                throw context.Error("type", $"names '{name}', which is not a JSON Schema type");
            }
        }

        return new TypeKeyword(names.ToArray());
    }

    public override bool Evaluate(Site site)
    {
        foreach (string type in _types)
        {
            if (Matches(type, site.Instance, site.Node.Location.Dialect))
            {
                return true;
            }
        }

        return site.Fail(this, new SchemaErrorDetail { Names = _types });
    }

    private static bool Matches(string type, Instance value, SchemaDialect dialect) => type switch
    {
        "array" => value.Kind == InstanceKind.Array,
        "boolean" => value.Kind == InstanceKind.Boolean,
        "integer" => NumberSupport.IsInteger(value, dialect),
        "null" => value.Kind == InstanceKind.Null,
        "number" => value.Kind == InstanceKind.Number,
        "object" => value.Kind == InstanceKind.Object,
        "string" => value.Kind == InstanceKind.String,
        _ => false,
    };
}

/// <summary><c>enum</c> and <c>const</c>: the instance must equal one of the listed values (JSON equality).</summary>
internal sealed class AllowedValuesKeyword : SchemaKeyword
{
    private readonly IReadOnlyList<Instance> _allowed;

    private AllowedValuesKeyword(string name, IReadOnlyList<Instance> allowed) : base(name)
    {
        _allowed = allowed;
    }

    public static SchemaKeyword CompileEnum(CompileContext context, Instance value)
    {
        if (value.Kind != InstanceKind.Array)
        {
            throw context.Error("enum", "must be an array");
        }

        return new AllowedValuesKeyword("enum", value.Items);
    }

    public static SchemaKeyword CompileConst(CompileContext context, Instance value) =>
        new AllowedValuesKeyword("const", [value]);

    public override bool Evaluate(Site site)
    {
        foreach (Instance allowed in _allowed)
        {
            if (Instance.JsonEquals(site.Instance, allowed))
            {
                return true;
            }
        }

        return site.Fail(this, new SchemaErrorDetail { Allowed = _allowed });
    }
}

/// <summary>
/// <c>multipleOf</c>: a number must be a whole multiple of the divisor. A quotient whose exponent gap is too large to check exactly is not
/// an error: it is a warning with the divisor as its limit, and the instance is valid.
/// </summary>
internal sealed class MultipleOfKeyword : SchemaKeyword
{
    private readonly JsonNumber _divisor;
    private readonly string _text;

    private MultipleOfKeyword(JsonNumber divisor) : base("multipleOf")
    {
        _divisor = divisor;
        _text = divisor.ToString();
    }

    public static SchemaKeyword Compile(CompileContext context, Instance value)
    {
        if (value.Kind != InstanceKind.Number || !value.Number.IsFinite || value.Number.Mantissa.Sign <= 0)
        {
            throw context.Error("multipleOf", "must be a number greater than zero");
        }

        return new MultipleOfKeyword(value.Number);
    }

    public override bool Evaluate(Site site)
    {
        if (site.Instance.Kind != InstanceKind.Number)
        {
            return true;
        }

        return site.Instance.Number.IsMultipleOf(_divisor) switch
        {
            MultipleOfResult.No => site.Fail(this, new SchemaErrorDetail { Limit = _text }),
            MultipleOfResult.TooLarge => site.Warn(this, new SchemaErrorDetail { Limit = _text }),
            _ => true,
        };
    }
}

/// <summary>
/// <c>maximum</c>, <c>minimum</c> and, from draft-06, <c>exclusiveMaximum</c> and <c>exclusiveMinimum</c>. In draft-04 the boolean
/// <c>exclusiveMaximum</c> or <c>exclusiveMinimum</c> of the same object makes the bound exclusive.
/// </summary>
internal sealed class NumericBoundKeyword : SchemaKeyword
{
    private readonly JsonNumber _limit;
    private readonly string _text;
    private readonly bool _upper;
    private readonly bool _exclusive;

    private NumericBoundKeyword(string name, JsonNumber limit, bool upper, bool exclusive) : base(name)
    {
        _limit = limit;
        _text = limit.ToString();
        _upper = upper;
        _exclusive = exclusive;
    }

    public static SchemaKeyword? Maximum(CompileContext context, Instance value) =>
        Create(context, "maximum", value, upper: true, exclusive: DraftFourExclusive(context, "exclusiveMaximum"));

    public static SchemaKeyword? Minimum(CompileContext context, Instance value) =>
        Create(context, "minimum", value, upper: false, exclusive: DraftFourExclusive(context, "exclusiveMinimum"));

    public static SchemaKeyword? ExclusiveMaximum(CompileContext context, Instance value) =>
        Create(context, "exclusiveMaximum", value, upper: true, exclusive: true);

    public static SchemaKeyword? ExclusiveMinimum(CompileContext context, Instance value) =>
        Create(context, "exclusiveMinimum", value, upper: false, exclusive: true);

    public override bool Evaluate(Site site)
    {
        if (site.Instance.Kind != InstanceKind.Number)
        {
            return true;
        }

        int? order = NumberSupport.Compare(site.Instance.Number, _limit);
        if (order is null)
        {
            return true;
        }

        bool violated = _upper
            ? (_exclusive ? order >= 0 : order > 0)
            : (_exclusive ? order <= 0 : order < 0);
        return !violated || site.Fail(this, new SchemaErrorDetail { Limit = _text, Exclusive = _exclusive });
    }

    private static SchemaKeyword? Create(CompileContext context, string name, Instance value, bool upper, bool exclusive)
    {
        if (value.Kind != InstanceKind.Number)
        {
            throw context.Error(name, "must be a number");
        }

        return new NumericBoundKeyword(name, value.Number, upper, exclusive);
    }

    private static bool DraftFourExclusive(CompileContext context, string keyword)
    {
        if (context.Dialect != SchemaDialect.Draft4 || !context.Schema.TryGetMember(keyword, out Instance? flag))
        {
            return false;
        }

        if (flag.Kind != InstanceKind.Boolean)
        {
            throw context.Error(keyword, "must be a boolean in draft-04");
        }

        return flag.Boolean;
    }
}

/// <summary>
/// <c>minLength</c>, <c>maxLength</c> (code points), <c>minItems</c>, <c>maxItems</c>, <c>minProperties</c>, <c>maxProperties</c>. A bound
/// that is above every possible count is clamped.
/// </summary>
internal sealed class SizeKeyword : SchemaKeyword
{
    private readonly SizeSubject _subject;
    private readonly bool _upper;
    private readonly long _limit;
    private readonly string _text;

    private SizeKeyword(string name, SizeSubject subject, bool upper, long limit, string text) : base(name)
    {
        _subject = subject;
        _upper = upper;
        _limit = limit;
        _text = text;
    }

    public static SchemaKeyword MaxLength(CompileContext context, Instance value) => Create(context, "maxLength", value, SizeSubject.Characters, true);

    public static SchemaKeyword MinLength(CompileContext context, Instance value) => Create(context, "minLength", value, SizeSubject.Characters, false);

    public static SchemaKeyword MaxItems(CompileContext context, Instance value) => Create(context, "maxItems", value, SizeSubject.Items, true);

    public static SchemaKeyword MinItems(CompileContext context, Instance value) => Create(context, "minItems", value, SizeSubject.Items, false);

    public static SchemaKeyword MaxProperties(CompileContext context, Instance value) => Create(context, "maxProperties", value, SizeSubject.Properties, true);

    public static SchemaKeyword MinProperties(CompileContext context, Instance value) => Create(context, "minProperties", value, SizeSubject.Properties, false);

    public override bool Evaluate(Site site)
    {
        if (!Applies(site.Instance))
        {
            return true;
        }

        long size = _subject switch
        {
            SizeSubject.Characters => NumberSupport.CodePointCount(site.Instance.String!),
            SizeSubject.Items => site.Instance.Items.Count,
            _ => site.Instance.Keys.Count(),
        };
        bool ok = _upper ? size <= _limit : size >= _limit;
        return ok || site.Fail(this, new SchemaErrorDetail { Limit = _text });
    }

    private bool Applies(Instance value) => _subject switch
    {
        SizeSubject.Characters => value.Kind == InstanceKind.String,
        SizeSubject.Items => value.Kind == InstanceKind.Array,
        _ => value.Kind == InstanceKind.Object,
    };

    private static SchemaKeyword Create(CompileContext context, string name, Instance value, SizeSubject subject, bool upper)
    {
        long limit = NumberSupport.NonNegativeInteger(context, name, value);
        return new SizeKeyword(name, subject, upper, limit, value.Number.ToString());
    }

    private enum SizeSubject
    {
        Characters,
        Items,
        Properties,
    }
}

/// <summary><c>pattern</c>: a string must match the regular expression somewhere (a search, not an anchored match).</summary>
internal sealed class PatternKeyword : SchemaKeyword
{
    private readonly EcmaRegex _regex;
    private readonly string _pattern;

    private PatternKeyword(EcmaRegex regex, string pattern) : base("pattern")
    {
        _regex = regex;
        _pattern = pattern;
    }

    public static SchemaKeyword? Compile(CompileContext context, Instance value)
    {
        if (value.Kind != InstanceKind.String)
        {
            throw context.Error("pattern", "must be a string");
        }

        try
        {
            return new PatternKeyword(EcmaRegex.Create(value.String!), value.String!);
        }
        catch (EcmaRegexException ex)
        {
            throw context.Error("pattern", $"is not a valid regular expression: {ex.Message}");
        }
        catch (EcmaUntranslatableException ex)
        {
            // The keyword is skipped: the schema is still usable, and the warning says why this check is missing.
            context.Warn("pattern", $"cannot be translated to .NET ({ex.Message}), so the keyword is skipped");
            return null;
        }
    }

    public override bool Evaluate(Site site)
    {
        if (site.Instance.Kind != InstanceKind.String)
        {
            return true;
        }

        return _regex.IsMatch(site.Instance.String!) || site.Fail(this, new SchemaErrorDetail { Limit = _pattern });
    }
}

/// <summary><c>uniqueItems</c>: no two items are JSON-equal. A <c>false</c> has no effect and is not compiled.</summary>
internal sealed class UniqueItemsKeyword : SchemaKeyword
{
    private UniqueItemsKeyword() : base("uniqueItems")
    {
    }

    public static SchemaKeyword? Compile(CompileContext context, Instance value)
    {
        if (value.Kind != InstanceKind.Boolean)
        {
            throw context.Error("uniqueItems", "must be a boolean");
        }

        return value.Boolean ? new UniqueItemsKeyword() : null;
    }

    public override bool Evaluate(Site site)
    {
        if (site.Instance.Kind != InstanceKind.Array)
        {
            return true;
        }

        IReadOnlyList<Instance> items = site.Instance.Items;
        for (int first = 0; first < items.Count; first++)
        {
            for (int second = first + 1; second < items.Count; second++)
            {
                if (Instance.JsonEquals(items[first], items[second]))
                {
                    return site.Fail(this, new SchemaErrorDetail
                    {
                        Names = [first.ToString(System.Globalization.CultureInfo.InvariantCulture), second.ToString(System.Globalization.CultureInfo.InvariantCulture)],
                    });
                }
            }
        }

        return true;
    }
}

/// <summary><c>required</c>: each listed name must be a property of the instance. Missing names are reported together.</summary>
internal sealed class RequiredKeyword : SchemaKeyword
{
    private readonly string[] _names;

    private RequiredKeyword(string[] names) : base("required")
    {
        _names = names;
    }

    public static SchemaKeyword Compile(CompileContext context, Instance value)
    {
        if (value.Kind != InstanceKind.Array)
        {
            throw context.Error("required", "must be an array of property names");
        }

        var names = new List<string>();
        foreach (Instance item in value.Items)
        {
            if (item.Kind != InstanceKind.String)
            {
                throw context.Error("required", "must list property names as strings");
            }

            names.Add(item.String!);
        }

        return new RequiredKeyword(names.ToArray());
    }

    public override bool Evaluate(Site site)
    {
        if (site.Instance.Kind != InstanceKind.Object)
        {
            return true;
        }

        var missing = _names.Where(name => !site.Instance.TryGetMember(name, out _)).ToList();
        return missing.Count == 0 || site.Fail(this, new SchemaErrorDetail { Names = missing });
    }
}
