using System.Diagnostics;
using Dbx.Core;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Providers;
using Dbx.Core.Secrets;
using Dbx.Core.Tests.Secrets;
using Microsoft.Data.SqlClient;
using Npgsql;

namespace Dbx.Core.Tests.Connections;

/// <summary>
/// Opening real connections to the PostgreSQL and SQL Server test databases. The tests skip with a reason when the database's password
/// file is missing. They read the password in code and never print it. Secret tests use a fake fetcher that returns the real login.
/// </summary>
public sealed class ConnectionOpenerIntegrationTests
{
    private const string WrongPassword = "Wrong-Password-7f3a";

    [PostgresFact]
    public async Task PostgreSQL_test_reports_a_server_version_and_the_test_database()
    {
        var spec = ConnectionFixtures.Spec("pg", KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString());

        ConnectionTestResult result = await new ConnectionOpener(ConnectionFixtures.Config(null)).TestAsync(spec, CancellationToken.None);

        Assert.False(string.IsNullOrWhiteSpace(result.ServerVersion));
        Assert.Equal(TestDatabases.Database, result.Database);
        Assert.True(result.Elapsed > TimeSpan.Zero);
    }

    [SqlServerFact]
    public async Task SQL_Server_test_reports_a_server_version_and_the_test_database()
    {
        var spec = ConnectionFixtures.Spec("mssql", KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());

        ConnectionTestResult result = await new ConnectionOpener(ConnectionFixtures.Config(null)).TestAsync(spec, CancellationToken.None);

        Assert.False(string.IsNullOrWhiteSpace(result.ServerVersion));
        Assert.Equal(TestDatabases.Database, result.Database);
        Assert.True(result.Elapsed > TimeSpan.Zero);
    }

    [PostgresFact]
    public async Task PostgreSQL_open_runs_select_1()
    {
        await using OpenedConnection opened = await OpenPlainAsync(KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString());

        Assert.Equal(1, await SelectOneAsync(opened));
    }

    [SqlServerFact]
    public async Task SQL_Server_open_runs_select_1()
    {
        await using OpenedConnection opened = await OpenPlainAsync(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());

        Assert.Equal(1, await SelectOneAsync(opened));
    }

    [PostgresFact]
    public async Task PostgreSQL_open_with_a_session_password_and_no_password_in_the_string_runs_select_1()
    {
        string cs = new NpgsqlConnectionStringBuilder { Host = TestDatabases.PostgresHost, Database = TestDatabases.Database, Username = TestDatabases.Login }.ConnectionString;
        var spec = ConnectionFixtures.Spec("pg", KnownProviders.PostgreSql, cs) with { Password = new SessionPassword(TestDatabases.PostgresPassword()) };

        await using OpenedConnection opened = await new ConnectionOpener(ConnectionFixtures.Config(null)).OpenAsync(spec, CancellationToken.None);

        Assert.Equal(1, await SelectOneAsync(opened));
    }

    [SqlServerFact]
    public async Task SQL_Server_open_with_a_session_password_and_no_password_in_the_string_runs_select_1()
    {
        string cs = new SqlConnectionStringBuilder { DataSource = TestDatabases.SqlServerHost, InitialCatalog = TestDatabases.Database, UserID = TestDatabases.Login, Encrypt = true, TrustServerCertificate = true }.ConnectionString;
        var spec = ConnectionFixtures.Spec("mssql", KnownProviders.SqlServer, cs) with { Password = new SessionPassword(TestDatabases.SqlServerPassword()) };

        await using OpenedConnection opened = await new ConnectionOpener(ConnectionFixtures.Config(null)).OpenAsync(spec, CancellationToken.None);

        Assert.Equal(1, await SelectOneAsync(opened));
    }

    [PostgresFact]
    public async Task PostgreSQL_open_with_a_session_password_replaces_a_wrong_password_in_the_string()
    {
        string wrong = new NpgsqlConnectionStringBuilder(TestDatabases.PostgresConnectionString()) { Password = WrongPassword }.ConnectionString;
        var spec = ConnectionFixtures.Spec("pg", KnownProviders.PostgreSql, wrong) with { Password = new SessionPassword(TestDatabases.PostgresPassword()) };

        await using OpenedConnection opened = await new ConnectionOpener(ConnectionFixtures.Config(null)).OpenAsync(spec, CancellationToken.None);

        Assert.Equal(1, await SelectOneAsync(opened));
    }

