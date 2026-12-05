namespace Dbx.Core.Templates;

/// <summary>
/// The Oracle dialect: <c>"identifiers"</c>, <c>'text'</c> values, named <c>:name</c> parameters and
/// LIKE patterns that escape <c>%</c> and <c>_</c>. Queries only; the template keywords have no mapping.
/// </summary>
public sealed class OracleDialect : ISqlDialect
{
    /// <summary>The shared instance. The dialect holds no state.</summary>
    public static readonly OracleDialect Instance = new();

    private OracleDialect()
    {
    }

    /// <inheritdoc />
    public string Name => "Oracle";

    /// <inheritdoc />
    public ParameterStyle ParameterStyle => ParameterStyle.Named;

    /// <inheritdoc />
    /// <remarks>Each double quote in the name is doubled. A quoted name is case-sensitive in Oracle.</remarks>
    public string QuoteIdentifier(string identifier)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        return "\"" + identifier.Replace("\"", "\"\"") + "\"";
    }

    /// <inheritdoc />
    public string QuoteValue(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return "'" + value.Replace("'", "''") + "'";
    }

    /// <inheritdoc />
    /// <remarks>Oracle has no keyword mappings here, so every keyword is returned unchanged.</remarks>
    public string MapKeyword(string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        return keyword;
    }

    /// <inheritdoc />
    public string MakeParameter(string name, int index)
    {
        ArgumentNullException.ThrowIfNull(name);
        return ":" + name;
    }

    /// <inheritdoc />
    /// <remarks>The escape clause is written with an upper-case <c>ESCAPE</c>, as Oracle documents it.</remarks>
    public string MakeLikePattern(string value, LikePattern pattern, bool quotesAndEscapeChar)
    {
        ArgumentNullException.ThrowIfNull(value);
        return LikeEscaping.Build(
            value,
            pattern,
            quotesAndEscapeChar,
            quotePrefix: "'",
            escapeClause: "' ESCAPE '\\'",
            escapeChars: "\\%_");
    }
}
