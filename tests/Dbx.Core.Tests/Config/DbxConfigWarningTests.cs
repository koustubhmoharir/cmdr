using Dbx.Core.Config;
using Shared.Core;
using static Dbx.Core.Tests.Config.ConfigFixtures;

namespace Dbx.Core.Tests.Config;

/// <summary>
/// Warnings: a plain-text password, and a declared parameter that the sql does not use. A warning never stops a file from loading; it is
/// in the configuration's warnings, at its pointer, and names the keyword, never the value.
/// </summary>
public class DbxConfigWarningTests
{
    private const string Arn = "arn:aws:secretsmanager:ap-south-1:123456789012:secret:dev/db-AbC";

    [Fact]
    public void A_plain_text_password_loads_with_a_warning_naming_the_keyword()
    {
        DbxConfig config = Parse(OneConnection("\"provider\": \"Npgsql\", \"connectionString\": \"Host=a;Password=hunter2-SECRET\""));

        ConfigCheckProblem warning = Assert.Single(config.Warnings);
        AssertWarning(
            warning,
            "connection 'c': connectionString: keyword 'password' has a plain-text value; a secret placeholder keeps it out of the file",
            "/connections/c/connectionString");
        Assert.DoesNotContain("hunter2-SECRET", warning.Message, StringComparison.Ordinal);
        Assert.Single(config.Connections);
    }

