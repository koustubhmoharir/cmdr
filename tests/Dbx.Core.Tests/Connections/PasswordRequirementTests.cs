using Dbx.Core.Connections;
using Dbx.Core.Providers;
using Microsoft.Data.SqlClient;
using Npgsql;

namespace Dbx.Core.Tests.Connections;

/// <summary>
/// The static rule that says whether a stored connection string needs a password to be asked for. No connection is tried. The
/// PostgreSQL cases use fake sources, so the machine's environment, pgpass file and user name do not affect them.
/// </summary>
public sealed class PasswordRequirementTests
{
    private const string DefaultPassFile = "/home/tester/.pgpass";
    private const string OsUser = "os-user";
    private const string Placeholder = "${aws-secret:arn:aws:secretsmanager:us-east-1:123456789012:secret:dbx-test#password}";

    [Theory]
    [InlineData("Server=db;User ID=dbx_test", "dbx_test")]
    [InlineData("Server=db;UID=dbx_test", "dbx_test")]
    [InlineData("Server=db;User ID=dbx_test;Password=", "dbx_test")]
    [InlineData("Server=db;User ID=dbx_test;Authentication=SqlPassword", "dbx_test")]
    [InlineData("Server=db;User ID=dbx_test;Authentication=ActiveDirectoryPassword", "dbx_test")]
    [InlineData("Server=db;User ID=app@tenant;Authentication=ActiveDirectoryServicePrincipal", "app@tenant")]
    [InlineData("Server=db;User ID=dbx_test;Password=p", null)]
    [InlineData("Server=db;User ID=dbx_test;PWD=p", null)]
    [InlineData("Server=db;User ID=dbx_test;Password=" + Placeholder, null)]
    [InlineData("Server=db;User ID=dbx_test;Integrated Security=true", null)]
    [InlineData("Server=db;User ID=dbx_test;Trusted_Connection=yes", null)]
    [InlineData("Server=db;User ID=dbx_test;Authentication=ActiveDirectoryIntegrated", null)]
    [InlineData("Server=db;User ID=dbx_test;Authentication=ActiveDirectoryDefault", null)]
    [InlineData("Server=db;User ID=dbx_test;Authentication=ActiveDirectoryManagedIdentity", null)]
    [InlineData("Server=db;Integrated Security=true", null)]
    [InlineData("Server=db;Password=p", null)]
    [InlineData("Server=db;User ID=dbx_test;Encrypt=" + Placeholder, null)]
    [InlineData("Server=db;User ID=dbx_test;Authentication=" + Placeholder, null)]
    [InlineData("Server=db;User ID=dbx_test;Bogus=x", null)]
    public void SQL_Server_needs_a_password_only_for_a_SQL_or_Active_Directory_password_login_without_one(string connectionString, string? expectedLogin)
    {
        PasswordNeed? actual = PasswordRequirement.Check(KnownProviders.SqlServer, connectionString, Sources());

        AssertNeed(expectedLogin, actual);
    }

    [Fact]
    public void A_placeholder_password_in_SQL_Server_counts_as_a_password_given()
    {
        PasswordNeed? actual = PasswordRequirement.Check(
            KnownProviders.SqlServer,
            "Server=db;User ID=dbx_test;Password=" + Placeholder,
            Sources());

        Assert.Null(actual);
    }

    [Theory]
    [InlineData("Host=db;Username=dbx_test", "dbx_test")]
    [InlineData("Host=db;Username=dbx_test;Password=", "dbx_test")]
    [InlineData("Host=db;Username=dbx_test;Password=p", null)]
    [InlineData("Host=db;Username=dbx_test;Password=" + Placeholder, null)]
    [InlineData("Host=db;Username=dbx_test;PWD=p", null)]
    [InlineData("Host=db;Username=dbx_test;Integrated Security=true", null)]
    [InlineData("Host=db;Username=dbx_test;SSL Certificate=/certs/client.pfx", null)]
    [InlineData("Host=db;Username=dbx_test;Bogus=x", null)]
    [InlineData("Host=db;Username=dbx_test;Port=" + Placeholder, null)]
    public void PostgreSQL_needs_a_password_for_a_password_login_without_one(string connectionString, string? expectedLogin)
    {
        PasswordNeed? actual = PasswordRequirement.Check(KnownProviders.PostgreSql, connectionString, Sources());

        AssertNeed(expectedLogin, actual);
    }

    [Fact]
    public void PGPASSWORD_set_means_no_password_is_asked_for()
    {
        var sources = Sources(env: new Dictionary<string, string> { ["PGPASSWORD"] = "from-env" });

        Assert.Null(PasswordRequirement.Check(KnownProviders.PostgreSql, "Host=db;Username=dbx_test", sources));
    }

