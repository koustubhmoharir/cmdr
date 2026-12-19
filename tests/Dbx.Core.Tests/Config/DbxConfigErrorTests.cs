using Dbx.Core.Config;
using Shared.Core;
using static Dbx.Core.Tests.Config.ConfigFixtures;

namespace Dbx.Core.Tests.Config;

/// <summary>
/// Every validation rule of the configuration file, each with the exact detail and pointer it must give. The expected values are
/// written out here from the rules, not read from the loader.
/// </summary>
public class DbxConfigErrorTests
{
    // A password that must never appear in a message, in the inputs that carry one.
    private const string Secret = "hunter2-SECRET";

    public static TheoryData<string, string, string?, bool> Rules() => new()
    {
        // The document and the root members.
        { """[]""", "expected an object, found an array", "", false },
        { """{"x": 1}""", "x: unknown member", "/x", true },
        { """{"Connections": {}}""", "Connections: unknown member", "/Connections", true },
        { """{"connections": {}, "connections": {}}""", "duplicate member 'connections'", "/connections", true },
        { """{"secrets": 1}""", "secrets: expected an object, found a number", "/secrets", false },
        { """{"secrets": {"aws": {"region": 1}}}""", "secrets.aws.region: expected a string, found a number", "/secrets/aws/region", false },
        { """{"secrets": {"gcp": {}}}""", "secrets.gcp: unknown member", "/secrets/gcp", true },
        { """{"connections": []}""", "connections: expected an object, found an array", "/connections", false },
        { """{"$schema": 1}""", "$schema: expected a string, found a number", "/$schema", false },

        // Connection names.
        { """{"connections": {"": {"provider": "Npgsql", "connectionString": "Host=a"}}}""", "connections: connection name must not be empty", "/connections/", true },
        { "{\"connections\": {\"a\\u0001b\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=a\"}}}", "connections: connection name must not contain control characters", "/connections/a\u0001b", true },
        { "{\"connections\": {\"a\\u0000b\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=a\"}}}", "connections: connection name must not contain control characters", "/connections/a\u0000b", true },
        { """{"connections": {"x": {"provider": "Npgsql", "connectionString": "Host=a"}, "x": {"provider": "Npgsql", "connectionString": "Host=b"}}}""", "connections: duplicate connection name 'x'", "/connections/x", true },
        { """{"connections": {"x": 1}}""", "connection 'x': expected an object, found a number", "/connections/x", false },

        // Connection members.
        { """{"connections": {"c": {"connectionString": "Host=a"}}}""", "connection 'c': provider: is required", "/connections/c", false },
        { """{"connections": {"c": {"provider": "Npgsql"}}}""", "connection 'c': connectionString: is required", "/connections/c", false },
        { """{"connections": {"c": {"provider": 1, "connectionString": "Host=a"}}}""", "connection 'c': provider: expected a string, found a number", "/connections/c/provider", false },
        { """{"connections": {"c": {"provider": "Oracle", "connectionString": "Host=a"}}}""", "connection 'c': provider: unknown provider 'Oracle'; known providers are Microsoft.Data.SqlClient, Npgsql, Oracle.ManagedDataAccess.Client", "/connections/c/provider", false },
        { """{"connections": {"c": {"provider": "", "connectionString": "Host=a"}}}""", "connection 'c': provider: unknown provider ''; known providers are Microsoft.Data.SqlClient, Npgsql, Oracle.ManagedDataAccess.Client", "/connections/c/provider", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": 5}}}""", "connection 'c': connectionString: expected a string, found a number", "/connections/c/connectionString", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": null}}}""", "connection 'c': connectionString: expected a string, found null", "/connections/c/connectionString", false },
        { """{"connections": {"c": {"provider": "Npgsql", "provider": "Npgsql", "connectionString": "Host=a"}}}""", "connection 'c': duplicate member 'provider'", "/connections/c/provider", true },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "name": "x"}}}""", "connection 'c': name: unknown member", "/connections/c/name", true },

        // Connection strings.
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": ""}}}""", "connection 'c': connectionString: must not be empty", "/connections/c/connectionString", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": " ; "}}}""", "connection 'c': connectionString: must not be empty", "/connections/c/connectionString", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a;Password"}}}""", "connection 'c': connectionString: is not a valid connection string: Format of the initialization string does not conform to specification starting at index 7.", "/connections/c/connectionString", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a;${aws-secret:dev/db#password}=x"}}}""", "connection 'c': connectionString: keyword '${aws-secret:dev/db#password}' contains a secret placeholder; placeholders are allowed only in values", "/connections/c/connectionString", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a;Password=${aws-secret:dev/db"}}}""","connection 'c': connectionString: keyword 'password' has an AWS secret placeholder without a closing '}' at character 1 (1-based).", "/connections/c/connectionString", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a;Password=${aws-secret:arn:aws:iam::1:role/x}"}}}""", "connection 'c': connectionString: keyword 'password' has an AWS secret placeholder with an invalid Secrets Manager ARN: 'arn:aws:iam::1:role/x'.", "/connections/c/connectionString", false },
        { """{"secrets": {"aws": {"region": "ap-south-1"}}, "connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a;Username=${aws-secret:one#user};Password=${aws-secret:two#password}"}}}""", "connection 'c': connectionString: refers to more than one secret ('one', 'two'); all placeholders of a connection string must name the same secret", "/connections/c/connectionString", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a;Password=${aws-secret:dev/db#password}"}}}""", "connection 'c': connectionString: secret 'dev/db' is given by name, so secrets.aws.region must be set (or the secret's ARN used)", "/connections/c/connectionString", false },

        // Variables.
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "variables": []}}}""", "connection 'c': variables: expected an object, found an array", "/connections/c/variables", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "variables": {"schema": 1}}}}""", "connection 'c': variables.schema: expected a string, found a number", "/connections/c/variables/schema", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "variables": {"": "x"}}}}""", "connection 'c': variables: variable name must not be empty", "/connections/c/variables/", true },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "variables": {"a": "1", "a": "2"}}}}""", "connection 'c': variables: duplicate variable name 'a'", "/connections/c/variables/a", true },

        // Queries.
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": "x"}}}""", "connection 'c': queries: expected an object, found a string", "/connections/c/queries", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"": {"sql": "select 1"}}}}}""", "connection 'c': queries: query name must not be empty", "/connections/c/queries/", true },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select 1"}, "q": {"sql": "select 2"}}}}}""", "connection 'c': queries: duplicate query name 'q'", "/connections/c/queries/q", true },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": 1}}}}""", "connection 'c', query 'q': expected an object, found a number", "/connections/c/queries/q", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {}}}}}""", "connection 'c', query 'q': sql: is required", "/connections/c/queries/q", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": 1}}}}}""", "connection 'c', query 'q': sql: expected a string, found a number", "/connections/c/queries/q/sql", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select {{x"}}}}}""", "connection 'c', query 'q': sql: unclosed placeholder '{{' at line 1, column 8", "/connections/c/queries/q/sql", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select * from {{.nope}}"}}}}}""", "connection 'c', query 'q': sql: uses variable 'nope', which connection 'c' does not define in variables", "/connections/c/queries/q/sql", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select 1", "text": "x"}}}}}""", "connection 'c', query 'q': text: unknown member", "/connections/c/queries/q/text", true },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select 1", "parameters": []}}}}}""", "connection 'c', query 'q': parameters: expected an object, found an array", "/connections/c/queries/q/parameters", false },

        // Parameters.
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select @p", "parameters": {"": {}}}}}}}""", "connection 'c', query 'q': parameters: parameter name must not be empty", "/connections/c/queries/q/parameters/", true },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select 1", "parameters": {"p": 1}}}}}}""", "connection 'c', query 'q': parameters.p: expected an object, found a number", "/connections/c/queries/q/parameters/p", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select 1", "parameters": {"p": {"type": "uuid"}}}}}}}""", "connection 'c', query 'q': parameters.p.type: must be one of text, int, decimal, bool, date, datetime", "/connections/c/queries/q/parameters/p/type", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select 1", "parameters": {"p": {"type": 1}}}}}}}""", "connection 'c', query 'q': parameters.p.type: expected a string, found a number", "/connections/c/queries/q/parameters/p/type", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select 1", "parameters": {"p": {"nullable": "yes"}}}}}}}""", "connection 'c', query 'q': parameters.p.nullable: expected a boolean, found a string", "/connections/c/queries/q/parameters/p/nullable", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select 1", "parameters": {"p": {"x": 1}}}}}}}""", "connection 'c', query 'q': parameters.p.x: unknown member", "/connections/c/queries/q/parameters/p/x", true },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select 1", "parameters": {"p": {}, "p": {}}}}}}}""", "connection 'c', query 'q': parameters: duplicate parameter name 'p'", "/connections/c/queries/q/parameters/p", true },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select @p", "parameters": {"p": {"type": "int", "default": "5"}}}}}}}""", "connection 'c', query 'q': parameters.p.default: expected an integer, found a string", "/connections/c/queries/q/parameters/p/default", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select @p", "parameters": {"p": {"type": "int", "default": 1.5}}}}}}}""", "connection 'c', query 'q': parameters.p.default: expected a whole number in the range of a 64-bit signed integer", "/connections/c/queries/q/parameters/p/default", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select @p", "parameters": {"p": {"type": "int", "default": 9223372036854775808}}}}}}}""", "connection 'c', query 'q': parameters.p.default: expected a whole number in the range of a 64-bit signed integer", "/connections/c/queries/q/parameters/p/default", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select @p", "parameters": {"p": {"type": "decimal", "default": 1e40}}}}}}}""", "connection 'c', query 'q': parameters.p.default: expected a number in the range of the decimal type", "/connections/c/queries/q/parameters/p/default", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select @p", "parameters": {"p": {"type": "decimal", "default": "1"}}}}}}}""", "connection 'c', query 'q': parameters.p.default: expected a number, found a string", "/connections/c/queries/q/parameters/p/default", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select @p", "parameters": {"p": {"type": "bool", "default": 1}}}}}}}""", "connection 'c', query 'q': parameters.p.default: expected a boolean, found a number", "/connections/c/queries/q/parameters/p/default", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select @p", "parameters": {"p": {"type": "date", "default": "2026-02-30"}}}}}}}""", "connection 'c', query 'q': parameters.p.default: expected a date in yyyy-MM-dd form", "/connections/c/queries/q/parameters/p/default", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select @p", "parameters": {"p": {"type": "date", "default": 20260101}}}}}}}""", "connection 'c', query 'q': parameters.p.default: expected a date as a string in yyyy-MM-dd form, found a number", "/connections/c/queries/q/parameters/p/default", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select @p", "parameters": {"p": {"type": "datetime", "default": "2026-01-01 10:00:00"}}}}}}}""", "connection 'c', query 'q': parameters.p.default: expected a date and time in yyyy-MM-ddTHH:mm:ss form, with an optional fraction of 1 to 7 digits", "/connections/c/queries/q/parameters/p/default", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select @p", "parameters": {"p": {"default": null}}}}}}}""", "connection 'c', query 'q': parameters.p.default: is null; only a nullable parameter may have a null default", "/connections/c/queries/q/parameters/p/default", false },
        { """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "queries": {"q": {"sql": "select @p", "parameters": {"p": {"default": 5}}}}}}}""", "connection 'c', query 'q': parameters.p.default: expected a string, found a number", "/connections/c/queries/q/parameters/p/default", false },
    };

    [Theory]
    [MemberData(nameof(Rules))]
    public void Each_rule_gives_its_detail_and_pointer(string document, string detail, string? pointer, bool onKey)
    {
        DbxConfigException exception = Fail(document);

        Assert.Equal(MessageFor(detail, exception.Problems.Count - 1), exception.Message);
        Assert.Equal(detail, exception.Detail);
        Assert.Equal(pointer, exception.Pointer);
        Assert.Equal(onKey, exception.OnKey);
        AssertError(exception.Problems[0], detail, pointer, onKey);
    }

    [Fact]
    public void A_parse_error_in_the_sql_does_not_stop_the_other_checks_of_the_file()
    {
        const string text = """{"x": 1, "connections": {"c": {"provider": "Oracle", "connectionString": "Host=a", "queries": {"q": {"sql": "select {{x"}}}}}""";

        IReadOnlyList<ConfigCheckProblem> problems = Fail(text).Problems;

        Assert.Equal(3, problems.Count);
        AssertError(problems[0], "x: unknown member", "/x", true);
        AssertError(problems[1], "connection 'c': provider: unknown provider 'Oracle'; known providers are Microsoft.Data.SqlClient, Npgsql, Oracle.ManagedDataAccess.Client", "/connections/c/provider", false);
        AssertError(problems[2], "connection 'c', query 'q': sql: unclosed placeholder '{{' at line 1, column 8", "/connections/c/queries/q/sql", false);
    }

    [Fact]
    public void Problems_are_collected_in_file_order_with_the_first_as_the_exception()
    {
        const string text = """
            {
              "connections": {
                "a": { "connectionString": "Host=a" },
                "b": { "provider": "Npgsql", "connectionString": "Host=b", "queries": { "q": { "sql": 3 } } }
              }
            }
            """;

        DbxConfigException exception = Fail(text);

        Assert.Equal(2, exception.Problems.Count);
        AssertError(exception.Problems[0], "connection 'a': provider: is required", "/connections/a", false);
        AssertError(exception.Problems[1], "connection 'b', query 'q': sql: expected a string, found a number", "/connections/b/queries/q/sql", false);
        Assert.Equal(MessageFor("connection 'a': provider: is required", 1), exception.Message);
        Assert.Equal("/connections/a", exception.Pointer);
    }

    [Fact]
    public void One_more_problem_is_singular_in_the_message()
    {
        DbxConfigException exception = Fail("""{"x": 1, "y": 2}""");

        Assert.Equal(MessageFor("x: unknown member", 1), exception.Message);
        Assert.Equal(2, exception.Problems.Count);
        AssertError(exception.Problems[1], "y: unknown member", "/y", true);
    }

    [Fact]
    public void A_duplicate_variable_and_a_duplicate_query_are_both_reported()
    {
        const string text = """{"connections": {"c": {"provider": "Npgsql", "connectionString": "Host=a", "variables": {"a": "1", "a": "2"}, "queries": {"q": {"sql": "select 1"}, "q": {"sql": "select 2"}}}}}""";

        IReadOnlyList<ConfigCheckProblem> problems = Fail(text).Problems;

        Assert.Equal(2, problems.Count);
        AssertError(problems[0], "connection 'c': variables: duplicate variable name 'a'", "/connections/c/variables/a", true);
        AssertError(problems[1], "connection 'c': queries: duplicate query name 'q'", "/connections/c/queries/q", true);
    }

    [Fact]
    public void A_control_character_in_a_name_is_shown_escaped_and_the_name_is_not_echoed_raw()
    {
        const string text = "{\"connections\": {\"a\\u0007b\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=a\"}}}";

        ConfigCheckProblem problem = Fail(text).Problems.Single();

        Assert.Equal("connections: connection name must not contain control characters", problem.Message);
        Assert.Equal("/connections/a\u0007b", problem.Pointer);
    }

    [Fact]
    public void A_control_character_in_a_variable_value_is_not_a_problem()
    {
        const string text = "{\"connections\": {\"c\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=a\", \"variables\": {\"v\": \"a\\u0000b\"}}}}";

        DbxConfig config = Parse(text);

        Assert.Equal("a\0b", config.Find("c")!.VariableMap["v"]);
    }

    [Fact]
    public void Secrets_in_connection_strings_never_appear_in_a_message()
    {
        // Each document has the password in a connection string (or a default) that is refused for another reason. The secret is
        // spliced in by concatenation, so that the placeholders' braces need no escaping.
        string[] documents =
        [
            "{\"connections\": {\"c\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=a;Password=" + Secret + ";Port=x;Port=${aws-secret:a#b\"}}}",
            "{\"connections\": {\"c\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=a;Password=" + Secret + ";Username=${aws-secret:one#user};Password=${aws-secret:two#password}\"}}}",
            "{\"connections\": {\"c\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=a;Password=" + Secret + "';Username=\\\"x\"}}}",
            "{\"connections\": {\"c\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=a;Password=\\\"" + Secret + "\\\";Password=" + Secret + "x;${aws-secret:k}=1\"}}}",
            "{\"connections\": {\"c\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=a;Password=" + Secret + "\"}, \"d\": 1}}",
            "{\"connections\": {\"c\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=a;Password=" + Secret + "\", \"queries\": {\"q\": {\"sql\": \"{{.x}}\", \"parameters\": {\"p\": {\"type\": \"int\", \"default\": \"" + Secret + "\"}}}}}}}",
        ];

        foreach (string document in documents)
        {
            DbxConfigException exception = Fail(document);

            AssertNoSecret(exception, Secret);
        }
    }
}