    [Theory]
    [InlineData("Host=a;Password=hunter2-SECRET", "Password")]
    [InlineData("Host=a;password=hunter2-SECRET", "password")]
    [InlineData("Host=a; Password = hunter2-SECRET ", "Password")]
    [InlineData("Host=a;Pwd=hunter2-SECRET", "Pwd")]
    [InlineData("Host=a;ApiToken=hunter2-SECRET", "ApiToken")]
    [InlineData("Host=a;client secret=hunter2-SECRET", "client secret")]
    [InlineData("Host=a;access key=hunter2-SECRET", "access key")]
    [InlineData("Host=a;Password=mixed${aws-secret:arn:aws:secretsmanager:ap-south-1:123456789012:secret:dev/db-AbC#password}", "Password")]
    public void A_sensitive_keyword_with_a_plain_value_warns_naming_that_keyword(string connectionString, string keyword)
    {
        DbxConfig config = Parse(OneConnection($"\"provider\": \"Npgsql\", \"connectionString\": {Quote(connectionString)}"));

        ConfigCheckProblem warning = Assert.Single(config.Warnings);
        Assert.Equal(ConfigCheckSeverity.Warning, warning.Severity);
        Assert.Equal(
            $"connection 'c': connectionString: keyword '{keyword.ToLowerInvariant()}' has a plain-text value; a secret placeholder keeps it out of the file",
            warning.Message);
        Assert.DoesNotContain("hunter2-SECRET", warning.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Host=a;Password=${aws-secret:arn:aws:secretsmanager:ap-south-1:123456789012:secret:dev/db-AbC#password}")]
    [InlineData("Host=a;Password=${aws-secret:arn:aws:secretsmanager:ap-south-1:123456789012:secret:dev/db-AbC}")]
    [InlineData("Host=a;Password=")]
    [InlineData("Host=a;Password=;Pwd=")]
    [InlineData("Host=a;Database=plain;Username=bob")]
    public void A_password_that_is_one_placeholder_or_empty_does_not_warn(string connectionString)
    {
        DbxConfig config = Parse(OneConnection($"\"provider\": \"Npgsql\", \"connectionString\": {Quote(connectionString)}"));

        Assert.Empty(config.Warnings);
    }

    [Fact]
    public void Two_plain_text_password_keywords_are_named_in_one_warning()
    {
        DbxConfig config = Parse(OneConnection("\"provider\": \"Microsoft.Data.SqlClient\", \"connectionString\": \"Server=a;PWD=one-SECRET;Password=two-SECRET\""));

        ConfigCheckProblem warning = Assert.Single(config.Warnings);
        Assert.Equal(
            "connection 'c': connectionString: keywords 'pwd', 'password' have a plain-text value; a secret placeholder keeps it out of the file",
            warning.Message);
    }

    [Fact]
    public void A_plain_text_password_in_a_string_that_names_a_secret_by_its_ARN_warns_once_and_loads()
    {
        string text = OneConnection($"\"provider\": \"Npgsql\", \"connectionString\": \"Host=a;Username=${{aws-secret:{Arn}#user}};Password=plain\"");

        DbxConfig config = Parse(text);

        Assert.Single(config.Warnings);
        Assert.Single(config.Connections);
    }

    [Fact]
    public void A_declared_parameter_the_sql_does_not_use_warns_at_its_pointer()
    {
        DbxConfig config = Parse(WithGoodConnection("\"queries\": { \"q\": { \"sql\": \"select {{@used}}\", \"parameters\": { \"used\": {}, \"unused\": { \"type\": \"int\" } } } }"));

        ConfigCheckProblem warning = Assert.Single(config.Warnings);
        AssertWarning(warning, "connection 'c', query 'q': parameters.unused: is declared but the sql does not use it", "/connections/c/queries/q/parameters/unused");
        // The declaration is kept: the warning is advice, and the parameter still exists in the file.
        Assert.Equal(new[] { "used", "unused" }, config.Connections.Single().Queries.Single().Parameters.Select(parameter => parameter.Name));
    }

    [Fact]
    public void A_parameter_used_by_its_at_form_or_a_like_form_is_not_unused()
    {
        DbxConfig config = Parse(WithGoodConnection("\"queries\": { \"q\": { \"sql\": \"select {{@a}}, {{name}} like %{{@b}}%\", \"parameters\": { \"a\": {}, \"b\": {} } } }"));

        Assert.Empty(config.Warnings);
    }

    [Fact]
    public void A_declared_parameter_is_not_checked_for_use_when_the_sql_has_an_error()
    {
        IReadOnlyList<ConfigCheckProblem> problems = Check(WithGoodConnection("\"queries\": { \"q\": { \"sql\": \"select {{@a\", \"parameters\": { \"a\": {} } } }"));

        ConfigCheckProblem problem = Assert.Single(problems);
        Assert.Equal(ConfigCheckSeverity.Error, problem.Severity);
    }

    [Fact]
    public void A_secret_given_by_name_with_a_region_loads_without_warning_about_the_region()
    {
        DbxConfig config = Parse("{ \"secrets\": { \"aws\": { \"region\": \"ap-south-1\" } }, \"connections\": { \"c\": { \"provider\": \"Npgsql\", \"connectionString\": \"Host=a;Password=${aws-secret:dev/db#password}\" } } }");

        Assert.Empty(config.Warnings);
        Assert.Equal("ap-south-1", config.AwsRegion);
    }

    [Fact]
    public void A_secret_given_by_name_with_a_blank_region_is_an_error_saying_what_to_set()
    {
        DbxConfigException exception = Fail("{ \"secrets\": { \"aws\": { \"region\": \" \" } }, \"connections\": { \"c\": { \"provider\": \"Npgsql\", \"connectionString\": \"Host=a;Password=${aws-secret:dev/db#password}\" } } }");

        AssertError(
            Assert.Single(exception.Problems),
            "connection 'c': connectionString: secret 'dev/db' is given by name, so secrets.aws.region must be set (or the secret's ARN used)",
            "/connections/c/connectionString",
            false);
    }

    [Fact]
    public void A_secret_given_by_ARN_needs_no_region()
    {
        DbxConfig config = Parse(OneConnection($"\"provider\": \"Npgsql\", \"connectionString\": \"Host=a;Password=${{aws-secret:{Arn}#password}}\""));

        Assert.Empty(config.Warnings);
        Assert.Null(config.AwsRegion);
    }

    [Fact]
    public void Warnings_come_in_file_order_with_the_errors_of_the_check()
    {
        IReadOnlyList<ConfigCheckProblem> problems = Check("""
            {
              "connections": {
                "c": { "provider": "Oracle", "connectionString": "Host=a;Password=x" },
                "d": { "provider": "Npgsql", "connectionString": "Host=b;Password=y" }
              }
            }
            """);

        Assert.Equal(3, problems.Count);
        AssertError(problems[0], "connection 'c': provider: unknown provider 'Oracle'; known providers are Microsoft.Data.SqlClient, Npgsql, Oracle.ManagedDataAccess.Client", "/connections/c/provider", false);
        AssertWarning(problems[1], "connection 'c': connectionString: keyword 'password' has a plain-text value; a secret placeholder keeps it out of the file", "/connections/c/connectionString");
        AssertWarning(problems[2], "connection 'd': connectionString: keyword 'password' has a plain-text value; a secret placeholder keeps it out of the file", "/connections/d/connectionString");
    }

    // A value in double quotes, so that the string needs no escaping in the test source.
    private static string Quote(string value) => System.Text.Json.JsonSerializer.Serialize(value);
}
