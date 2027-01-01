using Dbx.Core.Config;
using Dbx.Core.Providers;
using Dbx.Core.TransactionLogs;
using Dbx.Tui;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Testing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Xunit.Abstractions;
using static Dbx.Tests.LogFixtures;

namespace Dbx.Tests;

/// <summary>
/// The Transaction logs tab in the main window with the fake loader. A script of steps runs against the application's loop (see
/// <see cref="DialogPlayer"/>): a step runs in the window or in a dialog, or waits for a condition, since the truncations run on pool threads.
/// </summary>
[Collection("Terminal GUI")]
public sealed class TransactionLogsViewTests : IDisposable
{
    private const int Height = 24;
    private const string Statement = "ALTER DATABASE [sales] SET RECOVERY FULL;";

    private readonly ITestOutputHelper _output;
    private readonly IApplication _app;
    private readonly FakeTransactionLogLoader _loader = new();
    private readonly List<TransactionLogsView> _views = [];
    private readonly List<string> _written = [];
    private readonly List<string> _messages = [];
    private readonly MainWindow _window;
    private int _width = 140;

    public TransactionLogsViewTests(ITestOutputHelper output)
    {
        _output = output;
        _app = Application.Create();
        _app.Init("ansi");
        _app.Driver!.SetScreenSize(_width, Height);
        string path = Path.Combine(Path.GetTempPath(), "dbx-tests", "dbx.json");
        string connection = "{ \"provider\": \"Microsoft.Data.SqlClient\", \"connectionString\": \"Server=sqlhost;Database=master\" }";
        _window = new MainWindow(
            _app,
            DbxConfigFile.Parse(path, "{ \"connections\": { \"live\": " + connection + " } }"),
            schemas: _ => new FakeSchemaLoader(),
            catalogs: _ => new FakeCatalogLoader(),
            runners: _ => new FakeQueryRunnerFactory(),
            writeRaw: sequence => _written.Add(sequence),
            builtInTabs: Tracked,
            transactionLogs: _ => _loader);
    }

    private TransactionLogsView View => _views[^1];

    private FakeTruncation Truncation(int index) => _loader.Truncations[index];

    private IReadOnlyList<string> Tabs => _window.Workspace.SelectedConnectionTab!.Tabs.Select(tab => tab.Title).ToList();

    [Fact]
    public void The_tab_is_offered_for_SQL_Server_only_after_Sessions()
    {
        Assert.Equal(
            ["Tables and views", "Sessions", "Transaction logs", "Logins and users"],
            BuiltInTabs.For(KnownProviders.SqlServer).Select(definition => definition.Kind.Name));
        Assert.Equal("transaction-logs", BuiltInTabs.TransactionLogs.Id);
        foreach (ProviderInfo provider in new[] { KnownProviders.PostgreSql, KnownProviders.Oracle })
        {
            Assert.DoesNotContain(BuiltInTabs.For(provider), definition => definition.Kind == BuiltInTabs.TransactionLogs);
        }
    }

    [Theory]
    [InlineData(80)]
    [InlineData(120)]
    [InlineData(140)]
    public void The_screen_has_the_filter_the_grid_largest_first_and_the_status_row(int width)
    {
        _width = width;
        _app.Driver!.SetScreenSize(width, Height);
        TerminalScreen? screen = null;
        Run([
            .. Open(),
            Step(() => Press(Key.Space)),
            Step(() => screen = Snapshot()),
        ]);

        for (int row = 0; row < Height; row++)
        {
            _output.WriteLine(screen!.Text(row));
        }

        Assert.Equal(["sales", "hr", "archive", "broken"], View.Rows.Select(row => row.Info.Database));
        Assert.Contains("Filter:", screen!.Text(2), StringComparison.Ordinal);
        Assert.Contains("Log size", screen.Text(3), StringComparison.Ordinal);
        Assert.Contains("☑", screen.Text(4), StringComparison.Ordinal);
        Assert.Contains("☐", screen.Text(5), StringComparison.Ordinal);
        Assert.StartsWith("1 marked · 55.2 GB of logs · 4 databases · updated ", screen.Text(Height - 2), StringComparison.Ordinal);
        Assert.StartsWith("Space Mark  ^A All  Del Truncate", screen.Text(Height - 1), StringComparison.Ordinal);
    }

