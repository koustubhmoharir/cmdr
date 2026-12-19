using Dbx.Core.Templates;
using Microsoft.Data.SqlClient;
using Npgsql;
using Oracle.ManagedDataAccess.Client;

namespace Dbx.Core.Providers;

/// <summary>
/// The providers dbx supports. There is no default provider; a connection always names one.
/// </summary>
public static class KnownProviders
{
    /// <summary>SQL Server through <c>Microsoft.Data.SqlClient</c>. <c>PWD</c> is the builder's synonym for <c>Password</c>.</summary>
    public static readonly ProviderInfo SqlServer = new(
        "Microsoft.Data.SqlClient",
        "SQL Server",
        ["Password", "PWD"],
        SqlServerDialect.Instance,
        SqlClientFactory.Instance);

    /// <summary>
    /// PostgreSQL through <c>Npgsql</c>. <c>PWD</c> is a synonym of <c>Password</c> in the Npgsql builder too (found by the tests, which
    /// set each candidate and read the Password property back).
    /// </summary>
    public static readonly ProviderInfo PostgreSql = new(
        "Npgsql",
        "PostgreSQL",
        ["Password", "PWD"],
        PostgresDialect.Instance,
        NpgsqlFactory.Instance);

    /// <summary>Oracle through the managed ODP.NET driver.</summary>
    public static readonly ProviderInfo Oracle = new(
        "Oracle.ManagedDataAccess.Client",
        "Oracle",
        ["Password"],
        OracleDialect.Instance,
        OracleClientFactory.Instance);

    /// <summary>Every known provider, in the order the messages list them.</summary>
    public static readonly IReadOnlyList<ProviderInfo> All = [SqlServer, PostgreSql, Oracle];

    /// <summary>
    /// The provider with the given invariant name, matched ignoring case as SheetKraft does; null when no known provider has it.
    /// </summary>
    /// <param name="name">The invariant name as the configuration file writes it.</param>
    public static ProviderInfo? Find(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        foreach (ProviderInfo provider in All)
        {
            if (string.Equals(provider.InvariantName, name, StringComparison.OrdinalIgnoreCase))
            {
                return provider;
            }
        }

        return null;
    }
}
