using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Schema;

namespace Cfgedit.Core.Schema;

/// <summary>
/// The <see cref="SchemaHelp"/> of XSD declarations: the documentation, the type, the enumerations, the default or fixed value and the constraint
/// texts. The texts follow <see cref="HelpBuilder"/>: <c>1–65535</c>, <c>≥ 0</c>, <c>pattern …</c>, <c>3–20 characters</c>, <c>exactly N
/// characters</c>. The values are as the schema writes them (XML text, not JSON).
/// </summary>
/// <remarks>
/// <para>
/// Documentation: the declaration's own <c>xs:documentation</c>, else its type's. Of several, the first with English or no <c>xml:lang</c> wins,
/// else the first; the text of the markup is taken with its whitespace collapsed to single spaces.
/// </para>
/// <para>
/// Types: the name of a named type (built-in types as <c>xs:int</c>); an anonymous simple type takes the name of its base, so an anonymous
/// restriction of <c>xs:int</c> is <c>xs:int</c>. An anonymous complex type has no name.
/// </para>
/// <para>
/// Facets are those of the restriction chain, stopping at the built-in types (their implicit ranges are not listed). For a bound or a length the
/// nearest restriction wins; patterns of every restriction in the chain are listed (they all apply); the enumerations are those of the nearest
/// restriction that has any, with each facet's own documentation as the description.
/// </para>
/// </remarks>
internal static class XsdHelp
{
    /// <summary>The namespace of XML Schema, whose types are built in.</summary>
    public const string XsdNamespace = "http://www.w3.org/2001/XMLSchema";

    private static readonly Regex Spaces = new(@"\s+", RegexOptions.CultureInvariant);

    // The walk up a restriction chain stops here; a cycle in a schema that compiled is not possible, the bound only keeps a bad one finite.
    private const int MaxChain = 64;

    /// <summary>The help of an element declaration.</summary>
    /// <param name="declaration">The declaration.</param>
    /// <param name="position">The particle that gives the occurrence constraints at the position, or null when the position is not known.</param>
    /// <param name="required">True when the position requires the element.</param>
    public static SchemaHelp ForElement(XmlSchemaElement declaration, XmlSchemaParticle? position, bool required)
    {
        var constraints = new List<string>();
        if (position is not null)
        {
            Occurs(position, constraints);
        }

        XmlSchemaType? type = declaration.ElementSchemaType;
        (IReadOnlyList<AllowedValue> allowed, IReadOnlyList<string> facets) = Facets(type);
        constraints.AddRange(facets);
        if (!string.IsNullOrEmpty(declaration.FixedValue))
        {
            constraints.Add("fixed");
        }

        return new SchemaHelp
        {
            Title = NameOf(declaration.QualifiedName),
            Description = Documented(declaration) ?? Documented(type),
            Types = TypeNames(type),
            Allowed = allowed,
            Default = DefaultOf(declaration.DefaultValue, declaration.FixedValue),
            Constraints = constraints,
            Required = required,
            SchemaUri = SourceOf(declaration),
        };
    }

    /// <summary>The help of an attribute declaration.</summary>
    /// <param name="declaration">The declaration.</param>
    /// <param name="required">True when the attribute's use is required.</param>
    public static SchemaHelp ForAttribute(XmlSchemaAttribute declaration, bool required)
    {
        XmlSchemaSimpleType? type = declaration.AttributeSchemaType as XmlSchemaSimpleType;
        (IReadOnlyList<AllowedValue> allowed, IReadOnlyList<string> facets) = Facets(type);
        var constraints = new List<string>(facets);
        if (!string.IsNullOrEmpty(declaration.FixedValue))
        {
            constraints.Add("fixed");
        }

        return new SchemaHelp
        {
            Title = NameOf(declaration.QualifiedName),
            Description = Documented(declaration) ?? Documented(type),
            Types = TypeNames(type),
            Allowed = allowed,
            Default = DefaultOf(declaration.DefaultValue, declaration.FixedValue),
            Constraints = constraints,
            Required = required,
            SchemaUri = SourceOf(declaration),
        };
    }

    /// <summary>The help of an <c>xs:any</c> particle: its documentation and its occurrence constraints.</summary>
    /// <param name="any">The particle.</param>
    public static SchemaHelp ForWildcard(XmlSchemaAny any)
    {
        var constraints = new List<string>();
        Occurs(any, constraints);
        return new SchemaHelp
        {
            Description = Documented(any),
            Constraints = constraints,
            SchemaUri = SourceOf(any),
        };
    }

