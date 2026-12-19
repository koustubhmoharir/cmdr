namespace Dbx.Core.Language;

/// <summary>The SQL dialects whose language the editor knows: their vocabularies (<see cref="SqlVocabulary"/>) and lexical rules (<see cref="SqlScanner"/>).</summary>
public enum SqlDialectKind
{
    /// <summary>Microsoft SQL Server (T-SQL).</summary>
    SqlServer,

    /// <summary>PostgreSQL.</summary>
    PostgreSql,

    /// <summary>Oracle Database.</summary>
    Oracle,
}