    [SqlServerFact]
    public async Task SQL_Server_open_with_a_session_password_replaces_a_wrong_password_in_the_string()
    {
        string wrong = new SqlConnectionStringBuilder(TestDatabases.SqlServerConnectionString()) { Password = WrongPassword }.ConnectionString;
        var spec = ConnectionFixtures.Spec("mssql", KnownProviders.SqlServer, wrong) with { Password = new SessionPassword(TestDatabases.SqlServerPassword()) };

        await using OpenedConnection opened = await new ConnectionOpener(ConnectionFixtures.Config(null)).OpenAsync(spec, CancellationToken.None);

        Assert.Equal(1, await SelectOneAsync(opened));
    }

    [SqlServerFact]
    public async Task SQL_Server_open_with_a_session_password_replaces_a_wrong_PWD_synonym_in_the_string()
    {
        // PWD is the builder's synonym for Password; the wrong value must be removed under that spelling too.
        string wrong = new SqlConnectionStringBuilder(TestDatabases.SqlServerConnectionString()) { Password = WrongPassword }.ConnectionString
            .Replace("Password=", "PWD=", StringComparison.Ordinal);
        var spec = ConnectionFixtures.Spec("mssql", KnownProviders.SqlServer, wrong) with { Password = new SessionPassword(TestDatabases.SqlServerPassword()) };

        await using OpenedConnection opened = await new ConnectionOpener(ConnectionFixtures.Config(null)).OpenAsync(spec, CancellationToken.None);

        Assert.Equal(1, await SelectOneAsync(opened));
    }

