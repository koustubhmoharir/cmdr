namespace Dbx.Core.Templates;

/// <summary>
/// The Microsoft SQL Server dialect: <c>[identifiers]</c>, <c>N'text'</c> values, named
/// <c>@parameters</c> and LIKE patterns that also escape <c>[</c> and <c>]</c>.
/// </summary>
public sealed class SqlServerDialect : ISqlDialect
{
    /// <summary>The shared instance. The dialect holds no state.</summary>
    public static readonly SqlServerDialect Instance = new();

    private SqlServerDialect()
    {
    }

    /// <inheritdoc />
    public string Name => "SQL Server";

    /// <inheritdoc />
    public ParameterStyle ParameterStyle => ParameterStyle.Named;

    /// <inheritdoc />
    /// <remarks>Each <c>]</c> in the name is doubled, the only character that can end the brackets.</remarks>
    public string QuoteIdentifier(string identifier)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        return "[" + identifier.Replace("]", "]]") + "]";
    }

    /// <inheritdoc />
    /// <remarks>The text is written as a national string (<c>N'…'</c>) so that non-ASCII text is kept.</remarks>
    public string QuoteValue(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return "N'" + value.Replace("'", "''") + "'";
    }

    /// <inheritdoc />
    /// <remarks>
    /// <c>now</c> is the UTC time, and <c>true</c> and <c>false</c> are the bits <c>1</c> and <c>0</c>,
    /// because SQL Server has no boolean literal in a WHERE clause.
    /// </remarks>
    public string MapKeyword(string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        if (string.Equals(keyword, "now", StringComparison.OrdinalIgnoreCase))
        {
            return "SYSUTCDATETIME()";
        }

        return keyword.ToLowerInvariant() switch
        {
            "true" => "1",
            "false" => "0",
            _ => keyword,
        };
    }

    /// <inheritdoc />
    public string MakeParameter(string name, int index)
    {
        ArgumentNullException.ThrowIfNull(name);
        return "@" + name;
    }

    /// <inheritdoc />
    /// <remarks>The escape character is the backslash; <c>%</c>, <c>_</c>, <c>[</c> and <c>]</c> are escaped.</remarks>
    public string MakeLikePattern(string value, LikePattern pattern, bool quotesAndEscapeChar)
    {
        ArgumentNullException.ThrowIfNull(value);
        return LikeEscaping.Build(
            value,
            pattern,
            quotesAndEscapeChar,
            quotePrefix: "N'",
            escapeClause: "' escape '\\'",
            escapeChars: "\\%_[]");
    }
}
