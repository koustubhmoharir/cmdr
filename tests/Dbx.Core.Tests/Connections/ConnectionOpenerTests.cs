using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Providers;
using Dbx.Core.Secrets;
using Dbx.Core.Tests.Secrets;

namespace Dbx.Core.Tests.Connections;

/// <summary>
/// Opening connections without a database: the errors for connection strings and secrets, cancellation and the rule that no
/// message carries a password. The secret fetcher is a fake, and no connection reaches a server.
/// </summary>
public sealed class ConnectionOpenerTests
{
    private const string SecretPassword = "Fake-Secret-Pw-9c1e";

    [Fact]
    public async Task An_unknown_keyword_in_a_PostgreSQL_connection_string_is_named_in_the_message()
    {
        var opener = new ConnectionOpener(ConnectionFixtures.Config(null), new FakeSecretFetcher());
        var spec = ConnectionFixtures.Spec("pg", KnownProviders.PostgreSql, "Host=db;Bogus=x");

        var ex = await Assert.ThrowsAsync<DbxException>(() => opener.OpenAsync(spec, CancellationToken.None));

        Assert.Equal(
            "connection 'pg': the connection string is not valid for PostgreSQL: Couldn't set bogus (Parameter 'bogus')",
            ex.Message);
        Assert.IsType<ArgumentException>(ex.InnerException);
    }

    [Fact]
    public async Task An_unknown_keyword_in_a_SQL_Server_connection_string_is_named_in_the_message()
    {
        var opener = new ConnectionOpener(ConnectionFixtures.Config(null), new FakeSecretFetcher());
        var spec = ConnectionFixtures.Spec("mssql", KnownProviders.SqlServer, "Server=db;Bogus=x");

        var ex = await Assert.ThrowsAsync<DbxException>(() => opener.OpenAsync(spec, CancellationToken.None));

        Assert.Equal(
            "connection 'mssql': the connection string is not valid for SQL Server: Keyword not supported: 'bogus'.",
            ex.Message);
        Assert.IsType<ArgumentException>(ex.InnerException);
    }

    [Fact]
    public async Task A_bad_value_in_a_PostgreSQL_connection_string_names_the_keyword_not_the_value()
    {
        var opener = new ConnectionOpener(ConnectionFixtures.Config(null), new FakeSecretFetcher());
        var spec = ConnectionFixtures.Spec("pg", KnownProviders.PostgreSql, "Host=db;Port=not-a-port;Password=p");

        var ex = await Assert.ThrowsAsync<DbxException>(() => opener.OpenAsync(spec, CancellationToken.None));

        Assert.Equal(
            "connection 'pg': the connection string is not valid for PostgreSQL: Couldn't set port (Parameter 'port')",
            ex.Message);
    }

    [Fact]
    public async Task A_bad_value_in_a_SQL_Server_connection_string_names_the_keyword_not_the_value()
    {
        var opener = new ConnectionOpener(ConnectionFixtures.Config(null), new FakeSecretFetcher());
        var spec = ConnectionFixtures.Spec("mssql", KnownProviders.SqlServer, "Server=db;Encrypt=maybe;Password=p");

        var ex = await Assert.ThrowsAsync<DbxException>(() => opener.OpenAsync(spec, CancellationToken.None));

        Assert.Equal(
            "connection 'mssql': the connection string is not valid for SQL Server: Invalid value for key 'Encrypt'.",
            ex.Message);
    }

