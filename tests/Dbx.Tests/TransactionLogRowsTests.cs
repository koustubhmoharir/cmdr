using Dbx.Core.TransactionLogs;
using Dbx.Tui;
using Shared.Tui.Grid;
using static Dbx.Tests.LogFixtures;

namespace Dbx.Tests;

/// <summary>The pure texts and rows of the Transaction logs tab.</summary>
public sealed class TransactionLogRowsTests
{
    private static string[] Texts(TransactionLogRow row) => TransactionLogRows.Cells(row).Select(cell => cell.Text).ToArray();

    [Fact]
    public void The_cells_of_a_row_have_the_mark_sizes_backups_wait_and_reason()
    {
        Assert.Equal(["", "Database", "Recovery", "Log size", "Used", "Log backups", "Waiting for", "Result"], TransactionLogRows.Headers);
        Assert.Equal(["☑", "sales", "FULL", "48.2 GB", "1.0 GB", "in use", "LOG_BACKUP", ""], Texts(new(Sales, true, null)));
        Assert.Equal(["☐", "hr", "SIMPLE", "6.0 GB", "12.0 MB", "-", "", ""], Texts(new(Hr, false, null)));
        Assert.Equal(["", "archive", "BULK_LOGGED", "1.0 GB", "5.0 MB", "unknown", "", "read-only"], Texts(new(Archive, false, null)));
        Assert.Equal(["", "broken", "SIMPLE", "?", "?", "-", "", "the database is OFFLINE"], Texts(new(Broken, false, null)));
        Assert.Equal("none", Texts(new(Database("x", 1, RecoveryModel.Full), false, null))[5]);
        Assert.Equal(GridCellStyle.Dim, TransactionLogRows.Cells(new(Hr, false, null))[5].Style);
        Assert.Equal(GridCellStyle.Dim, TransactionLogRows.Cells(new(Archive, false, null))[7].Style);
    }

    [Fact]
    public void The_largest_log_comes_first_unknown_sizes_last_then_by_name()
    {
        TransactionLogInfo[] databases = [Database("z", null), Database("b", 5), Database("c", 9), Database("a", 5), Database("d", null)];

        Assert.Equal(["c", "a", "b", "d", "z"], TransactionLogRows.Sort(databases).Select(info => info.Database));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("SAL db", true)]
    [InlineData("db sales", true)]
    [InlineData("sales x", false)]
    public void Every_word_of_the_filter_is_in_the_name_ignoring_case(string filter, bool matches)
    {
        Assert.Equal(matches, TransactionLogRows.Matches("Sales_Db", filter));
    }

    [Fact]
    public void The_result_says_how_each_kind_ended()
    {
        static string Text(TruncateOutcome outcome) => TransactionLogRows.ResultOf(outcome).Text;

        Assert.Equal("48.2 GB → 8.0 MB", Text(new(TruncateKind.Truncated, Sales.TotalBytes, 8 * MB, "ignored")));
        Assert.Equal("the log files did not get smaller", Text(new(TruncateKind.NotTruncated, Message: "the log files did not get smaller")));
        Assert.Equal(
            "the log files did not get smaller, held by ACTIVE_TRANSACTION",
            Text(new(TruncateKind.NotTruncated, Message: "the log files did not get smaller", ReuseWait: "ACTIVE_TRANSACTION")));
        Assert.Equal("a log backup chain has started since; press F5 again", Text(new(TruncateKind.ChainInUse)));
        Assert.Equal("failed: disk full", Text(new(TruncateKind.Failed, Message: "disk full")));
        Assert.Equal("stopped", Text(new(TruncateKind.Cancelled)));
    }

    [Theory]
    [InlineData(TruncateKind.Truncated, "2.0 GB → 1.0 GB")]
    [InlineData(TruncateKind.Failed, "failed: boom")]
    [InlineData(TruncateKind.Cancelled, "stopped")]
    public void A_statement_to_run_starts_the_result_of_every_kind_and_stands_out(TruncateKind kind, string rest)
    {
        var outcome = new TruncateOutcome(kind, 2 * GB, GB, Message: "boom", RestoreStatement: "ALTER DATABASE [hr] SET RECOVERY FULL;");
        var row = new TransactionLogRow(Hr, false, TransactionLogRows.ResultOf(outcome));

        TransactionLogCell cell = TransactionLogRows.Cells(row)[TransactionLogRows.ResultColumn];
        Assert.Equal("recovery model not set back, run: ALTER DATABASE [hr] SET RECOVERY FULL; · " + rest, cell.Text);
        Assert.Equal(GridCellStyle.Edited, cell.Style);
    }

