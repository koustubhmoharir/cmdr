using System.Globalization;
using System.Text;
using Cfgedit.Core.Model;

namespace Cfgedit.Core.Schema;

/// <summary>
/// The plain English text of a <see cref="SchemaError"/>. The text names the value and the limit, not the location: the detail line
/// shows the location. Values are JSON (a string is quoted and cut after 40 grapheme clusters with an ellipsis, a container is
/// <c>an object</c> or <c>an array</c>), except a number's own value, which is its source text when that is plain JSON, and the
/// limits, which are <see cref="JsonNumber.ToString"/> text. Lists join with <c>", "</c>; two type names join with <c>" or "</c>.
/// A keyword that has no message for its detail (an unexpected shape) reads <c>fails &lt;keyword&gt;</c>.
/// </summary>
public static class SchemaMessages
{
    private const int MaxValueGraphemes = 40;
    private const int MaxListedValues = 8;
    private const char Ellipsis = '…';

    /// <summary>
    /// The message of an error: its <see cref="SchemaError.CustomMessage"/> when it has one, else the generated text. Never throws.
    /// </summary>
    public static string Text(SchemaError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.CustomMessage ?? Generated(error);
    }

    /// <summary>The message for a property name that <c>additionalProperties</c> or <c>unevaluatedProperties</c> disallows.</summary>
    internal static string PropertyNotAllowed(string name) => "property " + name + " is not allowed";

    /// <summary>The generated text of an error, ignoring its custom message.</summary>
    internal static string Generated(SchemaError error)
    {
        string? text = error.Keyword switch
        {
            "type" => TypeText(error),
            "enum" => EnumText(error),
            "const" => ConstText(error),
            "required" => RequiredText(error),
            "additionalProperties" or "unevaluatedProperties" => NotAllowedText(error),
            "minimum" => BoundText(error, minimum: true),
            "maximum" => BoundText(error, minimum: false),
            "exclusiveMinimum" => ExclusiveText(error, above: true),
            "exclusiveMaximum" => ExclusiveText(error, above: false),
            "minLength" => LengthText(error, minimum: true),
            "maxLength" => LengthText(error, minimum: false),
            "minItems" => CountText(error, "item", "items", minimum: true),
            "maxItems" => CountText(error, "item", "items", minimum: false),
            "minProperties" => CountText(error, "property", "properties", minimum: true),
            "maxProperties" => CountText(error, "property", "properties", minimum: false),
            "pattern" => PatternMessage(error),
            "format" => FormatText(error),
            "multipleOf" => MultipleOfText(error),
            "additionalItems" => AdditionalItemsText(error),
            "false" => "no value is allowed here",
            "uniqueItems" => UniqueText(error),
            "dependencies" or "dependentRequired" => DependentText(error),
            "contains" => "no item matches the contains schema",
            "minContains" => ContainsCountText(error, minimum: true),
            "maxContains" => ContainsCountText(error, minimum: false),
            "not" => "must not match the schema at " + error.KeywordLocation,
            "anyOf" => BranchesNoneText(error),
            "oneOf" => OneOfText(error),
            "deprecated" or "deprecationMessage" => DeprecatedText(error),
            _ => null,
        };

        return text ?? "fails " + error.Keyword;
    }

    // ----- Keyword texts. Each returns null when its detail or value does not have the shape the keyword promises. -----

    private static string? TypeText(SchemaError error)
    {
        IReadOnlyList<string> names = error.Detail.Names;
        return names.Count == 0 ? null : "expected " + TypeNames(names) + ", found " + Found(error.Instance);
    }

    private static string? EnumText(SchemaError error)
    {
        IReadOnlyList<Instance> allowed = error.Detail.Allowed;
        if (allowed.Count == 0)
        {
            return "no value is allowed here";
        }

        var listed = allowed.Take(MaxListedValues).Select(AllowedText).ToList();
        string list = string.Join(", ", listed);
        if (allowed.Count > MaxListedValues)
        {
            list += ", " + Ellipsis + " (" + (allowed.Count - MaxListedValues).ToString(CultureInfo.InvariantCulture) + " more)";
        }

        string suggestion = "";
        if (error.Instance.Kind == InstanceKind.String && Suggest(error.Instance.String!, allowed) is { } closest)
        {
            suggestion = "; did you mean " + closest + "?";
        }

        return Value(error.Instance) + " is not one of " + list + suggestion;
    }