    [Fact]
    public void An_empty_PGPASSWORD_does_not_count()
    {
        var sources = Sources(env: new Dictionary<string, string> { ["PGPASSWORD"] = string.Empty });

        AssertNeed("dbx_test", PasswordRequirement.Check(KnownProviders.PostgreSql, "Host=db;Username=dbx_test", sources));
    }

    [Fact]
    public void The_login_falls_back_to_PGUSER_and_then_to_the_default_user()
    {
        var withPgUser = Sources(env: new Dictionary<string, string> { ["PGUSER"] = "env-user" });

        AssertNeed("env-user", PasswordRequirement.Check(KnownProviders.PostgreSql, "Host=db", withPgUser));
        AssertNeed("from-string", PasswordRequirement.Check(KnownProviders.PostgreSql, "Host=db;Username=from-string", withPgUser));
        AssertNeed(OsUser, PasswordRequirement.Check(KnownProviders.PostgreSql, "Host=db", Sources()));
    }

    [Fact]
    public void A_pgpass_entry_in_the_default_file_means_no_password_is_asked_for()
    {
        var sources = Sources(files: new Dictionary<string, string> { [DefaultPassFile] = "db:5432:dbx_tests:dbx_test:secret\n" });

        Assert.Null(PasswordRequirement.Check(KnownProviders.PostgreSql, "Host=db;Database=dbx_tests;Username=dbx_test", sources));
    }

    [Fact]
    public void PGPASSFILE_names_the_file_when_the_connection_gives_no_Passfile()
    {
        var files = new Dictionary<string, string>
        {
            [DefaultPassFile] = "db:5432:dbx_tests:dbx_test:wrong\n",
            ["/custom/pgpass"] = "db:5432:dbx_tests:dbx_test:secret\n",
        };
        var env = new Dictionary<string, string> { ["PGPASSFILE"] = "/custom/pgpass" };

        Assert.Null(PasswordRequirement.Check(KnownProviders.PostgreSql, "Host=db;Database=dbx_tests;Username=dbx_test", Sources(env, files)));
    }

    [Fact]
    public void The_Passfile_keyword_wins_over_PGPASSFILE()
    {
        var files = new Dictionary<string, string>
        {
            ["/from/env"] = "db:5432:dbx_tests:dbx_test:secret\n",
            ["/from/keyword"] = "db:5432:dbx_tests:dbx_test:secret\n",
        };
        var env = new Dictionary<string, string> { ["PGPASSFILE"] = "/from/env" };

        // The keyword's file has no entry for the user, so the env file's entry must not be used.
        var keywordOther = Sources(env, new Dictionary<string, string>(files) { ["/from/keyword"] = "db:5432:dbx_tests:someone-else:secret\n" });
        AssertNeed("dbx_test", PasswordRequirement.Check(
            KnownProviders.PostgreSql,
            "Host=db;Database=dbx_tests;Username=dbx_test;Passfile=/from/keyword",
            keywordOther));

        var keywordMatches = Sources(env, files);
        Assert.Null(PasswordRequirement.Check(
            KnownProviders.PostgreSql,
            "Host=db;Database=dbx_tests;Username=dbx_test;Passfile=/from/keyword",
            keywordMatches));
    }

    [Fact]
    public void A_missing_pgpass_file_has_no_entries()
    {
        AssertNeed("dbx_test", PasswordRequirement.Check(KnownProviders.PostgreSql, "Host=db;Username=dbx_test", Sources()));
    }

    [Theory]
    [InlineData("db:5432:dbx_tests:dbx_test:secret", true)]
    [InlineData("*:*:*:*:secret", true)]
    [InlineData("db:*:dbx_tests:*:secret", true)]
    [InlineData("other:5432:dbx_tests:dbx_test:secret", false)]
    [InlineData("db:6543:dbx_tests:dbx_test:secret", false)]
    [InlineData("db:5432:other_db:dbx_test:secret", false)]
    [InlineData("db:5432:dbx_tests:other_user:secret", false)]
    [InlineData("DB:5432:dbx_tests:dbx_test:secret", false)]
    [InlineData("db:5432:dbx_tests:DBX_TEST:secret", false)]
    [InlineData("#db:5432:dbx_tests:dbx_test:secret", false)]
    [InlineData("db:5432:dbx_tests:dbx_test", false)]
    [InlineData("", false)]
    public void A_pgpass_line_matches_only_its_host_port_database_and_user(string line, bool matches)
    {
        var sources = Sources(files: new Dictionary<string, string> { [DefaultPassFile] = line + "\n" });

        PasswordNeed? actual = PasswordRequirement.Check(
            KnownProviders.PostgreSql,
            "Host=db;Port=5432;Database=dbx_tests;Username=dbx_test",
            sources);

        if (matches)
        {
            Assert.Null(actual);
        }
        else
        {
            AssertNeed("dbx_test", actual);
        }
    }

