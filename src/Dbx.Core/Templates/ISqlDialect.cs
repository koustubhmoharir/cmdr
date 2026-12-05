using System.Text;

namespace Dbx.Core.Templates;

/// <summary>
/// The SQL syntax of one database product: how identifiers, text values, keywords, parameters
/// and LIKE patterns are written. The template processor is the same for every dialect; only
/// these rules differ.
/// </summary>
public interface ISqlDialect
{
    /// <summary>A display name for the dialect, for messages.</summary>
    string Name { get; }

    /// <summary>How parameters are marked in the SQL text and therefore how they are bound.</summary>
    ParameterStyle ParameterStyle { get; }

    /// <summary>
    /// Quotes an identifier (a schema, table, column or other name) so that it is taken literally.
    /// Quote characters inside the name are doubled, so no name can end the quoting early.
    /// </summary>
    /// <param name="identifier">The name to quote. Any characters are allowed.</param>
    /// <returns>The quoted name.</returns>
    string QuoteIdentifier(string identifier);

    /// <summary>
    /// Writes a text value as an SQL string literal. Single quotes are doubled; the text is
    /// otherwise kept as is.
    /// </summary>
    /// <param name="value">The text to write.</param>
    /// <returns>The literal, including its quotes.</returns>
    string QuoteValue(string value);

    /// <summary>
    /// Maps a keyword the templates can use (such as <c>now</c> or <c>true</c>) to this dialect's
    /// spelling. A keyword without a mapping is returned unchanged.
    /// </summary>
    /// <param name="keyword">The keyword as written in the template.</param>
    /// <returns>The text to put in the SQL.</returns>
    string MapKeyword(string keyword);

    /// <summary>
    /// The SQL text of a parameter reference.
    /// </summary>
    /// <param name="name">The SQL name of the parameter, used by named styles.</param>
    /// <param name="index">The zero-based position of the parameter, used by positional styles.</param>
    /// <returns>The parameter reference, such as <c>@name</c>, <c>:name</c> or <c>$1</c>.</returns>
    string MakeParameter(string name, int index);

    /// <summary>
    /// Writes a LIKE pattern for a value: the wildcard <c>%</c> marks are added, and the characters
    /// that LIKE treats specially are escaped with a backslash, so the value matches literally.
    /// </summary>
    /// <param name="value">The text to match.</param>
    /// <param name="pattern">Which sides get a <c>%</c>.</param>
    /// <param name="quotesAndEscapeChar">
    /// True when the result is SQL text for the template: it is quoted, single quotes are doubled
    /// and the <c>escape</c> clause is appended. False when the result is a bound parameter value:
    /// it is neither quoted nor given a clause, and single quotes are kept as they are.
    /// </param>
    /// <returns>The pattern, with quotes and the escape clause if requested.</returns>
    string MakeLikePattern(string value, LikePattern pattern, bool quotesAndEscapeChar);
}

/// <summary>
/// The LIKE escaping shared by the dialects. Each dialect supplies its quoting and the characters
/// its LIKE treats specially.
/// </summary>
internal static class LikeEscaping
{
    /// <summary>
    /// Builds a LIKE pattern from a value.
    /// </summary>
    /// <param name="value">The text to match.</param>
    /// <param name="pattern">Which sides get a <c>%</c>.</param>
    /// <param name="quotesAndEscapeChar">Whether to quote, double quotes and append the escape clause.</param>
    /// <param name="quotePrefix">The text written before the value when quoting (for example <c>N'</c>).</param>
    /// <param name="escapeClause">The text written after the value when quoting, closing the quote.</param>
    /// <param name="escapeChars">The characters that get a backslash in front of them.</param>
    /// <returns>The pattern.</returns>
    internal static string Build(
        string value,
        LikePattern pattern,
        bool quotesAndEscapeChar,
        string quotePrefix,
        string escapeClause,
        string escapeChars)
    {
        var b = new StringBuilder(value.Length + 4);
        if (quotesAndEscapeChar)
        {
            b.Append(quotePrefix);
        }

        if (pattern is LikePattern.Suffix or LikePattern.Contains)
        {
            b.Append('%');
        }

        foreach (char c in value)
        {
            if (escapeChars.IndexOf(c) >= 0)
            {
                b.Append('\\').Append(c);
                continue;
            }

            if (c == '\'' && quotesAndEscapeChar)
            {
                // Doubled inside the quoted literal. A bound value keeps it as it is. (The Go original drops it from a bound
                // value, which loses the apostrophe of 'O''Brien'; dbx deliberately does not copy that bug.)
                b.Append("''");
                continue;
            }

            b.Append(c);
        }

        if (pattern is LikePattern.Prefix or LikePattern.Contains)
        {
            b.Append('%');
        }

        if (quotesAndEscapeChar)
        {
            b.Append(escapeClause);
        }

        return b.ToString();
    }
}
