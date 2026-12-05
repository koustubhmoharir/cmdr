using Dbx.Core.Providers;
using Microsoft.Data.SqlClient;
using Npgsql;

namespace Dbx.Core.Tests.Connections;

/// <summary>
/// The dedicated integration test databases: database <c>dbx_tests</c>, login <c>dbx_test</c>, on the PostgreSQL and SQL Server test
/// hosts. The passwords are read from files in the secrets folder, in code only; they are never printed. When a password file is
/// missing the database is not configured and the integration tests are skipped with a reason.
/// </summary>
internal static class TestDatabases
{
    /// <summary>The database every integration test connects to.</summary>
    public const string Database = "dbx_tests";

    /// <summary>The login every integration test connects as.</summary>
    public const string Login = "dbx_test";

    private const string PostgresPasswordFile = "POSTGRES_PASSWORD";
    private const string SqlServerPasswordFile = "SQLSERVER_PASSWORD";

    /// <summary>The secrets folder: <c>DBX_TEST_SECRETS_DIR</c>, or the default for the platform.</summary>
    public static string SecretsDirectory
    {
        get
        {
            string? configured = Environment.GetEnvironmentVariable("DBX_TEST_SECRETS_DIR");
            if (!string.IsNullOrWhiteSpace(configured))
                return configured;
            if (OperatingSystem.IsWindows())
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "secrets", "dbx_tests");
            return "/srv/devshare/config/secrets/dbx_tests";
        }
    }

    /// <summary>The host of the PostgreSQL test database: <c>DBX_TEST_PG_HOST</c>, default <c>postgres</c>.</summary>
    public static string PostgresHost => Environment.GetEnvironmentVariable("DBX_TEST_PG_HOST") is { Length: > 0 } host ? host : "postgres";

    /// <summary>The host of the SQL Server test database: <c>DBX_TEST_MSSQL_HOST</c>, default <c>sqlserver</c>.</summary>
    public static string SqlServerHost => Environment.GetEnvironmentVariable("DBX_TEST_MSSQL_HOST") is { Length: > 0 } host ? host : "sqlserver";

    /// <summary>The path of the PostgreSQL password file.</summary>
    public static string PostgresPasswordPath => Path.Combine(SecretsDirectory, PostgresPasswordFile);

    /// <summary>The path of the SQL Server password file.</summary>
    public static string SqlServerPasswordPath => Path.Combine(SecretsDirectory, SqlServerPasswordFile);

    /// <summary>True when the PostgreSQL password file exists. The network is not contacted.</summary>
    public static bool PostgresAvailable => File.Exists(PostgresPasswordPath);

    /// <summary>True when the SQL Server password file exists. The network is not contacted.</summary>
    public static bool SqlServerAvailable => File.Exists(SqlServerPasswordPath);

    /// <summary>Why the PostgreSQL tests are skipped, or null when they run.</summary>
    public static string? PostgresSkipReason => PostgresAvailable
        ? null
        : $"PostgreSQL test database not configured: {PostgresPasswordPath} not found; run tools/dbx/create-test-databases.ps1";

    /// <summary>Why the SQL Server tests are skipped, or null when they run.</summary>
    public static string? SqlServerSkipReason => SqlServerAvailable
        ? null
        : $"SQL Server test database not configured: {SqlServerPasswordPath} not found; run tools/dbx/create-test-databases.ps1";

    /// <summary>The PostgreSQL password, read from its file. Never print or log it.</summary>
    public static string PostgresPassword() => ReadPassword(PostgresPasswordPath);

    /// <summary>The SQL Server password, read from its file. Never print or log it.</summary>
    public static string SqlServerPassword() => ReadPassword(SqlServerPasswordPath);

    /// <summary>
    /// A PostgreSQL connection string for the test database, built with the Npgsql builder.
    /// </summary>
    /// <param name="host">The host; null uses <see cref="PostgresHost"/>.</param>
    public static string PostgresConnectionString(string? host = null)
    {
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = host ?? PostgresHost,
            Database = Database,
            Username = Login,
            Password = PostgresPassword(),
        };
        return builder.ConnectionString;
    }

    /// <summary>
    /// A SQL Server connection string for the test database, built with the SqlClient builder.
    /// </summary>
    /// <param name="server">The server; null uses <see cref="SqlServerHost"/>.</param>
    public static string SqlServerConnectionString(string? server = null)
    {
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = server ?? SqlServerHost,
            InitialCatalog = Database,
            UserID = Login,
            Password = SqlServerPassword(),
            Encrypt = true,
            TrustServerCertificate = true,
        };
        return builder.ConnectionString;
    }

    /// <summary>The password of a login from a file: the line break at the end is removed, nothing else is.</summary>
    private static string ReadPassword(string path)
    {
        return File.ReadAllText(path).TrimEnd('\r', '\n');
    }
}