    [Fact]
    public void A_spec_with_a_session_password_does_not_print_the_password()
    {
        var spec = ConnectionFixtures.Spec("pg", KnownProviders.PostgreSql, "Host=db;Username=dbx_test") with
        {
            Password = new SessionPassword("Fake-Pw-123"),
        };

        Assert.DoesNotContain("Fake-Pw-123", spec.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Fake-Pw-123", spec.Password.ToString(), StringComparison.Ordinal);
        Assert.Contains("********", spec.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_session_password_with_a_bad_keyword_in_the_string_names_the_keyword_and_not_the_password()
    {
        var opener = new ConnectionOpener(ConnectionFixtures.Config(null), new FakeSecretFetcher());
        var spec = ConnectionFixtures.Spec("pg", KnownProviders.PostgreSql, "Host=db;Bogus=x") with
        {
            Password = new SessionPassword("Fake-Session-Pw-5b2d"),
        };

        var ex = await Assert.ThrowsAsync<DbxException>(() => opener.OpenAsync(spec, CancellationToken.None));

        Assert.Equal(
            "connection 'pg': the connection string is not valid for PostgreSQL: Couldn't set bogus (Parameter 'bogus')",
            ex.Message);
        Assert.DoesNotContain("Fake-Session-Pw-5b2d", ex.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_before_the_open_starts_throws_OperationCanceledException()
    {
        var opener = new ConnectionOpener(ConnectionFixtures.Config(null), new FakeSecretFetcher());
        var spec = ConnectionFixtures.Spec("pg", KnownProviders.PostgreSql, "Host=db;Password=p");
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => opener.OpenAsync(spec, cancelled.Token));
    }

    [Fact]
    public async Task A_secret_by_name_without_a_region_names_the_connection_and_the_setting()
    {
        var fetcher = new FakeSecretFetcher();
        var config = ConnectionFixtures.Config(null);
        var opener = new ConnectionOpener(config, fetcher);
        var spec = ConnectionFixtures.Spec("pg", KnownProviders.PostgreSql, "Host=db;Password=${aws-secret:plain-name}");

        var ex = await Assert.ThrowsAsync<DbxException>(() => opener.OpenAsync(spec, CancellationToken.None));

        string source = $"secrets.aws.region in {config.Path}";
        Assert.Equal(
            $"connection 'pg': The connection string (keyword 'password') refers to the AWS secret 'plain-name' by name, so its region is taken from {source}, but it is not set. Set {source} or use the secret's ARN.",
            ex.Message);
        Assert.Equal(0, fetcher.CallCount);
    }

    [Fact]
    public async Task A_secret_that_cannot_be_read_becomes_a_DbxException_that_names_the_connection()
    {
        var fetcher = new FakeSecretFetcher { ThrowOnFetch = new InvalidOperationException("network down") };
        var opener = new ConnectionOpener(ConnectionFixtures.Config("us-east-1"), fetcher);
        var spec = ConnectionFixtures.Spec(
            "pg",
            KnownProviders.PostgreSql,
            $"Host=db;Username={ConnectionFixtures.UsernamePlaceholder};Password={ConnectionFixtures.PasswordPlaceholder}");

        var ex = await Assert.ThrowsAsync<DbxException>(() => opener.OpenAsync(spec, CancellationToken.None));

        Assert.StartsWith("connection 'pg': ", ex.Message, StringComparison.Ordinal);
        Assert.Contains("could not read AWS secret", ex.Message, StringComparison.Ordinal);
        Assert.IsType<AwsSecretException>(ex.InnerException);
    }

    [Fact]
    public async Task No_message_contains_the_secret_password_when_a_bad_keyword_follows_the_secret()
    {
        var fetcher = new FakeSecretFetcher();
        fetcher.SetCurrent(ConnectionFixtures.SecretArn, ConnectionFixtures.LoginVersion("v1", SecretPassword));
        var opener = new ConnectionOpener(ConnectionFixtures.Config("us-east-1"), fetcher);
        var spec = ConnectionFixtures.Spec(
            "pg",
            KnownProviders.PostgreSql,
            $"Host=db;Username={ConnectionFixtures.UsernamePlaceholder};Password={ConnectionFixtures.PasswordPlaceholder};Bogus=x");

        var ex = await Assert.ThrowsAsync<DbxException>(() => opener.OpenAsync(spec, CancellationToken.None));

        Assert.Equal(
            "connection 'pg': the connection string is not valid for PostgreSQL: Couldn't set bogus (Parameter 'bogus')",
            ex.Message);
        Assert.DoesNotContain(SecretPassword, ex.ToString());
    }
}
