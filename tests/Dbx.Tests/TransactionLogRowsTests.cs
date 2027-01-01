using Dbx.Core.TransactionLogs;
using Dbx.Tui;
using Shared.Tui;
using Shared.Tui.Files;
using Shared.Tui.Grid;
using Terminal.Gui.Drawing;
using static Dbx.Tests.LogFixtures;

namespace Dbx.Tests;

/// <summary>The pure texts, colours and rows of the Transaction logs tab.</summary>
public sealed class TransactionLogRowsTests
{
    private static readonly Color Black = new(0, 0, 0);
    private static readonly Color White = new(0xFF, 0xFF, 0xFF);

    private static string[] Texts(TransactionLogRow row) => TransactionLogRows.Cells(row).Select(cell => cell.Text).ToArray();

    // A label and its value in the column of the details: the labels are 20 columns wide.
    private static string Line(string label, string value) => label.PadRight(20) + value;

    [Fact]
    public void The_cells_of_a_row_have_the_mark_sizes_backups_wait_and_status()
    {
        Assert.Equal(["", "Database", "Recovery", "Log size", "Used", "Log backups", "Waiting for", "Status"], TransactionLogRows.Headers);
        Assert.Equal(["☑", "sales", "FULL", "48.2 GB", "1.0 GB", "in use", "LOG_BACKUP", ""], Texts(new(Sales, true, null)));
        Assert.Equal(["☐", "hr", "SIMPLE", "6.0 GB", "12.0 MB", "-", "", ""], Texts(new(Hr, false, null)));
        Assert.Equal(["", "archive", "BULK_LOGGED", "1.0 GB", "5.0 MB", "unknown", "", "read-only"], Texts(new(Archive, false, null)));
        Assert.Equal(["", "broken", "SIMPLE", "?", "?", "-", "", "the database is OFFLINE"], Texts(new(Broken, false, null)));
        Assert.Equal("none", Texts(new(Database("x", 1, RecoveryModel.Full), false, null))[5]);
        Assert.Equal(GridCellStyle.Dim, TransactionLogRows.Cells(new(Hr, false, null))[5].Style);
        Assert.Equal(GridCellStyle.Dim, TransactionLogRows.Cells(new(Archive, false, null))[TransactionLogRows.StatusColumn].Style);
    }

    [Theory]
    [InlineData(0, 0x61, 0xAF, 0xEF, 0x1F, 0x5F, 0xA8)]
    [InlineData(1, 0xA6, 0xCF, 0xA4, 0x2B, 0x66, 0x33)]
    [InlineData(2, 0xC6, 0xA0, 0xE8, 0x7A, 0x3F, 0xA8)]
    public void Each_recovery_model_has_its_own_colour_bright_on_dark_and_dark_on_light(int model, int r1, int g1, int b1, int r2, int g2, int b2)
    {
        TransactionLogInfo info = model switch
        {
            0 => Database("full", MB, RecoveryModel.Full),
            1 => Database("simple", MB, RecoveryModel.Simple),
            _ => Database("bulk", MB, RecoveryModel.BulkLogged),
        };
        TextTone tone = TransactionLogRows.Cells(new(info, false, null))[2].Tone!;

        Assert.Equal(new Color(r1, g1, b1), tone.On(Black));
        Assert.Equal(new Color(r2, g2, b2), tone.On(White));
    }

    [Theory]
    [InlineData("in use", 0xFF, 0x9F, 0x43, 0xB8, 0x50, 0x00)]
    [InlineData("none", 0x56, 0xB6, 0xC2, 0x0F, 0x6B, 0x75)]
    [InlineData("unknown", 0xE8, 0x7B, 0x7B, 0xA0, 0x1C, 0x1C)]
    public void Each_log_backup_value_has_its_own_colour(string value, int r1, int g1, int b1, int r2, int g2, int b2)
    {
        TransactionLogInfo info = value switch
        {
            "in use" => Sales,
            "none" => Database("x", MB, RecoveryModel.Full),
            _ => Archive,
        };
        TextTone tone = TransactionLogRows.Cells(new(info, false, null))[5].Tone!;

        Assert.Equal(value, TransactionLogRows.Cells(new(info, false, null))[5].Text);
        Assert.Equal(new Color(r1, g1, b1), tone.On(Black));
        Assert.Equal(new Color(r2, g2, b2), tone.On(White));
    }

    [Fact]
    public void A_simple_model_is_dim_and_the_sizes_have_their_size_colours_while_an_unknown_size_is_plain()
    {
        Assert.Same(TextTone.Dim, TransactionLogRows.Cells(new(Hr, false, null))[5].Tone);
        Assert.Equal(SizeColors.Of(Sales.TotalBytes!.Value), TransactionLogRows.Cells(new(Sales, false, null))[3].Tone!.On(Black));
        Assert.Null(TransactionLogRows.Cells(new(Broken, false, null))[3].Tone);
        Assert.Same(TextTone.Name, TransactionLogRows.Cells(new(Sales, false, null))[1].Tone);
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
        Assert.Equal("a log backup chain has started since; truncate it again", Text(new(TruncateKind.ChainInUse)));
        Assert.Equal("failed: disk full", Text(new(TruncateKind.Failed, Message: "disk full")));
        Assert.Equal("stopped", Text(new(TruncateKind.Cancelled)));
    }

