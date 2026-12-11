using Dbx.Core.Language;
using Dbx.Core.Schema;
using Dbx.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tests;

/// <summary>
/// The schema of the connection tabs in the main window at 80 by 24 with a fake loader: the names load when a connection opens, the completion
/// over the loaded names, the close and the late results, the messages of the loads, the refresh, and the columns that the statements ask for
/// (queued, failed, dropped when stale). The loads end when the test says so (gates); nothing sleeps.
/// </summary>
[Collection("Terminal GUI")]
public sealed class SchemaLoadTests : IDisposable
{
    private const int Width = 80;
    private const int Height = 24;

    // The editor's first row, below the top row and the rule, and the popup's first row below the caret's row of a one-line query.
    private const int EditorTop = 2;
    private const int PopupTop = 3;
    private const int HintsRow = Height - 1;

    private static readonly SchemaObject Customers = new("public", "customers", SchemaObjectKind.Table);
    private static readonly SchemaObject OrderSummary = new("public", "order_summary", SchemaObjectKind.View);
    private static readonly SchemaObject Orders = new("public", "orders", SchemaObjectKind.Table);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dbx-tests", Guid.NewGuid().ToString("N"));
    private readonly string _path;
    private readonly IApplication _app;
    private readonly FakeSchemaLoader _loader = new();
    private readonly FakeQueryRunnerFactory _runners = new();
    private readonly MainWindow _window;
    private bool _disposed;

    public SchemaLoadTests()
    {
        Directory.CreateDirectory(_folder);
        _path = Path.Combine(_folder, "dbx.json");
        File.WriteAllText(_path, "{}");

        _app = Application.Create();
        _app.Init("ansi");
        _app.Driver!.SetScreenSize(Width, Height);
        _window = new MainWindow(
            _app,
            ConfigFixtures.At(_path, "alpha", "beta"),
            runners: _ => _runners,
            schemas: _ => _loader,
            builtInTabs: _ => []);
    }

    [Fact]
    public void Opening_a_connection_starts_one_names_load_with_its_spec()
    {
        Run(() => _window.OpenConnection(WorkspaceTests.Spec("alpha")));

        FakeNamesLoad load = Assert.Single(_loader.NamesLoads);
        Assert.Equal("alpha", load.Spec.Name);
        Assert.False(load.Token.IsCancellationRequested);
        Assert.Empty(_loader.ColumnLoads);
        Assert.Null(_window.SchemaInfoOf(Tab()));
    }

    [Fact]
    public void Ctrl_Space_after_select_from_offers_the_loaded_tables_and_views_with_their_kinds()
    {
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _loader.NamesLoads[0].Complete(Names()),
            () => Press(Key.N.WithCtrl),
            () => Type("select * from "),
            () => Press(Key.Space.WithCtrl));

