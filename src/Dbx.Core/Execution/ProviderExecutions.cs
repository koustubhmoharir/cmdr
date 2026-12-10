using System.Data.Common;
using Dbx.Core.Providers;

namespace Dbx.Core.Execution;

/// <summary>Chooses the <see cref="IProviderExecution"/> of a provider.</summary>
internal static class ProviderExecutions
{
    private static readonly IProviderExecution SqlServer = new SqlServerExecution();
    private static readonly IProviderExecution PostgreSql = new PostgresExecution();
    private static readonly IProviderExecution Plain = new PlainExecution();

    /// <summary>The execution of a provider; a provider without its own implementation reports nothing beyond the common surface.</summary>
    /// <param name="provider">The provider of the connection.</param>
    public static IProviderExecution For(ProviderInfo provider) => provider.InvariantName switch
    {
        "Microsoft.Data.SqlClient" => SqlServer,
        "Npgsql" => PostgreSql,
        _ => Plain,
    };

    // A provider with no implementation: no server messages, no per-statement counts, no error position.
    private sealed class PlainExecution : IProviderExecution
    {
        public IDisposable SubscribeMessages(DbConnection connection, Action<string> onInfo) => ActionDisposable.Nothing;

        public IDisposable SubscribeStatementCounts(DbCommand command, Action<long> onCount) => ActionDisposable.Nothing;

        public void ReportStatementCounts(DbDataReader reader, Action<long> onCount)
        {
        }

        public int? ErrorLine(DbException exception, string sentText) => null;

        public int? ServerSessionId(DbConnection connection) => null;
    }
}
