namespace Cfgedit.Core.Schema;

/// <summary>The JSON Schema dialects, each evaluated with its own keyword table.</summary>
public enum SchemaDialect
{
    /// <summary>JSON Schema draft-04.</summary>
    Draft4,

    /// <summary>JSON Schema draft-06.</summary>
    Draft6,

    /// <summary>JSON Schema draft-07.</summary>
    Draft7,

    /// <summary>JSON Schema 2019-09.</summary>
    Draft201909,

    /// <summary>JSON Schema 2020-12.</summary>
    Draft202012,
}

/// <summary>
/// The dialect and the active vocabularies of one schema resource. Draft-04 to draft-07 have every keyword of their table, which is
/// <see cref="Vocabularies.All"/>.
/// </summary>
internal readonly record struct SchemaContext(SchemaDialect Dialect, Vocabularies Vocabularies)
{
    /// <summary>The context of a dialect whose meta-schema is built in: every vocabulary of it.</summary>
    public static SchemaContext Of(SchemaDialect dialect) => new(dialect, Vocabularies.All);

    /// <summary>True for 2019-09 and 2020-12, whose resources may declare a <c>$schema</c> and vocabularies.</summary>
    public bool IsModern => Dialect is SchemaDialect.Draft201909 or SchemaDialect.Draft202012;
}

/// <summary>Maps <c>$schema</c> values to dialects.</summary>
internal static class SchemaDialects
{
    /// <summary>
    /// Recognises a built-in meta-schema URI, with or without its empty fragment. Any other value is not recognised.
    /// </summary>
    public static bool TryFromSchemaUri(string value, out SchemaDialect dialect)
    {
        string uri = value.EndsWith('#') ? value[..^1] : value;
        switch (uri)
        {
            case "http://json-schema.org/draft-04/schema":
                dialect = SchemaDialect.Draft4;
                return true;
            case "http://json-schema.org/draft-06/schema":
                dialect = SchemaDialect.Draft6;
                return true;
            case "http://json-schema.org/draft-07/schema":
                dialect = SchemaDialect.Draft7;
                return true;
            case "https://json-schema.org/draft/2019-09/schema":
                dialect = SchemaDialect.Draft201909;
                return true;
            case "https://json-schema.org/draft/2020-12/schema":
                dialect = SchemaDialect.Draft202012;
                return true;
            default:
                dialect = SchemaDialect.Draft7;
                return false;
        }
    }
}
