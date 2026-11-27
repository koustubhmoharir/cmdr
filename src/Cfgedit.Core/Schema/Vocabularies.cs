namespace Cfgedit.Core.Schema;

/// <summary>
/// The vocabularies of a dialect (2019-09 and later), as a set of flags. Draft-04 to draft-07 have no vocabularies: their
/// keyword tables are fully active, which is <see cref="All"/>.
/// </summary>
[Flags]
public enum Vocabularies : uint
{
    /// <summary>No vocabulary.</summary>
    None = 0,

    /// <summary>The core vocabulary: <c>$id</c>, <c>$ref</c>, <c>$defs</c> and the like. Always active.</summary>
    Core = 1 << 0,

    /// <summary>The applicator vocabulary: the keywords that apply subschemas.</summary>
    Applicator = 1 << 1,

    /// <summary>The unevaluated vocabulary (2020-12): <c>unevaluatedProperties</c> and <c>unevaluatedItems</c>. In 2019-09 those two sit in the applicator vocabulary.</summary>
    Unevaluated = 1 << 2,

    /// <summary>The validation vocabulary: the assertions on values.</summary>
    Validation = 1 << 3,

    /// <summary>The meta-data vocabulary: titles, descriptions, defaults and the like.</summary>
    MetaData = 1 << 4,

    /// <summary>The format vocabulary: <c>format</c>, as an annotation.</summary>
    Format = 1 << 5,

    /// <summary>The content vocabulary: <c>contentEncoding</c> and <c>contentMediaType</c>.</summary>
    Content = 1 << 6,

    /// <summary>
    /// The format-assertion vocabulary (2020-12): <c>format</c> fails the instance, where the format vocabulary only annotates it. It is not
    /// part of <see cref="All"/>, which is the built-in meta-schemas' set (their format is an annotation).
    /// </summary>
    FormatAssertion = 1 << 7,

    /// <summary>Every vocabulary. The active set of draft-04 to draft-07, and of the built-in 2019-09 and 2020-12 meta-schemas.</summary>
    All = Core | Applicator | Unevaluated | Validation | MetaData | Format | Content,
}

/// <summary>The vocabulary URIs that cfgedit recognises, per dialect.</summary>
internal static class VocabularyUris
{
    private const string Prefix2019 = "https://json-schema.org/draft/2019-09/vocab/";
    private const string Prefix2020 = "https://json-schema.org/draft/2020-12/vocab/";

    /// <summary>
    /// The flag of a vocabulary URI in the dialect's namespace. <c>format-annotation</c> is the format vocabulary, and <c>format-assertion</c>
    /// (2020-12 only) is <see cref="Vocabularies.FormatAssertion"/>. Both are known, so a schema that requires either is accepted.
    /// </summary>
    /// <returns>False when cfgedit does not know the vocabulary.</returns>
    public static bool TryGetFlag(SchemaDialect dialect, string uri, out Vocabularies flag)
    {
        string prefix = dialect == SchemaDialect.Draft201909 ? Prefix2019 : Prefix2020;
        if (!uri.StartsWith(prefix, StringComparison.Ordinal))
        {
            flag = Vocabularies.None;
            return false;
        }

        string name = uri[prefix.Length..];
        flag = name switch
        {
            "core" => Vocabularies.Core,
            "applicator" => Vocabularies.Applicator,
            "validation" => Vocabularies.Validation,
            "meta-data" => Vocabularies.MetaData,
            "format" => Vocabularies.Format,
            "content" => Vocabularies.Content,
            "unevaluated" when dialect == SchemaDialect.Draft202012 => Vocabularies.Unevaluated,
            "format-annotation" when dialect == SchemaDialect.Draft202012 => Vocabularies.Format,
            "format-assertion" when dialect == SchemaDialect.Draft202012 => Vocabularies.FormatAssertion,
            _ => Vocabularies.None,
        };
        return flag != Vocabularies.None;
    }
}
