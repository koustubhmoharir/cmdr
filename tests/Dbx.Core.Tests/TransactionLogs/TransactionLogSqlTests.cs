using Dbx.Core.TransactionLogs;

namespace Dbx.Core.Tests.TransactionLogs;

/// <summary>The exact SQL text built for a database, with names that need quoting.</summary>
public sealed class TransactionLogSqlTests
{
    // A name with both characters that matter, and an attempt to end the identifier.
    private const string Nasty = "a]'b]; drop database x; --";

    private const string NastyQuoted = "[a]]'b]]; drop database x; --]";

    [Fact]
    public void A_name_is_bracketed_with_closing_brackets_doubled_and_quotes_left_alone() =>
        Assert.Equal(NastyQuoted, TransactionLogSql.Quote(Nasty));

    [Fact]
    public void The_log_files_query_runs_inside_the_database_with_its_quotes_doubled() =>
        Assert.Equal(
            "exec " + NastyQuoted + ".sys.sp_executesql N'select cast(isnull(is_rolemember(''db_owner''), 0) as int), "
            + "sum(cast(size as bigint)) * 8192, sum(cast(fileproperty(name, ''SpaceUsed'') as bigint)) * 8192 "
            + "from sys.database_files where type = 1'",
            TransactionLogSql.LogFiles(Nasty));

    [Fact]
    public void The_file_ids_checkpoint_and_shrink_run_inside_the_database()
    {
        Assert.Equal(
            "exec " + NastyQuoted + ".sys.sp_executesql N'select file_id from sys.database_files where type = 1 order by file_id'",
            TransactionLogSql.LogFileIds(Nasty));
        Assert.Equal("exec " + NastyQuoted + ".sys.sp_executesql N'checkpoint'", TransactionLogSql.Checkpoint(Nasty));
        Assert.Equal(
            "exec " + NastyQuoted + ".sys.sp_executesql N'dbcc shrinkfile (2, 1) with no_infomsgs'",
            TransactionLogSql.ShrinkFile(Nasty, 2));
    }

    [Theory]
    [InlineData(RecoveryModel.Simple, "SIMPLE")]
    [InlineData(RecoveryModel.BulkLogged, "BULK_LOGGED")]
    [InlineData(RecoveryModel.Full, "FULL")]
    public void The_recovery_model_statement_names_the_database_and_the_model(RecoveryModel model, string keyword) =>
        Assert.Equal("ALTER DATABASE " + NastyQuoted + " SET RECOVERY " + keyword, TransactionLogSql.SetRecovery(Nasty, model));
}