    private static string? ConstText(SchemaError error) =>
        error.Detail.Allowed.Count == 0 ? null : "must be " + Value(error.Detail.Allowed[0]);

    private static string? RequiredText(SchemaError error)
    {
        IReadOnlyList<string> names = error.Detail.Names;
        return names.Count switch
        {
            0 => null,
            1 => "missing required property " + names[0],
            _ => "missing required properties " + string.Join(", ", names),
        };
    }

    private static string? NotAllowedText(SchemaError error)
    {
        IReadOnlyList<string> names = error.Detail.Names;
        return names.Count switch
        {
            0 => null,
            1 => PropertyNotAllowed(names[0]),
            _ => "properties " + string.Join(", ", names) + " are not allowed",
        };
    }

    // minimum and maximum. The draft-04 boolean exclusive forms share these keywords, so the detail's Exclusive flag picks the wording.
    private static string? BoundText(SchemaError error, bool minimum)
    {
        if (error.Detail.Limit is not { } limit || error.Instance.Kind != InstanceKind.Number)
        {
            return null;
        }

        if (minimum)
        {
            return error.Detail.Exclusive
                ? Value(error.Instance) + " must be above " + limit
                : Value(error.Instance) + " is below the minimum " + limit;
        }

        return error.Detail.Exclusive
            ? Value(error.Instance) + " must be below " + limit
            : Value(error.Instance) + " is above the maximum " + limit;
    }

    private static string? ExclusiveText(SchemaError error, bool above)
    {
        if (error.Detail.Limit is not { } limit || error.Instance.Kind != InstanceKind.Number)
        {
            return null;
        }

        return Value(error.Instance) + (above ? " must be above " : " must be below ") + limit;
    }

    private static string? LengthText(SchemaError error, bool minimum)
    {
        if (error.Detail.Limit is not { } limit || error.Instance.Kind != InstanceKind.String)
        {
            return null;
        }

        string unit = limit == "1" ? "character" : "characters";
        return Value(error.Instance) + (minimum ? " is shorter than " : " is longer than ") + limit + " " + unit;
    }

    private static string? CountText(SchemaError error, string singular, string plural, bool minimum)
    {
        if (error.Detail.Limit is not { } limit)
        {
            return null;
        }

        int count = error.Instance.Kind switch
        {
            InstanceKind.Array => error.Instance.Items.Count,
            InstanceKind.Object => error.Instance.Keys.Count(),
            _ => -1,
        };
        if (count < 0)
        {
            return null;
        }

        string noun = count == 1 ? singular : plural;
        string has = "has " + count.ToString(CultureInfo.InvariantCulture) + " " + noun;
        return minimum
            ? has + ", fewer than the minimum " + limit
            : has + ", more than the maximum " + limit;
    }

    private static string? PatternMessage(SchemaError error) =>
        error.Detail.Limit is { } pattern ? Value(error.Instance) + " does not match the pattern " + PatternText.Readable(pattern) : null;

    private static string? FormatText(SchemaError error) =>
        error.Detail.Format is { } format ? Value(error.Instance) + " is not a valid " + FormatName(format) : null;

    private static string? MultipleOfText(SchemaError error)
    {
        if (error.Detail.Limit is not { } limit)
        {
            return null;
        }

        // A multipleOf that is too large to check is a warning; a failed check is an error.
        return error.Severity == SchemaSeverity.Warning
            ? Value(error.Instance) + " is too large to check against multipleOf " + limit
            : Value(error.Instance) + " is not a multiple of " + limit;
    }

    // additionalItems: false, with the tuple length of items as the limit.
    private static string? AdditionalItemsText(SchemaError error)
    {
        if (error.Detail.Limit is not { } limit || error.Instance.Kind != InstanceKind.Array)
        {
            return null;
        }

        int count = error.Instance.Items.Count;
        return "has " + count.ToString(CultureInfo.InvariantCulture) + (count == 1 ? " item" : " items")
            + ", more than the " + limit + " that items allows";
    }