    [Fact]
    public void Space_marks_and_moves_down_and_a_row_that_cannot_be_truncated_says_why()
    {
        Run([
            .. Open(),
            Step(() => Press(Key.Space)),
            Step(() => Assert.Equal(1, View.CursorRow)),
            Step(() => Press(Key.Space)),
            Step(() => Press(Key.Space)),
            Step(() =>
            {
                Assert.Equal(2, View.CursorRow);
                Assert.Contains("archive cannot be truncated: read-only", View.StatusLine, StringComparison.Ordinal);
                Assert.Equal(["hr", "sales"], View.Marks.Order());
            }),
            Step(() => Press(Key.CursorUp)),
            Step(() => Press(Key.Space)),
            Step(() => Assert.Equal(["sales"], View.Marks)),
        ]);
    }

    [Fact]
    public void Ctrl_A_marks_every_shown_row_that_can_be_marked_and_clears_them_when_all_are()
    {
        Run([
            .. Open(),
            Step(() => Press(Key.A.WithCtrl)),
            Step(() => Assert.Equal(["hr", "sales"], View.Marks.Order())),
            Step(() => Press(Key.A.WithCtrl)),
            Step(() => Assert.Empty(View.Marks)),
            Step(() => View.FilterBox.SetFocus()),
            Step(() => Press(Key.A.WithCtrl)),
            Step(() => Assert.Equal(2, View.Marks.Count)),
        ]);
    }

    [Fact]
    public void Typing_filters_and_hidden_marks_stay_and_count()
    {
        Run([
            .. Open(),
            Step(() => Press(Key.A.WithCtrl)),
            Step(() => Type("hr")),
            Step(() =>
            {
                Assert.True(View.FilterBox.HasFocus);
                Assert.Equal(["hr"], View.Rows.Select(row => row.Info.Database));
                Assert.StartsWith("2 marked (1 hidden) · ", View.StatusLine, StringComparison.Ordinal);
            }),
            Step(() => Press(Key.Esc)),
            Step(() => Assert.Equal(4, View.Rows.Count)),
            Step(() => Press(Key.CursorDown)),
            Step(() => Assert.True(View.Pane.HasFocus)),
            Step(() => Press(Key.F.WithCtrl)),
            Step(() => Assert.True(View.FilterBox.HasFocus)),
            Step(() => Press(Key.Tab)),
            Step(() => Assert.True(View.Pane.HasFocus)),
            Step(() => Press(Key.CursorUp)),
            Step(() => Press(Key.CursorUp)),
            Step(() => Assert.True(View.FilterBox.HasFocus)),
        ]);
    }

    [Fact]
    public void A_reload_keeps_the_marks_the_cursor_database_and_a_failed_one_the_rows()
    {
        Run([
            .. Open(),
            Step(() => Press(Key.Space)),
            Step(() => Press(Key.Space)),
            Step(() => Press(Key.CursorUp)),
            Step(() => Press(Key.R.WithAlt)),
            Step(() => _loader.Loads[1].Fail("no server")),
            Wait(() => View.StatusLine.Contains("no server", StringComparison.Ordinal)),
            Step(() => Assert.Equal(4, View.Rows.Count)),
            Step(() => Press(Key.R.WithAlt)),
            Step(() => _loader.Loads[2].Complete(Sales with { Reason = "mirrored" }, Hr with { TotalBytes = 100 * GB })),
            Wait(() => View.Rows.Count == 2),
            Step(() =>
            {
                Assert.Equal(["hr"], View.Marks);
                Assert.Equal("hr", View.Rows[View.CursorRow].Info.Database);
                Assert.DoesNotContain("no server", View.StatusLine, StringComparison.Ordinal);
            }),
        ]);
    }

    [Fact]
    public void Cancel_in_the_question_does_nothing()
    {
        string? screen = null;
        Run([
            .. Open(),
            Step(() => Press(Key.Delete)),
            InDialog("Truncate transaction logs", dialog =>
            {
                screen = ScreenReader.AllText(Snapshot());
                Assert.Equal(["Truncate", "Cancel"], dialog.Buttons.Select(button => button.Text));
                Choose(dialog, "Cancel");
            }),
            Step(() => Assert.Null(View.RunningWork)),
        ]);

        Assert.Contains(TransactionLogRows.ConfirmQuestion([Sales]), screen, StringComparison.Ordinal);
        Assert.Empty(_loader.Truncations);
    }

