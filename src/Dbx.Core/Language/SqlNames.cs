using Dbx.Core.Templates;

namespace Dbx.Core.Language;

/// <summary>
/// The spelling of a name in SQL text: a name that is a plain word stays as it is, and any other name is quoted with the dialect's
/// identifier quoting. The rule is shared by the completion (<see cref="SqlCompletion"/>) and the generated statements
/// (<see cref="Catalog.StatementScripts"/>).
/// </summary>
public static class SqlNames
{
    /// <summary>The SQL Server keywords, compared ignoring case, for quoting.</summary>
    private static readonly HashSet<string> SqlServerKeywordSet = new(SqlVocabulary.SqlServer.Keywords, StringComparer.OrdinalIgnoreCase);

    /// <summary>The PostgreSQL keywords, compared ignoring case, for quoting.</summary>
    private static readonly HashSet<string> PostgreSqlKeywordSet = new(SqlVocabulary.PostgreSql.Keywords, StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> OracleKeywordSet = new(
        SqlVocabulary.Oracle.Keywords.Concat(SqlVocabulary.Oracle.Types), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The text of a name in SQL. A name stays as it is when it is a plain word (a letter or underscore, then letters, digits or
    /// underscores), is not a keyword of the dialect and keeps its case when unquoted. Any other name is quoted with the
    /// dialect's identifier quoting. With no known dialect, a name is quoted only when it is not a plain word, in ANSI double quotes,
    /// and no keyword is checked.
    /// </summary>
    /// <param name="name">The unquoted name.</param>
    /// <param name="dialect">The dialect of the text; null for a provider without a known dialect.</param>
    /// <returns>The name as it is written in SQL.</returns>
    public static string Identifier(string name, SqlDialectKind? dialect)
    {
        ArgumentNullException.ThrowIfNull(name);
        bool plain = name.Length > 0
            && (char.IsLetter(name[0]) || name[0] == '_')
            && name.All(SqlScanner.IsWordChar);
        if (dialect is null)
        {
            // ANSI double quotes: the same text as PostgreSQL's quoting.
            return plain ? name : PostgresDialect.Instance.QuoteIdentifier(name);
        }

        if (dialect == SqlDialectKind.Oracle)
        {
            return plain && name[0] != '_' && !name.Any(char.IsLower) && !OracleKeywordSet.Contains(name)
                ? name
                : OracleDialect.Instance.QuoteIdentifier(name);
        }

        HashSet<string> keywords = dialect == SqlDialectKind.SqlServer ? SqlServerKeywordSet : PostgreSqlKeywordSet;
        bool upperOnPostgres = dialect == SqlDialectKind.PostgreSql && name.Any(char.IsUpper);
        if (plain && !keywords.Contains(name) && !upperOnPostgres)
        {
            return name;
        }

        ISqlDialect quoting = dialect == SqlDialectKind.SqlServer ? SqlServerDialect.Instance : PostgresDialect.Instance;
        return quoting.QuoteIdentifier(name);
    }
}