    private static string? UniqueText(SchemaError error) =>
        error.Detail.Names.Count == 2 ? "items " + error.Detail.Names[0] + " and " + error.Detail.Names[1] + " are equal" : null;

    // dependencies and dependentRequired: the property that is present, and the names it requires.
    private static string? DependentText(SchemaError error)
    {
        IReadOnlyList<string> names = error.Detail.Names;
        return error.Detail.Trigger is not { } trigger || names.Count == 0
            ? null
            : "property " + trigger + " requires " + string.Join(", ", names);
    }

    // contains with minContains or maxContains: how many items matched, and the bound.
    private static string? ContainsCountText(SchemaError error, bool minimum)
    {
        if (error.Detail.Count is not { } count || error.Detail.Limit is not { } limit)
        {
            return null;
        }

        string noun = count == 1 ? "item" : "items";
        string has = "contains " + count.ToString(CultureInfo.InvariantCulture) + " matching " + noun;
        return minimum
            ? has + ", fewer than the minimum " + limit
            : has + ", more than the maximum " + limit;
    }

    private static string? BranchesNoneText(SchemaError error) =>
        error.Detail.Branches.Count == 0 ? null : "matches none of the " + error.Detail.Branches.Count.ToString(CultureInfo.InvariantCulture) + " schemas";

    private static string? OneOfText(SchemaError error)
    {
        if (error.Detail.ValidBranches.Count > 1)
        {
            // The titles name the branches when every matched branch has one; otherwise they are numbered from 1.
            IReadOnlyList<string?> titles = error.Detail.BranchTitles;
            var matched = error.Detail.ValidBranches
                .Select(index => index < titles.Count ? titles[index] : null)
                .ToList();
            IEnumerable<string> names = matched.All(title => title is not null)
                ? matched.Select(title => title!)
                : error.Detail.ValidBranches.Select(index => "branch " + (index + 1).ToString(CultureInfo.InvariantCulture));
            return "matches more than one of: " + string.Join(", ", names);
        }

        return BranchesNoneText(error);
    }

    private static string DeprecatedText(SchemaError error)
    {
        string? message = error.Detail.Message;
        return string.IsNullOrEmpty(message) ? "deprecated" : "deprecated: " + message;
    }

    // ----- Values -----

    /// <summary>A value as JSON, the way the message names it: a string quoted and cut, a number as written, a container by its kind.</summary>
    private static string Value(Instance value) => value.Kind switch
    {
        InstanceKind.Object => "an object",
        InstanceKind.Array => "an array",
        InstanceKind.String => Quoted(value.String!),
        InstanceKind.Number => NumberText(value),
        InstanceKind.Boolean => value.Boolean ? "true" : "false",
        _ => "null",
    };

    /// <summary>The type and value of an instance, for "found": <c>string "8080"</c>, <c>number 3</c>, <c>an object</c>, <c>null</c>.</summary>
    private static string Found(Instance value) => value.Kind switch
    {
        InstanceKind.Object => "an object",
        InstanceKind.Array => "an array",
        InstanceKind.String => "string " + Quoted(value.String!),
        InstanceKind.Number => "number " + NumberText(value),
        InstanceKind.Boolean => "boolean " + (value.Boolean ? "true" : "false"),
        _ => "null",
    };

    /// <summary>An allowed value of an enum: a string plain, without quotes (as the enum list shows it); anything else as <see cref="Value"/>.</summary>
    private static string AllowedText(Instance value) => value.Kind == InstanceKind.String ? Plain(value.String!) : Value(value);

    /// <summary>A number's text: its source text when that is plain JSON, else the exact value's text.</summary>
    private static string NumberText(Instance value)
    {
        string? text = value.NumberText;
        return text is not null && IsPlainJsonNumber(text) ? text : value.Number.ToString();
    }

    /// <summary>A string as JSON, cut after <see cref="MaxValueGraphemes"/> grapheme clusters with an ellipsis inside the quotes.</summary>
    private static string Quoted(string text)
    {
        (string kept, bool cut) = Cut(text);
        string json = InstanceWriter.ToJson(Instance.CreateString(kept));
        return cut ? json[..^1] + Ellipsis + "\"" : json;
    }

    private static string Plain(string text)
    {
        (string kept, bool cut) = Cut(text);
        return cut ? kept + Ellipsis : kept;
    }