    [Fact]
    public void Delete_on_a_row_that_cannot_be_truncated_says_why()
    {
        Run([
            .. Open(),
            Step(() => Press(Key.CursorDown)),
            Step(() => Press(Key.CursorDown)),
            Step(() => Press(Key.Delete)),
            Step(() => Assert.Contains("archive cannot be truncated: read-only", View.StatusLine, StringComparison.Ordinal)),
        ]);

        Assert.Empty(_loader.Truncations);
    }

    [Fact]
    public void F5_does_nothing_in_the_tab()
    {
        Run([
            .. Open(),
            Step(() => Press(Key.A.WithCtrl)),
            Step(() => Press(Key.F5)),
            Step(() => Assert.Null(View.RunningWork)),
        ]);

        Assert.Empty(_loader.Truncations);
    }

    [Fact]
    public void Delete_in_the_filter_edits_the_text_and_truncates_nothing()
    {
        Run([
            .. Open(),
            Step(() => Press(Key.A.WithCtrl)),
            Step(() => View.FilterBox.SetFocus()),
            Step(() => Type("sa")),
            Step(() => Press(Key.Home)),
            Step(() => Press(Key.Delete)),
            Step(() =>
            {
                Assert.Equal("a", View.FilterBox.Text);
                Assert.Null(View.RunningWork);
            }),
        ]);

        Assert.Empty(_loader.Truncations);
    }

    [Fact]
    public void The_marked_databases_are_truncated_one_at_a_time_and_a_failure_continues()
    {
        var databases = new[] { Sales, Hr, Database("ops", GB, RecoveryModel.Full, LogBackupChain.Unknown) };
        Run([
            .. Open(databases),
            Step(() => Press(Key.A.WithCtrl)),
            .. Truncate(),
            Wait(() => _loader.Truncations.Count == 1),
            Step(() =>
            {
                Assert.Equal("truncating…", View.Rows[0].Result!.Text);
                Assert.Equal("The transaction log of 'sales' is being truncated.", View.RunningWork);
            }),
            Step(() => Press(Key.Delete)),
            Step(() => Assert.Contains("already running", View.StatusLine, StringComparison.Ordinal)),
            Step(() => Press(Key.R.WithAlt)),
            Step(() => Assert.Contains("A truncation is running", View.StatusLine, StringComparison.Ordinal)),
            Step(() => Assert.Single(_loader.Loads)),
            Step(() => Truncation(0).Complete(new(TruncateKind.Failed, Message: "boom"))),
            Wait(() => _loader.Truncations.Count == 2),
            Step(() =>
            {
                Assert.Equal("failed: boom", View.Rows[0].Result!.Text);
                Truncation(1).Gate.SetException(new InvalidOperationException());
            }),
            Wait(() => _loader.Truncations.Count == 3),
            Step(() =>
            {
                Assert.Equal("failed: unexpected error: InvalidOperationException", View.Rows[1].Result!.Text);
                Truncation(2).Complete(new(TruncateKind.Truncated, GB, 8 * MB));
            }),
            Wait(() => _loader.Loads.Count == 2),
            Results(dialog =>
            {
                string text = ScreenReader.AllText(Snapshot());
                Assert.Contains("1 truncated, 1016.0 MB freed, 2 failed", text, StringComparison.Ordinal);
                Assert.Contains("sales", text, StringComparison.Ordinal);
                Assert.Contains("failed: boom", text, StringComparison.Ordinal);
                Assert.Contains("1.0 GB → 8.0 MB", text, StringComparison.Ordinal);
                Press(Key.Esc);
            }),
            Step(() =>
            {
                Assert.Null(View.RunningWork);
                Assert.Equal(8 * MB, View.Rows[2].Info.TotalBytes);
                Assert.Equal(["hr", "sales"], View.Marks.Order());
                Assert.Null(View.Rows[0].Result);
            }),
            Step(() => _loader.Loads[1].Complete(databases)),
            Step(() => Assert.Null(View.Rows[0].Result)),
        ]);

        Assert.Equal(["sales", "hr", "ops"], _loader.Truncations.Select(truncation => truncation.Database));
        Assert.Equal([true, false, true], _loader.Truncations.Select(truncation => truncation.MayBreakChain));
    }

