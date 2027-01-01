using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Providers;
using Dbx.Core.Tests.Activity;
using Dbx.Core.Tests.Connections;
using Dbx.Core.TransactionLogs;
using Microsoft.Data.SqlClient;

namespace Dbx.Core.Tests.TransactionLogs;

/// <summary>
/// The transaction logs on the dedicated <c>dbx_tests</c> database, which is in FULL recovery with no log backup chain, and is left so
/// by every test. The tests are in one class so that they never run in parallel. No other database is changed.
/// </summary>
public sealed class SqlServerTransactionLogIntegrationTests
{
    private static readonly CancellationToken NoCancel = CancellationToken.None;

    [SqlServerFact]
    public async Task The_load_lists_the_test_database_with_its_sizes_and_no_system_database()
    {
        IReadOnlyList<TransactionLogInfo> logs = await Loader().LoadAsync(Spec(), NoCancel);

        TransactionLogInfo own = Assert.Single(logs, log => log.Database == TestDatabases.Database);
        Assert.Equal(RecoveryModel.Full, own.RecoveryModel);
        Assert.Equal(LogBackupChain.None, own.Chain);
        Assert.Null(own.Reason);
        Assert.True(own.TotalBytes > 0);
        Assert.InRange(own.UsedBytes!.Value, 1, own.TotalBytes!.Value);
        Assert.DoesNotContain(logs, log => log.Database is "master" or "tempdb" or "model" or "msdb");
    }

    [SqlServerFact]
    public async Task A_database_the_login_cannot_access_has_a_reason_and_no_sizes()
    {
        var inaccessible = new List<string>();
        await using (var connection = await OpenAsync())
        {
            await using var command = new SqlCommand(
                "select name from sys.databases where database_id > 4 and state = 0 and has_dbaccess(name) = 0", connection);
            await using SqlDataReader reader = await command.ExecuteReaderAsync(NoCancel);
            while (await reader.ReadAsync(NoCancel))
            {
                inaccessible.Add(reader.GetString(0));
            }
        }

        IReadOnlyList<TransactionLogInfo> logs = await Loader().LoadAsync(Spec(), NoCancel);

        // The shared test server has the test databases of other projects, which this login cannot enter.
        Assert.NotEmpty(inaccessible);
        Assert.All(inaccessible, name =>
        {
            TransactionLogInfo log = Assert.Single(logs, candidate => candidate.Database == name);
            Assert.Equal("not accessible to this login", log.Reason);
            Assert.Null(log.TotalBytes);
        });
    }

    [SqlServerFact]
    public async Task A_database_that_does_not_exist_is_not_truncated()
    {
        TruncateOutcome outcome = await Loader().TruncateAsync(Spec(), "dbx_none_]'" + Guid.NewGuid().ToString("N"), true, NoCancel);

        Assert.Equal(TruncateKind.NotTruncated, outcome.Kind);
        Assert.Equal("there is no such database", outcome.Message);
    }

    [SqlServerFact]
    public async Task Without_a_chain_a_grown_log_is_shrunk_and_the_model_stays_full()
    {
        string table = NewTable();
        try
        {
            await GrowLogAsync(table);
            TransactionLogInfo grown = await OwnAsync();
            Assert.Equal(LogBackupChain.None, grown.Chain);

            TruncateOutcome outcome = await Loader().TruncateAsync(Spec(), TestDatabases.Database, false, NoCancel);

            Assert.Equal(TruncateKind.Truncated, outcome.Kind);
            Assert.False(outcome.ChainBroken);
            Assert.Null(outcome.RestoreStatement);
            Assert.Equal(grown.TotalBytes, outcome.BeforeBytes);
            Assert.True(outcome.AfterBytes < outcome.BeforeBytes);
            // Smaller than the 8 MB the file was created with, which a shrink target of 0 would stop at.
            Assert.True(outcome.AfterBytes < 8 * 1024 * 1024, $"the log is {outcome.AfterBytes} bytes");
            Assert.Equal(outcome.AfterBytes, (await OwnAsync()).TotalBytes);
            Assert.Equal(RecoveryModel.Full, (await OwnAsync()).RecoveryModel);
        }
        finally
        {
            await CleanUpAsync(table);
        }
    }

    [SqlServerFact]
    public async Task A_chain_is_reported_refused_and_when_allowed_broken_with_the_model_back_at_full()
    {
        string table = NewTable();
        try
        {
            // A full backup is enough to start a chain: the log is then kept until it is backed up.
            await ExecuteAsync($"backup database [{TestDatabases.Database}] to disk = N'NUL'");
            await GrowLogAsync(table);
            TransactionLogInfo chained = await OwnAsync();
            Assert.Equal(LogBackupChain.InUse, chained.Chain);
            Assert.Null(chained.Reason);

            TruncateOutcome refused = await Loader().TruncateAsync(Spec(), TestDatabases.Database, false, NoCancel);

            Assert.Equal(TruncateKind.ChainInUse, refused.Kind);
            Assert.Equal(chained.TotalBytes, (await OwnAsync()).TotalBytes);
            Assert.Equal(LogBackupChain.InUse, (await OwnAsync()).Chain);

            TruncateOutcome outcome = await Loader().TruncateAsync(Spec(), TestDatabases.Database, true, NoCancel);

            Assert.Equal(TruncateKind.Truncated, outcome.Kind);
            Assert.True(outcome.ChainBroken);
            Assert.Null(outcome.RestoreStatement);
            Assert.True(outcome.AfterBytes < 8 * 1024 * 1024, $"the log is {outcome.AfterBytes} bytes");
            TransactionLogInfo after = await OwnAsync();
            Assert.Equal(RecoveryModel.Full, after.RecoveryModel);
            Assert.Equal(LogBackupChain.None, after.Chain);
        }
        finally
        {
            await CleanUpAsync(table);
        }
    }

    private static TransactionLogLoader Loader() => new(new ConnectionOpener(ConnectionFixtures.Config(null)));

    private static ConnectionSpec Spec() =>
        ActivityTestSupport.Spec(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());

    private static async Task<TransactionLogInfo> OwnAsync() =>
        (await Loader().LoadAsync(Spec(), NoCancel)).Single(log => log.Database == TestDatabases.Database);

    private static string NewTable() => "dbx_log_" + Guid.NewGuid().ToString("N");

    // About 16 MB of rows, inserted and deleted, which is more than the log holds after a shrink.
    private static Task GrowLogAsync(string table) => ExecuteAsync(
        $"create table dbo.{table} (filler char(8000) not null); "
        + $"insert into dbo.{table} (filler) select top (2000) 'x' from sys.all_columns as a cross join sys.all_columns as b; "
        + $"delete from dbo.{table}");

    // SIMPLE and back to FULL ends any chain, whatever the test left behind.
    private static async Task CleanUpAsync(string table)
    {
        await ExecuteAsync($"alter database [{TestDatabases.Database}] set recovery simple");
        await ExecuteAsync($"alter database [{TestDatabases.Database}] set recovery full");
        await ExecuteAsync($"drop table if exists dbo.{table}");
    }

    private static async Task<SqlConnection> OpenAsync()
    {
        var connection = new SqlConnection(TestDatabases.SqlServerConnectionString());
        await connection.OpenAsync(NoCancel);
        return connection;
    }

    private static async Task ExecuteAsync(string sql)
    {
        await using SqlConnection connection = await OpenAsync();
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 60 };
        await command.ExecuteNonQueryAsync(NoCancel);
    }
}
