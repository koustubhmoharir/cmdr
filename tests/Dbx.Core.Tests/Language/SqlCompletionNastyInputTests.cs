using Dbx.Core.Language;
using Dbx.Core.Schema;

namespace Dbx.Core.Tests.Language;

/// <summary>
/// Awkward query texts (empty, lone punctuation, unclosed quotes and comments, placeholders everywhere, unbalanced parentheses, surrogate
/// pairs, CRLF, GO at the edges) run through the completion and the column request at every caret offset, with and without a schema, on
/// both dialects: no exception, and every result replaces the word that ends at the caret.
/// </summary>
public sealed class SqlCompletionNastyInputTests
{
    /// <summary>The awkward texts.</summary>
    private static readonly string[] Texts =
    [
        "",
        ".",
        "..",
        "from",
        "from ,",
        "select [",
        "select \"",
        "select '",
        "select /*",
        "select $$",
        "select $a$ x",
        "{{",
        "{{{{",
        "a {{.b {{@",
        "{{.",
        ")))(((",
        "select \"😀x\" from 😀",
        "select 1\r\nfrom orders\r\ngo\r\nselect",
        "GO",
        "go\nselect x from orders o\nGO",
        "from orders o, ",
        "with a as (select 1), b as (",
        "with ",
        "update ",
        "insert into ",
        "select a.b.c.d.",
        "[a]]b].",
        "\"a\"\"b\".",
        "select x from (",
        "select x from ((((",
        "select x from (select 1) ",
        ";;;.",
        "select\u0000x",
        "select E'\\' from orders o",
        "@@x.",
        "#t.",
        "select x.\"",
        "select dbo.[",
        "from orders o join orders o on o.",
        "\\{{o.",
        "select 1 -- x.\r\nfrom orders o",
        "select o.\n from orders o\nGO\n o.",
        "select dbo.orders. from dbo.orders o, dbo.",
    ];

    [Fact]
    public void Every_caret_of_every_awkward_text_completes_and_requests_columns_without_an_exception()
    {
        ISchemaInfo schema = CompletionSchemas.Sample();
        foreach (string text in Texts)
        {
            foreach (SqlDialectKind dialect in new[] { SqlDialectKind.SqlServer, SqlDialectKind.PostgreSql })
            {
                SqlVocabulary vocabulary = dialect == SqlDialectKind.SqlServer ? SqlVocabulary.SqlServer : SqlVocabulary.PostgreSql;
                for (int caret = 0; caret <= text.Length; caret++)
                {
                    CompletionResult? bare = SqlCompletion.Complete(text, caret, vocabulary, []);
                    CompletionResult? withSchema = SqlCompletion.Complete(text, caret, vocabulary, ["schema"], schema);
                    IReadOnlyList<SchemaObject> wanted = SqlCompletion.ColumnsWanted(text, caret, dialect, schema);

                    AssertResult(text, caret, bare);
                    AssertResult(text, caret, withSchema);
                    Assert.NotNull(wanted);
                }
            }
        }
    }

    /// <summary>Asserts that a result replaces a range that ends at the caret, and offers at least one item.</summary>
    /// <param name="text">The text.</param>
    /// <param name="caret">The caret.</param>
    /// <param name="result">The result, or null.</param>
    private static void AssertResult(string text, int caret, CompletionResult? result)
    {
        if (result is null)
        {
            return;
        }

        Assert.True(result.Start >= 0, $"A negative start for \"{text}\" at caret {caret}.");
        Assert.True(result.Start + result.Length == caret, $"The range does not end at the caret for \"{text}\" at caret {caret}.");
        Assert.NotEmpty(result.Items);
    }
}
