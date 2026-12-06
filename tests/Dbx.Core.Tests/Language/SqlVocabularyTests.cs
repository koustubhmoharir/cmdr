using Dbx.Core.Language;
using Dbx.Core.Templates;

namespace Dbx.Core.Tests.Language;

/// <summary>
/// The SQL vocabularies: the shape of the lists (lower case, sorted, distinct, disjoint, non-empty), the words that must stay out of the
/// lists, spot checks of each dialect, and the mapping from a dialect to its vocabulary.
/// </summary>
public sealed class SqlVocabularyTests
{
    /// <summary>The vocabularies under test.</summary>
    public static TheoryData<SqlVocabulary> Vocabularies => new()
    {
        SqlVocabulary.SqlServer,
        SqlVocabulary.PostgreSql,
    };

    /// <summary>The common column names that the lists must leave out.</summary>
    public static TheoryData<string> CommonColumnNames => new()
    {
        "name", "type", "value", "id", "status", "data", "description", "date", "time", "text",
    };

    [Theory]
    [MemberData(nameof(Vocabularies))]
    public void Every_list_is_non_empty(SqlVocabulary vocabulary)
    {
        Assert.NotEmpty(vocabulary.Keywords);
        Assert.NotEmpty(vocabulary.Functions);
        Assert.NotEmpty(vocabulary.Types);
    }

    [Theory]
    [MemberData(nameof(Vocabularies))]
    public void Every_list_is_lower_case_sorted_and_distinct(SqlVocabulary vocabulary)
    {
        foreach (IReadOnlyList<string> list in new[] { vocabulary.Keywords, vocabulary.Functions, vocabulary.Types })
        {
            Assert.All(list, word => Assert.Equal(word.ToLowerInvariant(), word));
            Assert.Equal(list.OrderBy(word => word, StringComparer.Ordinal).ToList(), list.ToList());
            Assert.Equal(list.Distinct(StringComparer.Ordinal).Count(), list.Count);
        }
    }

    [Theory]
    [MemberData(nameof(Vocabularies))]
    public void The_three_lists_are_disjoint(SqlVocabulary vocabulary)
    {
        var all = vocabulary.Keywords.Concat(vocabulary.Functions).Concat(vocabulary.Types).ToList();
        Assert.Equal(all.Count, all.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [MemberData(nameof(CommonColumnNames))]
    public void Common_column_names_are_in_no_list_of_either_dialect(string word)
    {
        foreach (SqlVocabulary vocabulary in new[] { SqlVocabulary.SqlServer, SqlVocabulary.PostgreSql })
        {
            Assert.DoesNotContain(word, vocabulary.Keywords);
            Assert.DoesNotContain(word, vocabulary.Functions);
            Assert.DoesNotContain(word, vocabulary.Types);
        }
    }

    [Fact]
    public void SQL_Server_keywords_contain_the_reserved_and_statement_words()
    {
        foreach (string word in new[]
        {
            "select", "from", "where", "join", "top", "merge", "try", "catch", "throw", "output", "offset", "next", "rows", "only", "partition",
            "ties",
        })
        {
            Assert.Contains(word, SqlVocabulary.SqlServer.Keywords);
        }
    }

    [Fact]
    public void PostgreSQL_keywords_contain_the_reserved_and_statement_words()
    {
        foreach (string word in new[]
        {
            "select", "by", "key", "default", "index", "view", "partition", "returning", "ilike", "limit", "offset", "lateral", "begin",
            "commit", "rollback", "language", "returns", "if", "exists",
        })
        {
            Assert.Contains(word, SqlVocabulary.PostgreSql.Keywords);
        }
    }

    [Fact]
    public void Functions_contain_the_common_built_in_functions()
    {
        Assert.Contains("count", SqlVocabulary.SqlServer.Functions);
        Assert.Contains("coalesce", SqlVocabulary.SqlServer.Functions);
        Assert.Contains("row_number", SqlVocabulary.SqlServer.Functions);
        Assert.Contains("count", SqlVocabulary.PostgreSql.Functions);
        Assert.Contains("coalesce", SqlVocabulary.PostgreSql.Functions);
        Assert.Contains("jsonb_build_object", SqlVocabulary.PostgreSql.Functions);
    }

    [Fact]
    public void A_word_that_is_both_a_keyword_and_a_function_is_only_a_keyword()
    {
        Assert.Contains("left", SqlVocabulary.SqlServer.Keywords);
        Assert.DoesNotContain("left", SqlVocabulary.SqlServer.Functions);
        Assert.Contains("left", SqlVocabulary.PostgreSql.Keywords);
        Assert.DoesNotContain("left", SqlVocabulary.PostgreSql.Functions);
    }

    [Fact]
    public void SQL_Server_types_contain_nvarchar_and_datetime2()
    {
        Assert.Contains("nvarchar", SqlVocabulary.SqlServer.Types);
        Assert.Contains("datetime2", SqlVocabulary.SqlServer.Types);
    }

    [Fact]
    public void PostgreSQL_types_contain_jsonb_timestamptz_and_the_words_of_multi_word_types()
    {
        Assert.Contains("jsonb", SqlVocabulary.PostgreSql.Types);
        Assert.Contains("timestamptz", SqlVocabulary.PostgreSql.Types);
        Assert.Contains("varying", SqlVocabulary.PostgreSql.Types);
        Assert.Contains("double", SqlVocabulary.PostgreSql.Types);
        Assert.Contains("precision", SqlVocabulary.PostgreSql.Types);
    }

    [Fact]
    public void For_maps_the_SQL_Server_and_PostgreSQL_dialects_to_their_vocabularies()
    {
        Assert.Same(SqlVocabulary.SqlServer, SqlVocabulary.For(SqlServerDialect.Instance));
        Assert.Same(SqlVocabulary.PostgreSql, SqlVocabulary.For(PostgresDialect.Instance));
    }

    [Fact]
    public void For_maps_a_missing_dialect_and_the_Oracle_dialect_to_null()
    {
        Assert.Null(SqlVocabulary.For(null));
        Assert.Null(SqlVocabulary.For(OracleDialect.Instance));
    }
}