    [PostgresFact]
    public async Task PostgreSQL_open_with_a_wrong_password_names_the_login_failure_and_not_the_password()
    {
        string wrong = new NpgsqlConnectionStringBuilder(TestDatabases.PostgresConnectionString()) { Password = WrongPassword }.ConnectionString;
        var opener = new ConnectionOpener(ConnectionFixtures.Config(null));
        var spec = ConnectionFixtures.Spec("pg", KnownProviders.PostgreSql, wrong);

        var ex = await Assert.ThrowsAsync<DbxException>(() => opener.OpenAsync(spec, CancellationToken.None));

        Assert.Contains("password authentication failed", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("connection 'pg': ", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(WrongPassword, ex.ToString());
        Assert.DoesNotContain(TestDatabases.PostgresPassword(), ex.ToString());
    }

    [SqlServerFact]
    public async Task SQL_Server_open_with_a_wrong_password_names_the_login_failure_and_not_the_password()
    {
        string wrong = new SqlConnectionStringBuilder(TestDatabases.SqlServerConnectionString()) { Password = WrongPassword }.ConnectionString;
        var opener = new ConnectionOpener(ConnectionFixtures.Config(null));
        var spec = ConnectionFixtures.Spec("mssql", KnownProviders.SqlServer, wrong);

        var ex = await Assert.ThrowsAsync<DbxException>(() => opener.OpenAsync(spec, CancellationToken.None));

        Assert.Contains("Login failed for user", ex.Message, StringComparison.Ordinal);
        Assert.StartsWith("connection 'mssql': ", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(WrongPassword, ex.ToString());
        Assert.DoesNotContain(TestDatabases.SqlServerPassword(), ex.ToString());
    }

    [PostgresFact]
    public async Task PostgreSQL_open_takes_the_username_and_password_from_one_secret()
    {
        var fetcher = new FakeSecretFetcher();
        fetcher.SetCurrent(ConnectionFixtures.SecretArn, ConnectionFixtures.LoginVersion("v1", TestDatabases.PostgresPassword()));
        var cs = $"Host={TestDatabases.PostgresHost};Database={TestDatabases.Database};Username={ConnectionFixtures.UsernamePlaceholder};Password={ConnectionFixtures.PasswordPlaceholder}";
        var opener = new ConnectionOpener(ConnectionFixtures.Config("us-east-1"), fetcher);
        var spec = ConnectionFixtures.Spec("pg", KnownProviders.PostgreSql, cs);

        await using OpenedConnection opened = await opener.OpenAsync(spec, CancellationToken.None);

        Assert.Equal(1, await SelectOneAsync(opened));
        Assert.Equal(1, fetcher.CallCount);
    }

    [SqlServerFact]
    public async Task SQL_Server_open_takes_the_username_and_password_from_one_secret()
    {
        var fetcher = new FakeSecretFetcher();
        fetcher.SetCurrent(ConnectionFixtures.SecretArn, ConnectionFixtures.LoginVersion("v1", TestDatabases.SqlServerPassword()));
        var cs = $"Data Source={TestDatabases.SqlServerHost};Initial Catalog={TestDatabases.Database};User ID={ConnectionFixtures.UsernamePlaceholder};Password={ConnectionFixtures.PasswordPlaceholder};Encrypt=true;TrustServerCertificate=true";
        var opener = new ConnectionOpener(ConnectionFixtures.Config("us-east-1"), fetcher);
        var spec = ConnectionFixtures.Spec("mssql", KnownProviders.SqlServer, cs);

        await using OpenedConnection opened = await opener.OpenAsync(spec, CancellationToken.None);

        Assert.Equal(1, await SelectOneAsync(opened));
        Assert.Equal(1, fetcher.CallCount);
    }

    [PostgresFact]
    public async Task PostgreSQL_open_retries_once_with_a_rotated_secret()
    {
        // The first fetch returns the old (wrong) password; the clock moves past the refresh interval during that fetch, so the
        // retry after the login failure is allowed to fetch again and finds version v2.
        var clock = new FakeClock();
        var fetcher = new FakeSecretFetcher();
        fetcher.Enqueue(ConnectionFixtures.LoginVersion("v1", WrongPassword));
        fetcher.SetCurrent(ConnectionFixtures.SecretArn, ConnectionFixtures.LoginVersion("v2", TestDatabases.PostgresPassword()));
        fetcher.OnFetch = (callNumber, _) =>
        {
            if (callNumber == 1)
                clock.Advance(TimeSpan.FromSeconds(31));
        };
        var opener = new ConnectionOpener(ConnectionFixtures.Config("us-east-1"), fetcher, () => clock.Now);
        var spec = ConnectionFixtures.Spec("pg", KnownProviders.PostgreSql, RotatingPostgresString());

        await using OpenedConnection opened = await opener.OpenAsync(spec, CancellationToken.None);

        Assert.Equal(1, await SelectOneAsync(opened));
        Assert.Equal(2, fetcher.CallCount);
    }

    [SqlServerFact]
    public async Task SQL_Server_open_retries_once_with_a_rotated_secret()
    {
        var clock = new FakeClock();
        var fetcher = new FakeSecretFetcher();
        fetcher.Enqueue(ConnectionFixtures.LoginVersion("v1", WrongPassword));
        fetcher.SetCurrent(ConnectionFixtures.SecretArn, ConnectionFixtures.LoginVersion("v2", TestDatabases.SqlServerPassword()));
        fetcher.OnFetch = (callNumber, _) =>
        {
            if (callNumber == 1)
                clock.Advance(TimeSpan.FromSeconds(31));
        };
        var opener = new ConnectionOpener(ConnectionFixtures.Config("us-east-1"), fetcher, () => clock.Now);
        var spec = ConnectionFixtures.Spec("mssql", KnownProviders.SqlServer, RotatingSqlServerString());

        await using OpenedConnection opened = await opener.OpenAsync(spec, CancellationToken.None);

        Assert.Equal(1, await SelectOneAsync(opened));
        Assert.Equal(2, fetcher.CallCount);
    }

    [PostgresFact]
    public async Task PostgreSQL_open_does_not_refetch_within_the_refresh_interval()
    {
        // The clock does not move, so the re-fetch after the login failure is throttled: one fetch, and the login error.
        var clock = new FakeClock();
        var fetcher = new FakeSecretFetcher();
        fetcher.Enqueue(ConnectionFixtures.LoginVersion("v1", WrongPassword));
        fetcher.SetCurrent(ConnectionFixtures.SecretArn, ConnectionFixtures.LoginVersion("v2", TestDatabases.PostgresPassword()));
        var opener = new ConnectionOpener(ConnectionFixtures.Config("us-east-1"), fetcher, () => clock.Now);
        var spec = ConnectionFixtures.Spec("pg", KnownProviders.PostgreSql, RotatingPostgresString());

        var ex = await Assert.ThrowsAsync<DbxException>(() => opener.OpenAsync(spec, CancellationToken.None));

        Assert.Contains("password authentication failed", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(WrongPassword, ex.ToString());
        Assert.Equal(1, fetcher.CallCount);
    }

    [SqlServerFact]
    public async Task SQL_Server_open_does_not_refetch_within_the_refresh_interval()
    {
        var clock = new FakeClock();
        var fetcher = new FakeSecretFetcher();
        fetcher.Enqueue(ConnectionFixtures.LoginVersion("v1", WrongPassword));
        fetcher.SetCurrent(ConnectionFixtures.SecretArn, ConnectionFixtures.LoginVersion("v2", TestDatabases.SqlServerPassword()));
        var opener = new ConnectionOpener(ConnectionFixtures.Config("us-east-1"), fetcher, () => clock.Now);
        var spec = ConnectionFixtures.Spec("mssql", KnownProviders.SqlServer, RotatingSqlServerString());

        var ex = await Assert.ThrowsAsync<DbxException>(() => opener.OpenAsync(spec, CancellationToken.None));

        Assert.Contains("Login failed for user", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(WrongPassword, ex.ToString());
        Assert.Equal(1, fetcher.CallCount);
    }

    [Fact]
    public async Task PostgreSQL_open_cancelled_during_connect_throws_OperationCanceledException_promptly()
    {
        // 10.255.255.1 is not routable, so the connect hangs until it times out (30 s) or is cancelled. The bound of 5 s after
        // the cancel is generous on purpose. No database is needed.
        string cs = new NpgsqlConnectionStringBuilder { Host = "10.255.255.1", Database = TestDatabases.Database, Username = TestDatabases.Login, Password = "unused", Timeout = 30 }.ConnectionString;
        var opener = new ConnectionOpener(ConnectionFixtures.Config(null));
        var spec = ConnectionFixtures.Spec("pg", KnownProviders.PostgreSql, cs);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<OperationCanceledException>(() => opener.OpenAsync(spec, cts.Token));

        stopwatch.Stop();
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"Cancelled open took {stopwatch.Elapsed}.");
    }

    [Fact]
    public async Task SQL_Server_open_cancelled_during_connect_throws_OperationCanceledException_promptly()
    {
        string cs = new SqlConnectionStringBuilder { DataSource = "10.255.255.1", InitialCatalog = TestDatabases.Database, UserID = TestDatabases.Login, Password = "unused", ConnectTimeout = 30, Encrypt = true, TrustServerCertificate = true }.ConnectionString;
        var opener = new ConnectionOpener(ConnectionFixtures.Config(null));
        var spec = ConnectionFixtures.Spec("mssql", KnownProviders.SqlServer, cs);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var stopwatch = Stopwatch.StartNew();

        // SqlClient reports the cancel as TaskCanceledException, which is an OperationCanceledException.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opener.OpenAsync(spec, cts.Token));

        stopwatch.Stop();
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"Cancelled open took {stopwatch.Elapsed}.");
    }

    // Connection strings whose login comes from the test secret; the fetcher decides which password version is read.
    private static string RotatingPostgresString() =>
        $"Host={TestDatabases.PostgresHost};Database={TestDatabases.Database};Username={ConnectionFixtures.UsernamePlaceholder};Password={ConnectionFixtures.PasswordPlaceholder}";

    private static string RotatingSqlServerString() =>
        $"Data Source={TestDatabases.SqlServerHost};Initial Catalog={TestDatabases.Database};User ID={ConnectionFixtures.UsernamePlaceholder};Password={ConnectionFixtures.PasswordPlaceholder};Encrypt=true;TrustServerCertificate=true";

    private static async Task<OpenedConnection> OpenPlainAsync(ProviderInfo provider, string connectionString)
    {
        var spec = ConnectionFixtures.Spec(provider.DisplayName, provider, connectionString);
        return await new ConnectionOpener(ConnectionFixtures.Config(null)).OpenAsync(spec, CancellationToken.None);
    }

    private static async Task<int> SelectOneAsync(OpenedConnection opened)
    {
        await using var command = opened.Connection.CreateCommand();
        command.CommandText = "select 1";
        object? value = await command.ExecuteScalarAsync();
        return Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
    }
}