    /// <summary>
    /// The first <see cref="MaxValueGraphemes"/> grapheme clusters of the text, and whether more follow. A cut never splits a surrogate
    /// pair or a combining sequence, since the boundaries are the text elements.
    /// </summary>
    private static (string Kept, bool Cut) Cut(string text)
    {
        int index = 0;
        int count = 0;
        while (index < text.Length && count < MaxValueGraphemes)
        {
            index += StringInfo.GetNextTextElementLength(text.AsSpan(index));
            count++;
        }

        return index >= text.Length ? (text, false) : (text[..index], true);
    }

    private static string TypeNames(IReadOnlyList<string> names) => names.Count switch
    {
        1 => names[0],
        2 => names[0] + " or " + names[1],
        _ => string.Join(", ", names),
    };

    private static string FormatName(string format) => format switch
    {
        "email" => "email address",
        "ipv4" => "IPv4 address",
        "ipv6" => "IPv6 address",
        "uri" => "URI",
        "uri-reference" => "URI reference",
        "uuid" => "UUID",
        "regex" => "regular expression",
        _ => format,
    };

    /// <summary>
    /// The string enum value at edit distance 2 or less that is strictly closest to the value. Null when none is that close or when two
    /// are equally close. Only strings are candidates; a repeated string counts once. Distances are over code points.
    /// </summary>
    internal static string? Suggest(string value, IReadOnlyList<Instance> allowed)
    {
        string? best = null;
        int bestDistance = int.MaxValue;
        int ties = 0;
        foreach (string candidate in allowed.Where(item => item.Kind == InstanceKind.String).Select(item => item.String!).Distinct(StringComparer.Ordinal))
        {
            int distance = Distance(value, candidate);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
                ties = 1;
            }
            else if (distance == bestDistance)
            {
                ties++;
            }
        }

        return bestDistance <= 2 && ties == 1 ? best : null;
    }

    // Levenshtein distance over code points, with a bound: a pair whose lengths differ by more than 2 is never within 2.
    private static int Distance(string a, string b)
    {
        int[] x = CodePoints(a);
        int[] y = CodePoints(b);
        if (Math.Abs(x.Length - y.Length) > 2)
        {
            return int.MaxValue;
        }

        var previous = new int[y.Length + 1];
        var current = new int[y.Length + 1];
        for (int column = 0; column <= y.Length; column++)
        {
            previous[column] = column;
        }

        for (int row = 1; row <= x.Length; row++)
        {
            current[0] = row;
            for (int column = 1; column <= y.Length; column++)
            {
                int cost = x[row - 1] == y[column - 1] ? 0 : 1;
                current[column] = Math.Min(Math.Min(previous[column] + 1, current[column - 1] + 1), previous[column - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[y.Length];
    }

    private static int[] CodePoints(string text)
    {
        var points = new List<int>(text.Length);
        foreach (Rune rune in text.EnumerateRunes())
        {
            points.Add(rune.Value);
        }

        return points.ToArray();
    }

    // The JSON number grammar: an optional minus, an integer part with no leading zero, an optional fraction and an optional exponent.
    private static bool IsPlainJsonNumber(string text)
    {
        int index = 0;
        if (index < text.Length && text[index] == '-')
        {
            index++;
        }

        if (index >= text.Length)
        {
            return false;
        }

        if (text[index] == '0')
        {
            index++;
        }
        else if (text[index] is >= '1' and <= '9')
        {
            index = SkipDigits(text, index);
        }
        else
        {
            return false;
        }

        if (index < text.Length && text[index] == '.')
        {
            int afterPoint = SkipDigits(text, index + 1);
            if (afterPoint == index + 1)
            {
                return false;
            }

            index = afterPoint;
        }

        if (index < text.Length && text[index] is 'e' or 'E')
        {
            index++;
            if (index < text.Length && text[index] is '+' or '-')
            {
                index++;
            }

            int afterExponent = SkipDigits(text, index);
            if (afterExponent == index)
            {
                return false;
            }

            index = afterExponent;
        }

        return index == text.Length;
    }

    private static int SkipDigits(string text, int index)
    {
        while (index < text.Length && text[index] is >= '0' and <= '9')
        {
            index++;
        }

        return index;
    }
}