    [Fact]
    public void Shift_F5_lets_the_current_database_finish_and_starts_no_other()
    {
        Run([
            .. Open(),
            Step(() => Press(Key.F5.WithShift)),
            Step(() => Assert.Contains("No truncation is running.", View.StatusLine, StringComparison.Ordinal)),
            Step(() => Press(Key.A.WithCtrl)),
            .. Truncate(),
            Wait(() => _loader.Truncations.Count == 1),
            Step(() => View.FilterBox.SetFocus()),
            Step(() => Press(Key.F5.WithShift)),
            Step(() =>
            {
                Assert.Contains("stopping after sales…", View.StatusLine, StringComparison.Ordinal);
                Assert.False(Truncation(0).Token.IsCancellationRequested);
                Truncation(0).Complete(new(TruncateKind.Truncated, Sales.TotalBytes, 8 * MB));
            }),
            Wait(() => _loader.Loads.Count == 2),
            Results(dialog =>
            {
                Assert.Contains("1 not started", ScreenReader.AllText(Snapshot()), StringComparison.Ordinal);
                Press(Key.Esc);
            }),
        ]);

        Assert.Single(_loader.Truncations);
    }

    [Theory]
    [InlineData(TruncateKind.Truncated)]
    [InlineData(TruncateKind.Failed)]
    public void A_statement_to_run_is_in_the_row_and_in_a_dialog_after_the_run(TruncateKind kind)
    {
        TerminalScreen? screen = null;
        Run([
            .. Open(),
            Step(() => Press(Key.A.WithCtrl)),
            .. Truncate(),
            Wait(() => _loader.Truncations.Count == 1),
            Step(() => Truncation(0).Complete(new(kind, GB, 8 * MB, Message: "boom", ChainBroken: true, RestoreStatement: Statement))),
            Wait(() => _loader.Truncations.Count == 2),
            Step(() => Truncation(1).Complete(new(TruncateKind.Truncated, GB, 8 * MB))),
            Results(_ =>
            {
                screen = Snapshot();
                Press(Key.Esc);
            }),
            Step(() =>
            {
                // The results are not kept, but the statement stays in the row until a load shows the model again.
                Assert.Null(View.Rows[0].Result);
                Assert.StartsWith("recovery model not set back, run: " + Statement, View.Grid.Model!.Layout.Data.CellText(0, TransactionLogRows.StatusColumn), StringComparison.Ordinal);
                Assert.Equal(GridCellStyle.Edited, View.Grid.Model!.Layout.Data.Style(0, TransactionLogRows.StatusColumn));
            }),
        ]);

        string text = ScreenReader.AllText(screen!);
        Assert.Contains(Statement, text, StringComparison.Ordinal);
    }

    [Fact]
    public void Enter_shows_the_details_and_Ctrl_C_copies_the_cell()
    {
        string? title = null;
        Run([
            .. Open(),
            Step(() => Press(Key.Enter)),
            new PlayerStep(view => view is ValueDialog, view =>
            {
                title = ((ValueDialog)view).Title;
                Press(Key.Esc);
            }),
            Step(() => Press(Key.CursorRight)),
            Step(() => Press(Key.C.WithCtrl)),
        ]);

        Assert.Equal("Transaction log", title);
        Assert.Contains(Osc52.Build("sales"), _written);
    }

    [Fact]
    public void A_double_click_on_the_mark_cell_toggles_it()
    {
        Run([
            .. Open(),
            Step(() => DoubleClickMark(1)),
            Wait(() => View.Marks.Contains("hr")),
        ]);
    }

    [Fact]
    public void The_palette_names_the_keys_of_the_tab()
    {
        Run([
            .. Open(),
            Step(() => Assert.Equal(
                ["Space", "^A", "Del", "Shift+F5", "^F", "Enter", "^C", "Alt+R"],
                View.PaletteCommands.Select(command => command.KeyText))),
        ]);
    }

    [Fact]
    public void Closing_the_tab_asks_and_Keep_lets_the_run_go_on()
    {
        string? message = null;
        Run([
            .. Open(),
            .. Truncate(),
            Wait(() => _loader.Truncations.Count == 1),
            Step(() => Press(Key.F4.WithCtrl)),
            InDialog("Close tab", dialog =>
            {
                message = dialog.Text;
                Assert.Equal(["Close", "Keep"], dialog.Buttons.Select(button => button.Text));
                Choose(dialog, "Keep");
            }),
            Step(() => Assert.Contains("Transaction logs", Tabs)),
        ]);

        Assert.Equal("The transaction log of 'sales' is being truncated. Stop it and close the tab?", message);
        Assert.False(Truncation(0).Token.IsCancellationRequested);
    }