    /// <summary>The values an enumeration of a type allows, as the schema writes them; empty when the type has none.</summary>
    /// <param name="type">The type.</param>
    public static IReadOnlyList<string> EnumerationValues(XmlSchemaType? type) =>
        Facets(type).Allowed.Select(item => item.Json).ToList();

    /// <summary>The default value, else the fixed value, of a declaration; null when it has neither (an empty one counts as none).</summary>
    public static string? DefaultOf(string? defaultValue, string? fixedValue)
    {
        if (!string.IsNullOrEmpty(defaultValue))
        {
            return defaultValue;
        }

        return string.IsNullOrEmpty(fixedValue) ? null : fixedValue;
    }

    /// <summary>The text of the documentation of an annotated object, whitespace collapsed; null when there is none.</summary>
    /// <param name="annotated">The object, possibly null.</param>
    public static string? Documented(XmlSchemaAnnotated? annotated)
    {
        if (annotated?.Annotation is not { } annotation)
        {
            return null;
        }

        string? fallback = null;
        foreach (XmlSchemaObject item in annotation.Items)
        {
            if (item is not XmlSchemaDocumentation documentation || documentation.Markup is not { } markup)
            {
                continue;
            }

            string text = Spaces.Replace(string.Concat(markup.Select(node => node?.InnerText ?? string.Empty)), " ").Trim();
            if (text.Length == 0)
            {
                continue;
            }

            if (string.IsNullOrEmpty(documentation.Language) || documentation.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            {
                return text;
            }

            fallback ??= text;
        }

        return fallback;
    }

    /// <summary>The name of a type: the local name, built-in types as <c>xs:name</c>. An anonymous simple type takes its base's; otherwise none.</summary>
    /// <param name="type">The type, possibly null.</param>
    public static IReadOnlyList<string> TypeNames(XmlSchemaType? type)
    {
        XmlSchemaType? current = type;
        for (int depth = 0; current is not null && depth < MaxChain; depth++)
        {
            if (!current.QualifiedName.IsEmpty)
            {
                return [current.QualifiedName.Namespace == XsdNamespace ? "xs:" + current.QualifiedName.Name : current.QualifiedName.Name];
            }

            if (current is not XmlSchemaSimpleType simple)
            {
                return [];
            }

            current = simple.BaseXmlSchemaType;
        }

        return [];
    }

    /// <summary>
    /// The occurrence constraint of a particle: <c>occurs min–max</c>, with <c>unbounded</c> for no maximum. Nothing for exactly one (1–1), which
    /// is the default.
    /// </summary>
    /// <param name="particle">The particle.</param>
    /// <param name="constraints">The list the text is added to.</param>
    public static void Occurs(XmlSchemaParticle particle, List<string> constraints)
    {
        if (particle.MinOccurs == 1 && particle.MaxOccurs == 1)
        {
            return;
        }

        string min = particle.MinOccurs.ToString(CultureInfo.InvariantCulture);
        string max = particle.MaxOccurs == decimal.MaxValue ? "unbounded" : particle.MaxOccurs.ToString(CultureInfo.InvariantCulture);
        constraints.Add($"occurs {min}–{max}");
    }

    // The enumerations (of the nearest restriction that has any) and the constraint texts of the restriction chain.
    private static (IReadOnlyList<AllowedValue> Allowed, IReadOnlyList<string> Constraints) Facets(XmlSchemaType? type)
    {
        IReadOnlyList<AllowedValue> allowed = [];
        bool enumerationFound = false;
        string? minInclusive = null;
        string? minExclusive = null;
        string? maxInclusive = null;
        string? maxExclusive = null;
        string? length = null;
        string? minLength = null;
        string? maxLength = null;
        string? totalDigits = null;
        string? fractionDigits = null;
        var patterns = new List<string>();
        foreach (XmlSchemaSimpleType chainType in SimpleChain(type))
        {
            if (chainType.Content is not XmlSchemaSimpleTypeRestriction restriction)
            {
                continue;
            }

            if (!enumerationFound && restriction.Facets.OfType<XmlSchemaEnumerationFacet>().Any())
            {
                enumerationFound = true;
                allowed = restriction.Facets
                    .OfType<XmlSchemaEnumerationFacet>()
                    .Select(facet => new AllowedValue(facet.Value ?? string.Empty, Documented(facet)))
                    .ToList();
            }

            foreach (XmlSchemaFacet facet in restriction.Facets)
            {
                switch (facet)
                {
                    case XmlSchemaMinInclusiveFacet:
                        minInclusive ??= facet.Value;
                        break;
                    case XmlSchemaMinExclusiveFacet:
                        minExclusive ??= facet.Value;
                        break;
                    case XmlSchemaMaxInclusiveFacet:
                        maxInclusive ??= facet.Value;
                        break;
                    case XmlSchemaMaxExclusiveFacet:
                        maxExclusive ??= facet.Value;
                        break;
                    case XmlSchemaLengthFacet:
                        length ??= facet.Value;
                        break;
                    case XmlSchemaMinLengthFacet:
                        minLength ??= facet.Value;
                        break;
                    case XmlSchemaMaxLengthFacet:
                        maxLength ??= facet.Value;
                        break;
                    case XmlSchemaTotalDigitsFacet:
                        totalDigits ??= facet.Value;
                        break;
                    case XmlSchemaFractionDigitsFacet:
                        fractionDigits ??= facet.Value;
                        break;
                    case XmlSchemaPatternFacet when facet.Value is { } pattern && !patterns.Contains(pattern):
                        patterns.Add(pattern);
                        break;
                }
            }
        }

        var constraints = new List<string>();
        AddBounds(constraints, minInclusive, minExclusive, maxInclusive, maxExclusive);
        AddLength(constraints, length, minLength, maxLength);
        if (totalDigits is not null)
        {
            constraints.Add($"at most {totalDigits} {Noun(totalDigits, "digit", "digits")}");
        }

        if (fractionDigits is not null)
        {
            constraints.Add($"at most {fractionDigits} decimal {Noun(fractionDigits, "place", "places")}");
        }

        constraints.AddRange(patterns.Select(pattern => "pattern " + pattern));
        return (allowed, constraints);
    }

    // Both bounds inclusive read as one range (1–65535); otherwise each bound on its own (≥ 1, < 10). The inclusive bound wins over the exclusive one.
    private static void AddBounds(List<string> constraints, string? minInclusive, string? minExclusive, string? maxInclusive, string? maxExclusive)
    {
        string? lower = minInclusive ?? minExclusive;
        bool lowerExclusive = minInclusive is null && minExclusive is not null;
        string? upper = maxInclusive ?? maxExclusive;
        bool upperExclusive = maxInclusive is null && maxExclusive is not null;
        if (lower is not null && upper is not null && !lowerExclusive && !upperExclusive)
        {
            constraints.Add($"{lower}–{upper}");
            return;
        }

        if (lower is not null)
        {
            constraints.Add((lowerExclusive ? "> " : "≥ ") + lower);
        }

        if (upper is not null)
        {
            constraints.Add((upperExclusive ? "< " : "≤ ") + upper);
        }
    }

    // exactly N characters; 3–20 characters; at least N characters; at most N characters.
    private static void AddLength(List<string> constraints, string? length, string? minLength, string? maxLength)
    {
        if (length is not null)
        {
            constraints.Add($"exactly {length} {Noun(length, "character", "characters")}");
            return;
        }

        if (minLength is not null && maxLength is not null)
        {
            if (minLength == maxLength)
            {
                constraints.Add($"exactly {minLength} {Noun(minLength, "character", "characters")}");
            }
            else
            {
                constraints.Add($"{minLength}–{maxLength} characters");
            }

            return;
        }

        if (minLength is not null)
        {
            constraints.Add($"at least {minLength} {Noun(minLength, "character", "characters")}");
        }
        else if (maxLength is not null)
        {
            constraints.Add($"at most {maxLength} {Noun(maxLength, "character", "characters")}");
        }
    }

    private static string Noun(string count, string singular, string plural) => count == "1" ? singular : plural;

    // The simple types of a type's restriction chain, from the type up to (not including) a built-in type.
    private static List<XmlSchemaSimpleType> SimpleChain(XmlSchemaType? type)
    {
        var chain = new List<XmlSchemaSimpleType>();
        XmlSchemaType? current = type;
        for (int depth = 0; depth < MaxChain && current is XmlSchemaSimpleType simple && !IsBuiltIn(simple); depth++)
        {
            chain.Add(simple);
            current = simple.BaseXmlSchemaType;
        }

        return chain;
    }

    private static bool IsBuiltIn(XmlSchemaType type) => type.QualifiedName.Namespace == XsdNamespace && !type.QualifiedName.IsEmpty;

    private static string? NameOf(System.Xml.XmlQualifiedName name) => name.IsEmpty ? null : name.Name;

    private static string? SourceOf(XmlSchemaObject item) => string.IsNullOrEmpty(item.SourceUri) ? null : item.SourceUri;
}