    [Fact]
    public void The_question_names_the_databases_the_total_and_those_whose_chain_ends()
    {
        Assert.Equal("Truncate the transaction log of hr (6.0 GB)?", TransactionLogRows.ConfirmMessage([Hr]));
        Assert.Equal(
            "Truncate the transaction logs of sales and hr (54.2 GB in total)?\n\n"
            + "The recovery model of sales is set to SIMPLE and back, which ends the chain of log backups. "
            + "There is no point-in-time restore from then until the next full or differential backup.",
            TransactionLogRows.ConfirmMessage([Sales, Hr]));
        Assert.Equal(
            "Truncate the transaction logs of sales, hr and archive (55.2 GB in total)?\n\n"
            + "The recovery models of sales and archive are set to SIMPLE and back, which ends their chains of log backups. "
            + "There is no point-in-time restore from then until the next full or differential backup.",
            TransactionLogRows.ConfirmMessage([Sales, Hr, Archive]));
    }

    [Fact]
    public void A_long_list_of_names_is_cut_after_ten_in_each_paragraph()
    {
        TransactionLogInfo[] targets = Enumerable.Range(1, 13)
            .Select(i => Database("d" + i, MB, RecoveryModel.Full, LogBackupChain.InUse)).ToArray();

        string[] paragraphs = TransactionLogRows.ConfirmMessage(targets).Split("\n\n");

        Assert.Equal("Truncate the transaction logs of d1, d2, d3, d4, d5, d6, d7, d8, d9, d10 and 3 more (13.0 MB in total)?", paragraphs[0]);
        Assert.StartsWith("The recovery models of d1, d2, d3, d4, d5, d6, d7, d8, d9, d10 and 3 more are set", paragraphs[1], StringComparison.Ordinal);
    }

    [Fact]
    public void The_summary_counts_what_happened()
    {
        Assert.Equal("3 truncated, 51.0 GB freed", TransactionLogRows.Summary(new(3, 51 * GB)));
        Assert.Equal("3 truncated, 51.0 GB freed, 1 failed", TransactionLogRows.Summary(new(3, 51 * GB, Failed: 1)));
        Assert.Equal(
            "0 truncated, 1 not truncated, 1 failed, 1 stopped, 2 not started, 1 recovery model not set back",
            TransactionLogRows.Summary(new(NotTruncated: 1, Failed: 1, Stopped: 1, NotStarted: 2, NotSetBack: 1)));
    }

    [Fact]
    public void The_status_counts_the_marks_the_logs_and_the_databases()
    {
        var updated = new DateTimeOffset(2027, 1, 2, 9, 5, 7, TimeSpan.Zero);
        string time = updated.ToLocalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(
            $"2 marked · 54.2 GB of logs · 12 databases · updated {time}",
            TransactionLogRows.StatusText(new(2, 0, Sales.TotalBytes!.Value + Hr.TotalBytes!.Value, 12, updated, false, null, null, null)));
        Assert.Equal(
            $"boom · note · truncating a (1 of 2) · 2 marked (1 hidden) · 1.0 GB of logs · 1 database · updated {time} · refreshing…",
            TransactionLogRows.StatusText(new(2, 1, GB, 1, updated, true, "truncating a (1 of 2)", "note", "boom")));
        Assert.Equal("Loading databases", TransactionLogRows.StatusText(new(0, 0, 0, 0, null, true, null, null, null)));
        Assert.Equal("boom · Databases not loaded", TransactionLogRows.StatusText(new(0, 0, 0, 0, null, false, null, null, "boom")));
    }

    [Fact]
    public void The_details_say_that_a_backup_is_needed_after_a_broken_chain()
    {
        var outcome = new TruncateOutcome(TruncateKind.Truncated, Sales.TotalBytes, 8 * MB, ChainBroken: true);

        Assert.Equal(
            "Database: sales\nRecovery model: FULL\nLog size: 48.2 GB\nUsed: 1.0 GB\nLog backups: in use\nWaiting for: LOG_BACKUP"
            + "\n\nResult: 48.2 GB → 8.0 MB"
            + "\n\nA full or differential backup is needed before log backups work again.",
            TransactionLogRows.Details(new(Sales, false, TransactionLogRows.ResultOf(outcome))));
    }

    [Fact]
    public void The_details_have_the_whole_message_the_statement_and_the_reason()
    {
        var outcome = new TruncateOutcome(
            TruncateKind.Failed, Message: "line 1\nline 2", ChainBroken: true, RestoreStatement: "ALTER DATABASE [hr] SET RECOVERY FULL;");

        string details = TransactionLogRows.Details(new(Hr, false, TransactionLogRows.ResultOf(outcome)));

        Assert.Contains("\nMessage: line 1\nline 2", details, StringComparison.Ordinal);
        Assert.EndsWith(
            "Run:\nALTER DATABASE [hr] SET RECOVERY FULL;\nAfter that, a full or differential backup is needed before log backups work again.",
            details, StringComparison.Ordinal);
        Assert.Contains("Cannot be truncated: read-only", TransactionLogRows.Details(new(Archive, false, null)), StringComparison.Ordinal);
    }
}