    [Theory]
    [InlineData("tab")]
    [InlineData("all")]
    [InlineData("connection")]
    [InlineData("quit")]
    public void Closing_stops_the_run_and_waits_for_it(string path)
    {
        string? question = null;
        string? waiting = null;
        Run([
            .. Open(),
            Step(() => Press(Key.A.WithCtrl)),
            .. Truncate(),
            Wait(() => _loader.Truncations.Count == 1),
            .. Close(path, text => question = text),
            new PlayerStep(view => view is StoppingWorkDialog, view =>
            {
                waiting = Text(view);
                Assert.Equal(["Leave without waiting"], ((StoppingWorkDialog)view).Buttons.Select(button => button.Text.Replace("_", "")));
                Assert.True(Truncation(0).Token.IsCancellationRequested);
                Press(Key.Esc);
                Press(Key.Enter); // A second Enter on the question must not leave.
            }),
            new PlayerStep(view => view is StoppingWorkDialog, _ => Truncation(0).Complete(new(TruncateKind.Cancelled))),
            .. After(path),
        ]);

        Assert.Contains("The transaction log of 'sales' is being truncated.", question, StringComparison.Ordinal);
        Assert.Contains("The recovery model of 'sales' is being set back.", waiting, StringComparison.Ordinal);
        Assert.Contains("may stay in SIMPLE recovery", waiting, StringComparison.Ordinal);
        Assert.Single(_loader.Truncations);
        AssertClosed(path);
    }

    [Theory]
    [InlineData("tab")]
    [InlineData("all")]
    [InlineData("connection")]
    [InlineData("quit")]
    public void Closing_can_leave_without_waiting(string path)
    {
        Run([
            .. Open(),
            .. Truncate(),
            Wait(() => _loader.Truncations.Count == 1),
            .. Close(path, _ => { }),
            new PlayerStep(view => view is StoppingWorkDialog, view => Choose((StoppingWorkDialog)view, "Leave without waiting")),
            .. After(path),
        ]);

        Assert.True(Truncation(0).Token.IsCancellationRequested);
        Assert.False(Truncation(0).Gate.Task.IsCompleted);
        AssertClosed(path);
    }

    [Fact]
    public void A_statement_of_the_stopped_run_is_shown_before_the_tab_goes()
    {
        TerminalScreen? screen = null;
        Run([
            .. Open(),
            .. Truncate(),
            Wait(() => _loader.Truncations.Count == 1),
            .. Close("tab", _ => { }),
            new PlayerStep(view => view is StoppingWorkDialog, _ =>
                Truncation(0).Complete(new(TruncateKind.Cancelled, RestoreStatement: Statement))),
            InDialog("Recovery model not set back", dialog =>
            {
                screen = Snapshot();
                Assert.Contains("Transaction logs", Tabs);
                Choose(dialog, "OK");
            }),
            Step(() => Assert.DoesNotContain("Transaction logs", Tabs)),
        ]);

        Assert.Contains(Statement, ScreenReader.AllText(screen!), StringComparison.Ordinal);
    }

    [Fact]
    public void A_late_result_after_Shutdown_changes_nothing()
    {
        Task? done = null;
        Run([
            .. Open(),
            Step(() => Press(Key.A.WithCtrl)),
            .. Truncate(),
            Wait(() => _loader.Truncations.Count == 1),
            Step(() =>
            {
                done = View.StopWork();
                View.Shutdown();
                Assert.True(Truncation(0).Token.IsCancellationRequested);
                Assert.False(done.IsCompleted);
                Truncation(0).Complete(new(TruncateKind.Truncated, GB, MB, RestoreStatement: Statement));
            }),
            Wait(() => done!.IsCompleted),
            Step(() =>
            {
                Assert.Equal("truncating…", View.Rows[0].Result!.Text);
                Assert.Equal(2, View.Marks.Count);
                Assert.Single(_loader.Loads);
                Assert.Single(_loader.Truncations);
            }),
        ]);
    }