        QueryEditor editor = Editor();
        Assert.Equal(CompletionMode.Committing, editor.Completion.Mode);
        Assert.Contains(new CompletionItem("orders", CompletionItemKind.Table), editor.Completion.Result!.Items);
        Assert.Contains(new CompletionItem("customers", CompletionItemKind.Table), editor.Completion.Result.Items);
        Assert.Contains(new CompletionItem("order_summary", CompletionItemKind.View), editor.Completion.Result.Items);
        TerminalScreen screen = screens[^1];
        Assert.Contains("▸ ⊞ customers", screen.Text(PopupTop), StringComparison.Ordinal);
        Assert.Contains("  ◫ order_summary", screen.Text(PopupTop + 1), StringComparison.Ordinal);
        Assert.Contains("  ⊞ orders", screen.Text(PopupTop + 2), StringComparison.Ordinal);
    }

    [Fact]
    public void Closing_the_tab_cancels_its_names_load_and_a_late_result_is_dropped_without_effect()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.F4.WithCtrl.WithShift),
            () =>
            {
                FakeNamesLoad load = Assert.Single(_loader.NamesLoads);
                Assert.True(load.Token.IsCancellationRequested);
                Assert.Empty(_window.Workspace.ConnectionTabs);
                load.Complete(Names(cap: true));
            });

        Assert.Null(_window.Message);
        Assert.Empty(_window.Workspace.ConnectionTabs);
    }

    [Fact]
    public void A_failed_names_load_shows_its_message_on_the_hints_row()
    {
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _loader.NamesLoads[0].Fail("could not connect to the server"));

        Assert.Equal("Schema of alpha: could not connect to the server", _window.Message);
        Assert.Contains("Schema of alpha: could not connect to the server", screens[^1].Text(HintsRow), StringComparison.Ordinal);
    }

    [Fact]
    public void Reaching_the_object_cap_shows_a_message_and_keeps_the_names_loaded()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _loader.NamesLoads[0].Complete(Names(cap: true)));

        Assert.Equal("Schema of alpha: only the first 50 000 objects were loaded.", _window.Message);
        Assert.NotNull(_window.SchemaInfoOf(Tab()));
        Assert.True(_window.SchemaInfoOf(Tab())!.ObjectCapReached);
    }

    [Fact]
    public void Alt_R_refreshes_the_schema_clears_the_columns_reloads_and_drops_the_stale_late_result()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _loader.NamesLoads[0].Complete(Names()),
            () => Press(Key.N.WithCtrl),
            () => Type("select * from orders o where o."),
            () =>
            {
                FakeColumnsLoad stale = Assert.Single(_loader.ColumnLoads);
                Assert.Equal(Orders, Assert.Single(stale.Objects));
                Press(Key.R.WithAlt);
            },
            () =>
            {
                Assert.Null(_window.SchemaInfoOf(Tab()));
                Assert.True(_loader.NamesLoads[0].Token.IsCancellationRequested);
                Assert.True(_loader.ColumnLoads[0].Token.IsCancellationRequested);
                Assert.Equal(2, _loader.NamesLoads.Count);
                _loader.NamesLoads[1].Complete(Names());
            },
            () =>
            {
                Assert.Equal("Schema of alpha: 2 tables, 1 view", _window.Message);

                // The names are back, so the statement asks for the columns again: the new load, not the stale one.
                Assert.Equal(2, _loader.ColumnLoads.Count);
                Assert.Equal(Orders, Assert.Single(_loader.ColumnLoads[1].Objects));
                Assert.Null(_window.SchemaInfoOf(Tab())!.ColumnsOf(Orders));

                _loader.ColumnLoads[0].Complete(Columns(Orders, ("id", "integer", 1)));
            },
            () =>
            {
                Assert.Equal("Schema of alpha: 2 tables, 1 view", _window.Message);
                Assert.Null(_window.SchemaInfoOf(Tab())!.ColumnsOf(Orders));
            });
    }

    [Fact]
    public void Refresh_schema_from_the_palette_reports_the_counts_with_singular_words()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _loader.NamesLoads[0].Complete(Names()),
            () => ChooseInPalette("refresh schema"),
            () =>
            {
                Assert.Equal(2, _loader.NamesLoads.Count);
                Assert.True(_loader.NamesLoads[0].Token.IsCancellationRequested);
                _loader.NamesLoads[1].Complete(new DbSchema(["public"], [Orders, OrderSummary], [], ["public"], objectCapReached: false));
            });

        Assert.Equal("Schema of alpha: 1 table, 1 view", _window.Message);
    }

    [Fact]
    public void Typing_a_column_reference_after_a_loaded_name_requests_its_columns_and_opens_nothing()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _loader.NamesLoads[0].Complete(Names()),
            () => Press(Key.N.WithCtrl),
            () => Type("select * from orders o where o."),
            () =>
            {
                Assert.False(Editor().Completion.IsOpen);
                FakeColumnsLoad load = Assert.Single(_loader.ColumnLoads);
                Assert.Equal(Orders, Assert.Single(load.Objects));
            });
    }

    [Fact]
    public void Completing_the_column_load_opens_the_popup_in_suggesting_mode_with_the_columns()
    {
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _loader.NamesLoads[0].Complete(Names()),
            () => Press(Key.N.WithCtrl),
            () => Type("select * from orders o where o."),
            () => _loader.ColumnLoads[0].Complete(Columns(Orders, ("id", "integer", 1), ("total", "numeric", 2))));

        QueryEditor editor = Editor();
        Assert.True(editor.Completion.IsOpen);
        Assert.Equal(CompletionMode.Suggesting, editor.Completion.Mode);
        Assert.Equal(new[] { "id", "total" }, editor.Completion.Result!.Items.Select(item => item.Text));
        Assert.All(editor.Completion.Result.Items, item => Assert.Equal(CompletionItemKind.Column, item.Kind));
        TerminalScreen screen = screens[^1];
        Assert.Contains("▸ ▪ id", screen.Text(PopupTop), StringComparison.Ordinal);
        Assert.Contains("  ▪ total", screen.Text(PopupTop + 1), StringComparison.Ordinal);
        Assert.Equal(EditorTop, screen.RowOf("select * from orders o where o."));
    }

    [Fact]
    public void Moving_the_caret_before_the_columns_arrive_opens_nothing()
    {
        // The space typed after the dot is the last change, so the pending opening is at the caret after the space. The caret is then moved back
        // to just after the dot, where the completion would open by itself once the columns are loaded.
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _loader.NamesLoads[0].Complete(Names()),
            () => Press(Key.N.WithCtrl),
            () => Type("select * from orders o where o. "),
            () => Press(Key.CursorLeft),
            () => _loader.ColumnLoads[0].Complete(Columns(Orders, ("id", "integer", 1))));

        Assert.Equal(Editor().Text.IndexOf('.') + 1, Editor().CaretOffset);
        Assert.Equal(CompletionMode.Suggesting, Editor().Completion.Mode);
        Assert.False(Editor().Completion.IsOpen);
        Assert.False(Editor().Popup.Visible);
    }

    [Fact]
    public void Typing_a_letter_that_no_column_starts_with_before_the_columns_arrive_opens_nothing()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _loader.NamesLoads[0].Complete(Names()),
            () => Press(Key.N.WithCtrl),
            () => Type("select * from orders o where o."),
            () => Type("z"),
            () => _loader.ColumnLoads[0].Complete(Columns(Orders, ("id", "integer", 1), ("total", "numeric", 2))));

        Assert.False(Editor().Completion.IsOpen);
    }

    [Fact]
    public void A_request_while_a_column_load_runs_is_queued_and_sent_with_the_others_in_one_later_load()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _loader.NamesLoads[0].Complete(Names()),
            () => Press(Key.N.WithCtrl),
            () => Type("select * from orders o join customers c join order_summary s"),
            () =>
            {
                FakeColumnsLoad first = Assert.Single(_loader.ColumnLoads);
                Assert.Equal(Orders, Assert.Single(first.Objects));
                first.Complete(Columns(Orders, ("id", "integer", 1)));
            });

        FakeColumnsLoad second = _loader.ColumnLoads[1];
        Assert.Equal(new[] { Customers, OrderSummary }, second.Objects);
        Assert.Equal(2, _loader.ColumnLoads.Count);
    }

    [Fact]
    public void A_failed_column_load_shows_one_message_and_the_object_is_not_requested_again()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _loader.NamesLoads[0].Complete(Names()),
            () => Press(Key.N.WithCtrl),
            () => Type("select * from orders o where o."),
            () => _loader.ColumnLoads[0].Fail("could not read the columns"),
            () =>
            {
                Assert.Equal("Schema of alpha: could not read the columns", _window.Message);
                Type("x");
            },
            () =>
            {
                // The typed letter is the editor's: the window does not see it, so the message stays, and it is not said again.
                Assert.Equal("Schema of alpha: could not read the columns", _window.Message);
                Assert.Single(_loader.ColumnLoads);
                Assert.False(Editor().Completion.IsOpen);
            });
    }

    [Fact]
    public void Quit_cancels_the_schema_loads_of_every_connection()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.Q.WithCtrl));

        Assert.True(_window.QuitRequested);
        Assert.True(Assert.Single(_loader.NamesLoads).Token.IsCancellationRequested);
    }

    /// <summary>The names of the test database: two tables and a view in the search path's schema, with the schema name.</summary>
    /// <param name="cap">Whether the listing stopped at the object cap.</param>
    private static DbSchema Names(bool cap = false) => new(["public"], [Customers, OrderSummary, Orders], [], ["public"], cap);

    /// <summary>The columns of one object, in the given order, as a load of the object gives them.</summary>
    private static Dictionary<SchemaObject, IReadOnlyList<SchemaColumn>> Columns(SchemaObject obj, params (string Name, string Type, int Ordinal)[] columns) =>
        new() { [obj] = columns.Select(column => new SchemaColumn(column.Name, column.Type, column.Ordinal)).ToList() };

    /// <summary>Runs the window in the application's loop at the test size, with the steps after the first draw.</summary>
    private List<TerminalScreen> Run(params Action[] steps) => TerminalHarness.RunWindow(_app, _window, Width, Height, steps);

    /// <summary>Presses a key through the application's keyboard, as the terminal does.</summary>
    private void Press(Key key) => _app.Keyboard.RaiseKeyDownEvent(key);

    /// <summary>Types the characters of a text, one key each, as the user does.</summary>
    /// <param name="text">The text to type.</param>
    private void Type(string text)
    {
        foreach (char c in text)
        {
            Press(new Key(c));
        }
    }

    /// <summary>The selected connection tab.</summary>
    private ConnectionTab Tab() => _window.Workspace.SelectedConnectionTab!;

    /// <summary>The editor of the shown query tab.</summary>
    private QueryEditor Editor() => _window.EditorFor(_window.Workspace.SelectedQueryTab!)!;

    // Chooses a command in the palette by its filter, as the user does: the palette is opened, its filter is set, and Enter runs the first match.
    // The palette is modal, so a timer on the application's loop finds it while it is open.
    private void ChooseInPalette(string filter)
    {
        _ = _app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (_app.TopRunnableView is not Dialog<int?> dialog || dialog.Title != "Commands")
            {
                return true;
            }

            FindTextField(dialog)!.Text = filter;
            Press(Key.Enter);
            return false;
        });
        Press(CommandPalette.OpenKey);
    }

    /// <summary>The first text field under the view, the palette's filter field.</summary>
    private static TextField? FindTextField(View view)
    {
        foreach (View child in view.SubViews)
        {
            if (child is TextField field)
            {
                return field;
            }

            if (FindTextField(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _window.Dispose();
        _app.Dispose();
        Directory.Delete(_folder, recursive: true);
    }
}
