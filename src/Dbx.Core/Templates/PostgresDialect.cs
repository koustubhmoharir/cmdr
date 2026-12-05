namespace Dbx.Core.Templates;

/// <summary>
/// The PostgreSQL dialect: <c>"identifiers"</c>, <c>'text'</c> values, positional <c>$1</c>,
/// <c>$2</c> parameters and LIKE patterns that escape <c>%</c> and <c>_</c>.
/// </summary>
public sealed class PostgresDialect : ISqlDialect
{
    /// <summary>The shared instance. The dialect holds no state.</summary>
    public static readonly PostgresDialect Instance = new();

    private PostgresDialect()
    {
    }

    /// <inheritdoc />
    public string Name => "PostgreSQL";

    /// <inheritdoc />
    public ParameterStyle ParameterStyle => ParameterStyle.Positional;

    /// <inheritdoc />
    /// <remarks>Each double quote in the name is doubled, the only character that can end the quoting.</remarks>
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
    /// <remarks><c>now</c> is the current UTC time as a timestamp. <c>true</c> and <c>false</c> are kept as written.</remarks>
    public string MapKeyword(string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        if (string.Equals(keyword, "now", StringComparison.OrdinalIgnoreCase))
        {
            return "(statement_timestamp() AT TIME ZONE 'UTC')";
        }

        return keyword;
    }

    /// <inheritdoc />
    /// <remarks>Parameters are numbered from <c>$1</c>; the index is zero-based.</remarks>
    public string MakeParameter(string name, int index)
    {
        ArgumentNullException.ThrowIfNull(name);
        return "$" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <inheritdoc />
    /// <remarks>The escape character is the backslash; <c>%</c> and <c>_</c> are escaped.</remarks>
    public string MakeLikePattern(string value, LikePattern pattern, bool quotesAndEscapeChar)
    {
        ArgumentNullException.ThrowIfNull(value);
        return LikeEscaping.Build(
            value,
            pattern,
            quotesAndEscapeChar,
            quotePrefix: "'",
            escapeClause: "' escape '\\'",
            escapeChars: "\\%_");
    }
}