    [Fact]
    public void A_run_that_ends_while_the_tab_is_not_shown_waits_for_the_tab()
    {
        Run([
            .. Open(),
            // No mark: the cursor's database alone is truncated, so the run has one target.
            .. Truncate(),
            Wait(() => _loader.Truncations.Count == 1),
            // Another tab takes the focus and this one is hidden, as when the user switches tabs.
            Step(() =>
            {
                View.Visible = false;
                View.SuperView!.SubViews.First(other => other != View && other.CanFocus).SetFocus();
                Assert.False(View.HasFocus);
            }),
            Step(() => Truncation(0).Complete(new(TruncateKind.Truncated, GB, 8 * MB))),
            Wait(() => _messages.Any(message => message.StartsWith("Truncation finished: ", StringComparison.Ordinal))),
            Step(() =>
            {
                Assert.Contains("Truncation finished: 1 truncated, 1016.0 MB freed", _messages[^1], StringComparison.Ordinal);
                // The window shows the tab and gives it the focus, as it does when the tab is chosen.
                View.Visible = true;
                View.SetFocus();
            }),
            Results(dialog =>
            {
                string text = ScreenReader.AllText(Snapshot());
                Assert.Contains("1 truncated, 1016.0 MB freed", text, StringComparison.Ordinal);
                Assert.Contains("1.0 GB → 8.0 MB", text, StringComparison.Ordinal);
                Press(Key.Esc);
            }),
            Step(() => Assert.Null(View.Rows[0].Result)),
        ]);
    }

    [Fact]
    public void A_statement_stays_in_the_row_until_a_load_shows_the_recovery_model_again()
    {
        var restored = Sales with { RecoveryModel = RecoveryModel.Full };
        Run([
            .. Open(),
            .. Truncate(),
            Wait(() => _loader.Truncations.Count == 1),
            Step(() => Truncation(0).Complete(new(TruncateKind.Failed, Message: "boom", RestoreStatement: Statement))),
            Wait(() => _loader.Loads.Count == 2),
            Results(dialog => Press(Key.Esc)),
            Step(() => Assert.StartsWith("recovery model not set back, run: " + Statement, StatusOf(0), StringComparison.Ordinal)),
            // A load that still has the changed model keeps the statement.
            Step(() => Press(Key.R.WithAlt)),
            Wait(() => _loader.Loads.Count == 3),
            Step(() => _loader.Loads[2].Complete(Sales with { RecoveryModel = RecoveryModel.Simple }, Hr)),
            Wait(() => View.Rows.Count > 0 && View.Rows[0].Restore is not null),
            Step(() => Assert.StartsWith("recovery model not set back", StatusOf(0), StringComparison.Ordinal)),
            // A load with the model it had before the run drops it.
            Step(() => Press(Key.R.WithAlt)),
            Wait(() => _loader.Loads.Count == 4),
            Step(() => _loader.Loads[3].Complete(restored, Hr)),
            Wait(() => View.Rows.Count > 0 && View.Rows[0].Restore is null),
            Step(() => Assert.DoesNotContain("recovery model not set back", StatusOf(0), StringComparison.Ordinal)),
        ]);
    }

    private string StatusOf(int row) => View.Grid.Model!.Layout.Data.CellText(row, TransactionLogRows.StatusColumn);

    // The question of a closing path, answered with the action the user started.
    private PlayerStep[] Close(string path, Action<string> question)
    {
        (Key? key, string title, string choice, string other) = path switch
        {
            "tab" => (Key.F4.WithCtrl, "Close tab", "Close", "Keep"),
            "all" => ((Key?)null, "Close tabs", "Close", "Keep"),
            "connection" => (Key.F4.WithCtrl.WithShift, "Close connection", "Close", "Keep"),
            _ => (Key.Q.WithCtrl, "Quit", "Quit", "Cancel"),
        };
        PlayerStep[] open = key is null
            ?
            [
                Step(() => RightClickTab("Transaction logs")),
                PlayerStep.Palette(_ =>
                {
                    Press(Key.CursorDown);
                    Press(Key.CursorDown);
                    Press(Key.Enter);
                }),
            ]
            : [Step(() => Press(key))];
        return
        [
            .. open,
            InDialog(title, dialog =>
            {
                question(dialog.Text);
                Assert.Equal([choice, other], dialog.Buttons.Select(button => button.Text));
                Choose(dialog, choice);
            }),
        ];
    }