    [Fact]
    public void Each_result_has_the_colour_of_its_outcome_and_a_running_one_the_label_colour_without_bold()
    {
        Assert.Same(TextTone.Good, TransactionLogRows.ResultOf(new(TruncateKind.Truncated, GB, MB)).Shade);
        Assert.Same(TextTone.Error, TransactionLogRows.ResultOf(new(TruncateKind.Failed, Message: "boom")).Shade);
        Assert.Same(TextTone.Warning, TransactionLogRows.ResultOf(new(TruncateKind.NotTruncated, Message: "x")).Shade);
        Assert.Same(TextTone.Error, TransactionLogRows.FailedResult("boom").Shade);

        TransactionLogCell cell = TransactionLogRows.Cells(new(Hr, false, TransactionLogResult.Running))[TransactionLogRows.StatusColumn];
        Assert.Equal("truncating…", cell.Text);
        Assert.Same(TransactionLogResult.RunningTone, cell.Tone);
        Assert.False(TransactionLogResult.RunningTone.Bold);
    }

    [Theory]
    [InlineData(TruncateKind.Truncated, "2.0 GB → 1.0 GB")]
    [InlineData(TruncateKind.Failed, "failed: boom")]
    [InlineData(TruncateKind.Cancelled, "stopped")]
    public void A_statement_to_run_starts_the_result_of_every_kind_and_stands_out(TruncateKind kind, string rest)
    {
        var outcome = new TruncateOutcome(kind, 2 * GB, GB, Message: "boom", RestoreStatement: "ALTER DATABASE [hr] SET RECOVERY FULL;");
        var row = new TransactionLogRow(Hr, false, TransactionLogRows.ResultOf(outcome));

        TransactionLogCell cell = TransactionLogRows.Cells(row)[TransactionLogRows.StatusColumn];
        Assert.Equal("recovery model not set back, run: ALTER DATABASE [hr] SET RECOVERY FULL; · " + rest, cell.Text);
        Assert.Equal(GridCellStyle.Edited, cell.Style);
    }

    [Fact]
    public void A_recovery_model_that_stays_unrestored_shows_its_statement_when_no_result_is_there()
    {
        var row = new TransactionLogRow(Hr, false, null, new TransactionLogRestore("ALTER DATABASE [hr] SET RECOVERY FULL;", RecoveryModel.Full));

        TransactionLogCell cell = TransactionLogRows.Cells(row)[TransactionLogRows.StatusColumn];
        Assert.Equal("recovery model not set back, run: ALTER DATABASE [hr] SET RECOVERY FULL;", cell.Text);
        Assert.Equal(GridCellStyle.Edited, cell.Style);
        Assert.Null(cell.Tone); // The grid's own text colour, which reads on the edited background.
    }

    [Fact]
    public void The_question_names_the_databases_the_total_and_the_chain_paragraph_is_apart()
    {
        Assert.Equal("Truncate the transaction log of hr (6.0 GB)?", TransactionLogRows.ConfirmQuestion([Hr]));
        Assert.Null(TransactionLogRows.ConfirmChain([Hr]));
        Assert.Equal("Truncate the transaction logs of sales and hr (54.2 GB in total)?", TransactionLogRows.ConfirmQuestion([Sales, Hr]));
        Assert.Equal(
            "The recovery model of sales is set to SIMPLE and back, which ends the chain of log backups. "
            + "There is no point-in-time restore from then until the next full or differential backup.",
            TransactionLogRows.ConfirmChain([Sales, Hr]));
        Assert.Equal("Truncate the transaction logs of sales, hr and archive (55.2 GB in total)?", TransactionLogRows.ConfirmQuestion([Sales, Hr, Archive]));
        Assert.Equal(
            "The recovery models of sales and archive are set to SIMPLE and back, which ends their chains of log backups. "
            + "There is no point-in-time restore from then until the next full or differential backup.",
            TransactionLogRows.ConfirmChain([Sales, Hr, Archive]));
    }

