using Dbx.Core.Config;
using Shared.Core;
using static Dbx.Core.Tests.Config.ConfigFixtures;

namespace Dbx.Core.Tests.Config;

/// <summary>
/// The configuration check: every error and warning with its pointer and severity, a valid document with none, a bad document that never
/// throws, a path that is invalid, and cancellation.
/// </summary>
public class DbxConfigCheckTests
{
    private const string Valid = """
        {
          "$schema": "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/dbx-config.schema.json",
          "secrets": { "aws": { "region": "ap-south-1" } },
          "connections": {
            "sk-dev": {
              "provider": "Npgsql",
              "connectionString": "Host=postgres;Database=sk;Username=${aws-secret:dev/db#username};Password=${aws-secret:dev/db#password}",
              "variables": { "schema": "sk" },
              "queries": {
                "Users by type": {
                  "sql": "select * from {{.schema}}.{{users}} where {{type}} = {{@rowType}}",
                  "parameters": { "rowType": { "type": "text", "default": "admin" } }
                }
              }
            }
          }
        }
        """;

    [Fact]
    public void Name_is_dbx_and_the_schema_id_is_the_schema_uri()
    {
        var check = new DbxConfigCheck();

        Assert.Equal("dbx", check.Name);
        Assert.Equal("https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/dbx-config.schema.json", check.SchemaId);
        Assert.Equal(DbxConfig.SchemaUri, check.SchemaId);
    }

    [Fact]
    public void A_valid_document_has_no_problems()
    {
        Assert.Empty(Check(Valid));
    }

    [Fact]
    public void An_empty_document_has_no_problems()
    {
        Assert.Empty(Check("{}"));
    }

    [Fact]
    public void One_error_is_one_problem_with_its_detail_pointer_and_key_flag()
    {
        ConfigCheckProblem problem = Assert.Single(Check(Valid.Replace("\"provider\": \"Npgsql\"", "\"provider\": \"Mysql\"", StringComparison.Ordinal)));

        AssertError(problem, "connection 'sk-dev': provider: unknown provider 'Mysql'; known providers are Microsoft.Data.SqlClient, Npgsql, Oracle.ManagedDataAccess.Client", "/connections/sk-dev/provider", false);
    }

    [Fact]
    public void Every_error_is_reported_with_its_pointer_in_file_order()
    {
        const string text = """
            {
              "bogus": true,
              "connections": {
                "a": { "connectionString": "Host=a", "queries": { "q": { "sql": "select {{x" } } },
                "a": { "provider": "Npgsql", "connectionString": "Host=b" }
              }
            }
            """;

        IReadOnlyList<ConfigCheckProblem> problems = Check(text);

        // The members of a connection are walked in file order, and the required members are checked after them.
        Assert.Equal(4, problems.Count);
        AssertError(problems[0], "bogus: unknown member", "/bogus", true);
        AssertError(problems[1], "connection 'a', query 'q': sql: unclosed placeholder '{{' at line 1, column 8", "/connections/a/queries/q/sql", false);
        AssertError(problems[2], "connection 'a': provider: is required", "/connections/a", false);
        AssertError(problems[3], "connections: duplicate connection name 'a'", "/connections/a", true);
    }

    [Fact]
    public void A_malformed_document_is_one_problem_with_no_pointer()
    {
        ConfigCheckProblem problem = Assert.Single(Check("{\"connections\": {"));

        Assert.Equal(ConfigCheckSeverity.Error, problem.Severity);
        Assert.StartsWith("malformed JSON at line 1, column ", problem.Message, StringComparison.Ordinal);
        Assert.Null(problem.Pointer);
        Assert.False(problem.OnKey);
    }

    [Fact]
    public void A_text_that_is_not_UTF_8_is_one_problem_with_no_pointer()
    {
        ConfigCheckProblem problem = Assert.Single(Check("{\"x\": \"\uD800\"}"));

        AssertError(problem, "must be UTF-8 encoded", null, false);
    }

    [Fact]
    public void A_path_that_is_invalid_is_one_problem_naming_the_path()
    {
        ConfigCheckProblem problem = Assert.Single(new DbxConfigCheck().Check("bad\0path.json", "{}", CancellationToken.None));

        Assert.StartsWith("Invalid configuration path 'bad\0path.json': ", problem.Message, StringComparison.Ordinal);
        Assert.Null(problem.Pointer);
    }

    [Fact]
    public void The_check_never_throws_for_a_bad_document()
    {
        string[] documents =
        [
            "",
            " ",
            "[",
            "null",
            "\"text\"",
            "[1, 2, 3]",
            "{\"connections\": [}",
            "{\"connections\": {\"c\": {\"provider\": [], \"queries\": {\"q\": {\"sql\": {}, \"parameters\": [1]}}}}}",
            "{\"connections\": {\"c\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=a;Password\"}}}",
            "{\"connections\": {\"c\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=a;Password=${aws-secret:\"}}}",
        ];

        foreach (string document in documents)
        {
            IReadOnlyList<ConfigCheckProblem> problems = Check(document);

            Assert.Contains(problems, problem => problem.Severity == ConfigCheckSeverity.Error);
        }
    }

    [Fact]
    public void A_cancelled_check_throws_OperationCanceledException()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => new DbxConfigCheck().Check(FilePath, Valid, cancellation.Token));
    }

    [Fact]
    public void A_null_text_is_a_programming_error()
    {
        Assert.Throws<ArgumentNullException>(() => new DbxConfigCheck().Check(FilePath, null!, CancellationToken.None));
    }
}