    // The steps after the wait: the window goes on, except after a quit.
    private PlayerStep[] After(string path) => path == "quit" ? [] : [Step(() => { })];

    private void AssertClosed(string path)
    {
        switch (path)
        {
            case "tab":
                Assert.DoesNotContain("Transaction logs", Tabs);
                break;
            case "all":
                Assert.Empty(Tabs);
                break;
            case "connection":
                Assert.Empty(_window.Workspace.ConnectionTabs);
                break;
            default:
                Assert.True(_window.QuitRequested);
                break;
        }
    }

    // Opens the connection and its Transaction logs tab, the third entry of the Open list, and completes the first load.
    private PlayerStep[] Open(params TransactionLogInfo[] databases) =>
    [
        Step(() => _window.OpenConnection(_window.Config.Connections[0])),
        Step(() => Press(Key.T.WithAlt)),
        PlayerStep.On<QueryListDialog>(_ =>
        {
            Press(Key.CursorDown);
            Press(Key.CursorDown);
            Press(Key.Enter);
        }),
        Step(() => _loader.Loads[0].Complete(databases.Length == 0 ? Four : databases)),
        Wait(() => View.Rows.Count > 0),
    ];

    private PlayerStep[] Truncate() =>
    [
        Step(() => Press(Key.Delete)),
        InDialog("Truncate transaction logs", dialog => Choose(dialog, "Truncate")),
    ];

    private PlayerStep Step(Action act) => new(view => ReferenceEquals(view, _window), _ => act());

    private static PlayerStep Wait(Func<bool> condition) => new(_ => condition(), _ => { });

    private static PlayerStep InDialog(string title, Action<Dialog> act) => PlayerStep.Titled(title, act);

    // The results of a run: a value dialog titled so, closed by the step's own action.
    private static PlayerStep Results(Action<ValueDialog> act) => PlayerStep.On<ValueDialog>(dialog =>
    {
        Assert.Equal("Truncation results", dialog.Title);
        act(dialog);
    });

    private static void Choose<T>(Dialog<T> dialog, string label) =>
        dialog.Buttons.Single(button => button.Text.Replace("_", "") == label).InvokeCommand(Command.Accept);

    private static string Text(View view) => string.Concat(view.SubViews.OfType<Label>().Select(label => label.Text));

    private void Run(PlayerStep[] steps)
    {
        bool finished = false;
        _window.Width = _width;
        _window.Height = Height;
        // A quit ends the window's run with the script's last step.
        using var player = new DialogPlayer(_app, _window, [.. steps, new PlayerStep(_ => true, _ => finished = true)]);
        player.Start();
        _app.Run(_window);
        player.Finish();
        Assert.True(finished || _window.QuitRequested, "the script did not run to its end");
    }

    private IReadOnlyList<BuiltInTabDefinition> Tracked(ProviderInfo provider) =>
        BuiltInTabs.For(provider).Select(definition => definition with
        {
            Create = context =>
            {
                // The messages of the tab are kept, so that a test can read what the tab said when the window had another tab shown.
                BuiltInTabView view = definition.Create(context with { ShowMessage = message => { _messages.Add(message); context.ShowMessage(message); } });
                if (view is TransactionLogsView logs)
                {
                    _views.Add(logs);
                }

                return view;
            },
        }).ToList();

    private void Press(Key key) => _app.Keyboard.RaiseKeyDownEvent(key);

    private void Type(string text)
    {
        foreach (char ch in text)
        {
            Press(new Key(ch));
        }
    }

    private TerminalScreen Snapshot()
    {
        _app.LayoutAndDraw();
        return TerminalHarness.Capture(_app, _width, Height);
    }

    private void RightClickTab(string title)
    {
        int column = Snapshot().Text(0).IndexOf(title, StringComparison.Ordinal);
        _app.InjectSequence([new MouseInjectionEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = new(column + 1, 0) })]);
    }

    // A double click on the mark cell of a row of the grid, whose rows start below the header.
    private void DoubleClickMark(int row)
    {
        var point = View.Grid.ViewportToScreen(new System.Drawing.Point(View.Grid.CellRect(row, 0)!.Value.X, row + 1));
        _app.InjectSequence([new MouseInjectionEvent(new Mouse { Flags = MouseFlags.LeftButtonDoubleClicked, ScreenPosition = point })]);
    }

    public void Dispose()
    {
        _window.Dispose();
        _app.Dispose();
    }
}