    [Theory]
    [InlineData("db:5432:dbx\\:tests:dbx_test:secret", "dbx:tests", true)]
    [InlineData("db:5432:dbx\\\\tests:dbx_test:secret", "dbx\\tests", true)]
    [InlineData("db:5432:dbx:tests:dbx_test:secret", "dbx", false)]
    [InlineData("db:5432:dbx_tests:dbx_test:secret", "dbx:tests", false)]
    public void An_escaped_colon_or_backslash_in_a_pgpass_field_is_part_of_the_value(string line, string database, bool matches)
    {
        var sources = Sources(files: new Dictionary<string, string> { [DefaultPassFile] = line + "\n" });
        string connectionString = new NpgsqlConnectionStringBuilder { Host = "db", Username = "dbx_test", Database = database }.ConnectionString;

        PasswordNeed? actual = PasswordRequirement.Check(KnownProviders.PostgreSql, connectionString, sources);

        if (matches)
        {
            Assert.Null(actual);
        }
        else
        {
            AssertNeed("dbx_test", actual);
        }
    }

    [Fact]
    public void Comment_lines_and_short_lines_in_pgpass_are_ignored()
    {
        const string text = "# db:5432:dbx_tests:dbx_test:secret\n"
            + "db:5432:dbx_tests:dbx_test\n"
            + "\n";
        var sources = Sources(files: new Dictionary<string, string> { [DefaultPassFile] = text });

        AssertNeed("dbx_test", PasswordRequirement.Check(
            KnownProviders.PostgreSql,
            "Host=db;Database=dbx_tests;Username=dbx_test",
            sources));
    }

    [Fact]
    public void A_pgpass_entry_may_be_on_a_later_line_with_CRLF_endings()
    {
        const string text = "other:5432:*:*:x\r\ndb:5432:dbx_tests:dbx_test:secret\r\n";
        var sources = Sources(files: new Dictionary<string, string> { [DefaultPassFile] = text });

        Assert.Null(PasswordRequirement.Check(KnownProviders.PostgreSql, "Host=db;Database=dbx_tests;Username=dbx_test", sources));
    }

    [Fact]
    public void A_pgpass_database_field_defaults_to_the_login_when_the_connection_names_none()
    {
        var sources = Sources(files: new Dictionary<string, string> { [DefaultPassFile] = "db:5432:dbx_test:dbx_test:secret\n" });

        Assert.Null(PasswordRequirement.Check(KnownProviders.PostgreSql, "Host=db;Username=dbx_test", sources));
    }

    [Fact]
    public void An_empty_Host_is_compared_as_localhost()
    {
        var sources = Sources(files: new Dictionary<string, string> { [DefaultPassFile] = "localhost:5432:*:dbx_test:secret\n" });

        Assert.Null(PasswordRequirement.Check(KnownProviders.PostgreSql, "Username=dbx_test;Database=dbx_tests", sources));
    }

    [Fact]
    public void Only_the_first_of_several_hosts_is_compared()
    {
        var first = Sources(files: new Dictionary<string, string> { [DefaultPassFile] = "a:5432:*:*:secret\n" });
        var second = Sources(files: new Dictionary<string, string> { [DefaultPassFile] = "b:5432:*:*:secret\n" });

        Assert.Null(PasswordRequirement.Check(KnownProviders.PostgreSql, "Host=a, b;Username=dbx_test", first));
        AssertNeed("dbx_test", PasswordRequirement.Check(KnownProviders.PostgreSql, "Host=a,b;Username=dbx_test", second));
    }

    [Fact]
    public void A_provider_that_is_not_known_never_needs_a_password()
    {
        var provider = new ProviderInfo("Some.Other.Provider", "Other", ["Password"], null, SqlClientFactory.Instance);

        Assert.Null(PasswordRequirement.Check(provider, "Server=db;User ID=dbx_test", Sources()));
    }

    // The sources for a test: an environment and files given as dictionaries, the default pgpass file and the default user.
    private static PasswordSources Sources(
        IReadOnlyDictionary<string, string>? env = null,
        IReadOnlyDictionary<string, string>? files = null)
    {
        env ??= new Dictionary<string, string>();
        files ??= new Dictionary<string, string>();
        return new PasswordSources(
            name => env.TryGetValue(name, out string? value) ? value : null,
            path => files.TryGetValue(path, out string? text) ? text : null,
            DefaultPassFile,
            OsUser);
    }

    private static void AssertNeed(string? expectedLogin, PasswordNeed? actual)
    {
        if (expectedLogin is null)
        {
            Assert.Null(actual);
            return;
        }

        Assert.NotNull(actual);
        Assert.Equal(expectedLogin, actual.Login);
    }
}