    [Fact]
    public void A_long_list_of_names_is_cut_after_ten_in_each_paragraph()
    {
        TransactionLogInfo[] targets = Enumerable.Range(1, 13)
            .Select(i => Database("d" + i, MB, RecoveryModel.Full, LogBackupChain.InUse)).ToArray();

        Assert.Equal(
            "Truncate the transaction logs of d1, d2, d3, d4, d5, d6, d7, d8, d9, d10 and 3 more (13.0 MB in total)?",
            TransactionLogRows.ConfirmQuestion(targets));
        Assert.StartsWith(
            "The recovery models of d1, d2, d3, d4, d5, d6, d7, d8, d9, d10 and 3 more are set",
            TransactionLogRows.ConfirmChain(targets), StringComparison.Ordinal);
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
    public void The_results_list_each_database_in_the_order_of_the_run_with_the_statement_and_the_chain_paragraph()
    {
        var sales = new TruncateOutcome(TruncateKind.Truncated, Sales.TotalBytes, 8 * MB, ChainBroken: true);
        var ops = new TruncateOutcome(TruncateKind.Failed, Message: "boom", RestoreStatement: "ALTER DATABASE [ops] SET RECOVERY FULL;");
        var hr = new TruncateOutcome(TruncateKind.NotTruncated, Message: "the log files did not get smaller");

        StyledText text = TransactionLogRows.Results(
            "Summary.",
            [("sales", TransactionLogRows.ResultOf(sales)), ("hr", TransactionLogRows.ResultOf(hr)), ("ops", TransactionLogRows.ResultOf(ops)), ("archive", null)],
            statements: true);

        // The names are in a column as wide as the longest name and two spaces more.
        Assert.Equal(
            "Summary.\n\n"
            + "The recovery model could not be set back. Run:\nALTER DATABASE [ops] SET RECOVERY FULL;\n\n"
            + "sales    48.2 GB → 8.0 MB\n"
            + "hr       the log files did not get smaller\n"
            + "ops      failed: boom\n"
            + "archive  not started\n"
            + "\nA full or differential backup is needed before log backups work again: sales.",
            text.Text);
        Assert.Same(TextTone.Error, text.SpanAt(text.Text.IndexOf("The recovery model", StringComparison.Ordinal))!.Value.Tone);
        Assert.Same(TextTone.Dim, text.SpanAt(text.Text.IndexOf("not started", StringComparison.Ordinal))!.Value.Tone);
        Assert.Same(TextTone.Warning, text.SpanAt(text.Text.IndexOf("A full", StringComparison.Ordinal))!.Value.Tone);
    }

    [Fact]
    public void The_results_leave_out_the_statements_when_a_dialog_has_shown_them()
    {
        var ops = new TruncateOutcome(TruncateKind.Failed, Message: "boom", RestoreStatement: "ALTER DATABASE [ops] SET RECOVERY FULL;");

        string text = TransactionLogRows.Results("Summary.", [("ops", TransactionLogRows.ResultOf(ops))], statements: false).Text;

        Assert.Equal("Summary.\n\nops  failed: boom", text);
    }

    [Fact]
    public void A_long_message_is_wrapped_to_the_width_and_indented_and_each_line_break_starts_a_line()
    {
        var wide = new TruncateOutcome(TruncateKind.NotTruncated, Message: new string('x', 120));
        var lines = new TruncateOutcome(TruncateKind.NotTruncated, Message: "first\nsecond");

        // The name column of "hr" is four columns, so a message has 96 columns after it.
        Assert.Equal(
            "Summary.\n\nhr  " + new string('x', 96) + "\n    " + new string('x', 24),
            TransactionLogRows.Results("Summary.", [("hr", TransactionLogRows.ResultOf(wide))], statements: true).Text);
        Assert.Equal(
            "Summary.\n\nhr  first\n    second",
            TransactionLogRows.Results("Summary.", [("hr", TransactionLogRows.ResultOf(lines))], statements: true).Text);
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
    public void The_details_have_the_labels_in_one_column_and_no_result_of_the_last_run()
    {
        var outcome = new TruncateOutcome(TruncateKind.Truncated, Sales.TotalBytes, 8 * MB, ChainBroken: true);

        StyledText details = TransactionLogRows.Details(new(Sales, false, TransactionLogRows.ResultOf(outcome)));

        Assert.Equal(
            Line("Database", "sales") + "\n"
            + Line("Recovery model", "FULL") + "\n"
            + Line("Log size", "48.2 GB") + "\n"
            + Line("Used", "1.0 GB") + "\n"
            + Line("Log backups", "in use") + "\n"
            + Line("Waiting for", "LOG_BACKUP"),
            details.Text);
        Assert.Same(TextTone.Name, details.SpanAt(details.Text.IndexOf("sales", StringComparison.Ordinal))!.Value.Tone);
    }

    [Fact]
    public void The_details_give_the_reason_in_the_warning_colour_and_a_statement_to_run_after_a_blank_row()
    {
        StyledText archive = TransactionLogRows.Details(new(Archive, false, null));
        Assert.Contains(Line("Cannot be truncated", "read-only"), archive.Text, StringComparison.Ordinal);
        Assert.Same(TextTone.Warning, archive.SpanAt(archive.Text.IndexOf("read-only", StringComparison.Ordinal))!.Value.Tone);

        StyledText hr = TransactionLogRows.Details(new(Hr, false, null, new TransactionLogRestore("ALTER DATABASE [hr] SET RECOVERY FULL;", RecoveryModel.Full)));
        Assert.Contains(Line("Waiting for", "nothing"), hr.Text, StringComparison.Ordinal);
        Assert.Same(TextTone.Dim, hr.SpanAt(hr.Text.IndexOf("nothing", StringComparison.Ordinal))!.Value.Tone);
        Assert.EndsWith(
            "\n\nThe recovery model could not be set back. Run:\nALTER DATABASE [hr] SET RECOVERY FULL;",
            hr.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Result", hr.Text, StringComparison.Ordinal);
    }
}
