using Dbx.Core.Schema;
using Dbx.Core.Catalog;
using Dbx.Core.Language;
using Dbx.Core.Providers;
using Dbx.Tui;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.Testing;
using Terminal.Gui.Views;
using static Dbx.Tests.CatalogFixtures;

namespace Dbx.Tests;

/// <summary>
/// The Tables and views tab in the main window at 80 by 24 with the fake driver and a fake catalog: the listing and its count, the filter, the
/// loads of details (one at a time, with the failures and the retries), the keys of the outline, the copies, the scrolls and the tab's close.
/// </summary>
[Collection("Terminal GUI")]
public sealed class TablesAndViewsTests : IDisposable
{
    private const int Width = 80;
    private const int Height = 24;

    // The filter row is the first row of the built-in tab, below the top row and the rule; the outline is the rows below it; the hints are on the
    // last row.
    private const int FilterRow = 2;
    private const int OutlineRow = 3;
    private const int HintsRow = Height - 1;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dbx-tests", Guid.NewGuid().ToString("N"));
    private readonly string _path;
    private readonly IApplication _app;
    private readonly FakeSchemaLoader _schemas = new();
    private readonly FakeCatalogLoader _loader = new();
    private readonly FakeQueryRunnerFactory _runners = new();
    private readonly List<TablesAndViewsView> _views = [];
    private readonly List<string> _written = [];
    private readonly MainWindow _window;
    private bool _disposed;

    public TablesAndViewsTests()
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
            schemas: _ => _schemas,
            catalogs: _ => _loader,
            runners: _ => _runners,
            writeRaw: sequence => _written.Add(sequence),
            builtInTabs: Tracked);
    }

    /// <summary>The view of the last Tables and views tab made.</summary>
    private TablesAndViewsView View => _views[^1];

    /// <summary>The steps that open the Tables and views tab of the connection "alpha": the connection, then the Open list's first entry.</summary>
    private Action[] OpenTab() =>
    [
        () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
        () => PressAndPlay(Key.T.WithAlt, PlayerStep.On<QueryListDialog>(_ => Press(Key.Enter))),
    ];

    [Fact]
    public void The_listing_loads_when_the_tab_opens_and_its_objects_and_count_are_drawn()
    {
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers", 12004), Table("sales", "orders", 1204331), View("sales", "v_open_orders"))),
        ]);

        Assert.Equal(OutlineRow, screens[2].RowOf("loading…"));
        Assert.Single(_loader.Listings);
        TerminalScreen screen = screens[^1];
        Assert.StartsWith("Filter: ", screen.Text(FilterRow), StringComparison.Ordinal);
        Assert.EndsWith("3", screen.Text(FilterRow), StringComparison.Ordinal);
        int customers = screen.RowOf("sales.customers");
        Assert.Equal(OutlineRow, customers);
        Assert.Contains("~12 004 rows", screen.Text(customers), StringComparison.Ordinal);
        Assert.Contains("~1 204 331 rows", screen.Text(screen.RowOf("sales.orders")), StringComparison.Ordinal);
        Assert.True(screen.RowOf("sales.v_open_orders") > screen.RowOf("sales.orders"));
        Assert.StartsWith("^; Create  Enter Open  ^F Find  ←→ Fold  ^C Copy", screen.Text(HintsRow), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ctrl_semicolon_opens_an_independent_draft_from_filter_or_outline(bool outline)
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => { if (outline) Press(Key.CursorDown); },
            () => Press(InsertKeys.Entry),
            () => Type("Orders"),
        ]);

        var tabs = _window.Workspace.SelectedConnectionTab!.Tabs;
        var draft = Assert.IsType<TableDraftTab>(tabs.Last());
        Assert.Equal("Orders", draft.Draft.Name);
        Assert.Equal(2, tabs.Count);
        Assert.Null(SelectedQuery());
        Assert.Empty(_runners.Made.SelectMany(runner => runner.Runs));
    }

    [Fact]
    public void Draft_keyboard_edits_open_sql_in_a_query_without_running_it()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing()),
            () => Press(InsertKeys.Entry),
            () => Type("Orders"),
            () => Press(Key.Enter),
            () => Type("id"),
            () => Press(Key.Tab),
            () => Type("integer"),
            () => Press(Key.Tab),
            () => Press(Key.Space),
            () => Press(Key.Tab),
            () => Press(Key.Space),
            () => Press(Key.Z.WithCtrl),
            () => Assert.Equal(0, _window.Workspace.SelectedConnectionTab!.Tabs.OfType<TableDraftTab>().Single().Draft.Columns[0].Key),
            () => Press(Key.Y.WithCtrl),
            () => Press(Key.Enter.WithCtrl),
        ]);

        var tabs = _window.Workspace.SelectedConnectionTab!.Tabs;
        var draft = Assert.Single(tabs.OfType<TableDraftTab>());
        Assert.Equal("id", Assert.Single(draft.Draft.Columns).Name);
        Assert.Equal("integer", draft.Draft.Columns[0].Type);
        Assert.True(draft.Draft.Columns[0].Key > 0);
        QueryTab query = SelectedQuery()!;
        Assert.Contains("CREATE TABLE", query.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Orders", query.Text, StringComparison.Ordinal);
        Assert.Contains("PRIMARY KEY", query.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_runners.Made.SelectMany(runner => runner.Runs));
    }

    [Fact]
    public void Draft_clipboard_paste_is_undone_in_one_step()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing()),
            () => Press(InsertKeys.Entry),
            () => Type("Orders"),
            () => Press(Key.Enter),
            () => _app.Driver!.Clipboard = new DraftClipboard("id\tinteger\nname\ttext"),
            () => Press(Key.V.WithCtrl),
            () => Assert.Equal(new[] { "id", "name" }, _window.Workspace.SelectedConnectionTab!.Tabs.OfType<TableDraftTab>().Single().Draft.Columns.Select(c => c.Name)),
            () => Press(Key.Z.WithCtrl),
            () => Assert.Empty(_window.Workspace.SelectedConnectionTab!.Tabs.OfType<TableDraftTab>().Single().Draft.Columns),
        ]);
    }

    [Fact]
    public void Draft_restores_grid_focus_and_position_after_switching_tabs()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing()),
            () => Press(InsertKeys.Entry),
            () => Type("Orders"),
            () => Press(Key.Enter),
            () => Type("id"),
            () => Press(Key.Tab),
            () => Press(Key.PageUp.WithCtrl),
            () => Press(Key.PageDown.WithCtrl),
            () => Type("integer"),
            () => Press(Key.Tab),
        ]);

        var draft = Assert.Single(_window.Workspace.SelectedConnectionTab!.Tabs.OfType<TableDraftTab>());
        Assert.Equal("id", Assert.Single(draft.Draft.Columns).Name);
        Assert.Equal("integer", draft.Draft.Columns[0].Type);
    }

    [Fact]
    public void Draft_type_choices_include_types_used_in_the_same_draft()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing()),
            () => Press(InsertKeys.Entry),
            () => Type("Orders"),
            () => Press(Key.Enter),
            () => Type("id"),
            () => Press(Key.Tab),
            () => Type("customtype"),
            () => Press(Key.Tab),
            () => Press(Key.Tab),
            () => Press(Key.Tab),
            () => Press(Key.Tab),
            () => Type("other"),
            () => Press(Key.Tab),
            () => Press(Key.Space.WithCtrl),
            () => Press(Key.CursorDown),
            () => Press(Key.Enter),
            () => Press(Key.Tab),
        ]);

        var draft = Assert.Single(_window.Workspace.SelectedConnectionTab!.Tabs.OfType<TableDraftTab>());
        Assert.Equal(2, draft.Draft.Columns.Count);
        Assert.Equal("customtype", draft.Draft.Columns[1].Type);
    }

    private sealed class DraftClipboard(string text) : ClipboardBase
    {
        public override bool IsSupported => true;
        protected override string GetClipboardDataImpl() => text;
        protected override void SetClipboardDataImpl(string value) { }
    }

    [Fact]
    public void Enter_queues_column_names_and_Alt_semicolon_inserts_a_row()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing()),
            () => Press(InsertKeys.Entry),
            () => Type("Orders"),
            () => Press(Key.Enter),
            () => Type("id"),
            () => Press(Key.Enter),
            () => Type("description"),
            () => Press(Key.Enter),
            () => Press(InsertKeys.Row),
            () => Press(Key.CursorUp),
            () => Press(InsertKeys.RowAbove),
        ]);

        var draft = Assert.Single(_window.Workspace.SelectedConnectionTab!.Tabs.OfType<TableDraftTab>());
        Assert.Equal(new[] { "id", "", "description", "" }, draft.Draft.Columns.Select(c => c.Name));
    }

    [Fact]
    public void A_pasted_block_stays_selected_in_a_draft_so_that_a_value_fills_it_and_Delete_clears_it()
    {
        string[] Cells() => [.. _window.Workspace.SelectedConnectionTab!.Tabs.OfType<TableDraftTab>().Single().Draft.Columns.Select(c => c.Name + ":" + c.Type)];
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing()),
            () => Press(InsertKeys.Entry),
            () => Press(Key.Enter),
            () => _app.RaisePasteEvent("id\tint\nname\ttext\nnote\ttext"),
            () => Assert.Equal(["id:int", "name:text", "note:text"], Cells()),

            // A selection made upwards from the last row: the block starts at its top left cell.
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => Press(Key.CursorUp.WithShift),
            () => Press(Key.CursorLeft.WithShift),
            () => _app.RaisePasteEvent("a\tbigint"),
            () => Assert.Equal(["id:int", "a:bigint", "note:text"], Cells()),
            () => _app.RaisePasteEvent("x"),
            () => Assert.Equal(["id:int", "x:x", "note:text"], Cells()),
            () => Press(Key.Delete),
            () => Assert.Equal(["id:int", ":", "note:text"], Cells()),
        ]);
    }

    [Fact]
    public void Middle_click_on_a_draft_with_a_pending_cell_edit_offers_to_keep_the_edit()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing()),
            () => Press(InsertKeys.Entry),
            () => Press(Key.Enter),
            () => Type("id"),
            () =>
            {
                var screen = ScreenReader.Read(_app, Width, Height);
                int x = screen.Text(0).IndexOf("New table", StringComparison.Ordinal);
                Assert.True(x >= 0, AllText(screen));
                using var player = new DialogPlayer(_app, null, [PlayerStep.Titled("Discard table draft", _ => Press(Key.Enter))]);
                player.Start();
                _app.InjectSequence([new MouseInjectionEvent(new Mouse { Flags = MouseFlags.MiddleButtonClicked, ScreenPosition = new(x + 1, 0) })]);
                player.Finish();
            },
            () => Press(Key.Tab),
        ]);

        var draft = Assert.Single(_window.Workspace.SelectedConnectionTab!.Tabs.OfType<TableDraftTab>());
        Assert.Equal("id", Assert.Single(draft.Draft.Columns).Name);
        Assert.True(draft.IsModified);
    }

    [Fact]
    public void Cancelling_or_reverting_a_pending_cell_edit_restores_the_clean_draft()
    {
        TableDraftTab Draft() => Assert.Single(_window.Workspace.SelectedConnectionTab!.Tabs.OfType<TableDraftTab>());
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing()),
            () => Press(InsertKeys.Entry),
            () => Press(Key.Enter),
            () => Type("i"),
            () => Assert.True(Draft().IsModified),
            () => Press(Key.Backspace),
            () => Assert.False(Draft().IsModified),
            () => Type("id"),
            () => PressAndPlay(Key.F4.WithCtrl, PlayerStep.Titled("Discard table draft", _ => Press(Key.Enter))),
            () => Press(Key.Esc),
            () => Assert.False(Draft().IsModified),
            () => Press(Key.F4.WithCtrl),
        ]);

        Assert.Empty(_window.Workspace.SelectedConnectionTab!.Tabs.OfType<TableDraftTab>());
    }

    [Fact]
    public void Closing_a_modified_draft_defaults_to_keeping_it()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing()),
            () => Press(InsertKeys.Entry),
            () => Type("Orders"),
            () => PressAndPlay(Key.F4.WithCtrl, PlayerStep.Titled("Discard table draft", _ => Press(Key.Enter))),
        ]);

        var draft = Assert.Single(_window.Workspace.SelectedConnectionTab!.Tabs.OfType<TableDraftTab>());
        Assert.Equal("Orders", draft.Draft.Name);
    }

    [Fact]
    public void Create_confirmation_defaults_to_cancel()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing()),
            () => Press(InsertKeys.Entry),
            () => Type("Orders"),
            () => Press(Key.Enter),
            () => Type("id"),
            () => Press(Key.Tab),
            () => Type("integer"),
            () => Press(Key.Tab),
            () => PressAndPlay(Key.F5, PlayerStep.Titled("Create table", _ => Press(Key.Enter))),
        ]);

        Assert.Single(_window.Workspace.SelectedConnectionTab!.Tabs.OfType<TableDraftTab>());
        Assert.Empty(_runners.Made.SelectMany(runner => runner.Runs));
        Assert.Null(SelectedQuery());
    }

    [Fact]
    public void Typing_in_the_filter_narrows_the_listing_and_updates_the_count()
    {
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers", 12004), Table("sales", "orders", 1204331), View("sales", "v_open_orders"))),
            () => Type("customers"),
        ]);

        TerminalScreen screen = screens[^1];
        Assert.Equal("customers", View.FilterBox.Text);
        Assert.EndsWith("1 of 3", screen.Text(FilterRow), StringComparison.Ordinal);
        Assert.Equal(OutlineRow, screen.RowOf("sales.customers"));
        Assert.Equal(-1, Find(screen, "sales.orders"));
    }

    [Fact]
    public void Down_from_the_filter_focuses_the_outline_and_Up_on_the_first_line_goes_back_to_the_filter()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Assert.True(View.FilterBox.HasFocus),
            () => Press(Key.CursorDown),
            () => Assert.False(View.FilterBox.HasFocus),
            () => Press(Key.CursorUp),
        ]);

        Assert.True(View.FilterBox.HasFocus);
    }

    [Fact]
    public void Right_expands_an_object_and_asks_for_its_details_once_and_the_next_load_serves_what_was_opened_while_it_ran()
    {
        var customers = Ref("sales", "customers");
        var orders = Ref("sales", "orders");
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(Details(customers, Column(1, "id", "bigint", false))),
        ]);

        // Customers was loading, so orders, opened while that load ran, waits for the next load, which starts when the first one ends.
        Assert.Equal(2, _loader.Details.Count);
        Assert.Equal([customers], _loader.Details[0].Objects);
        Assert.Equal([orders], _loader.Details[1].Objects);
    }

    [Fact]
    public void Details_arriving_draw_the_columns_table_with_its_section_count()
    {
        var customers = Ref("sales", "customers");
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(Details(customers, Column(1, "id", "bigint", false), Column(2, "customer_id", "bigint", true))),
        ]);

        TerminalScreen screen = screens[^1];
        Assert.True(screen.RowOf("Columns (2)") > OutlineRow);
        Assert.True(screen.RowOf("customer_id") > screen.RowOf("Columns (2)"));
        Assert.Contains("bigint", screen.Text(screen.RowOf("id")), StringComparison.Ordinal);
    }

    [Fact]
    public void The_outline_colours_its_names_section_headers_and_column_cells_by_role()
    {
        var customers = Ref("sales", "customers");
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(new CatalogDetails(
                customers,
                [],
                [Column(1, "id", "bigint", false)],
                [new CatalogIndex("pk_customers", "BTREE", true, true, [new CatalogIndexColumn("id", false)], [], null, false)],
                [],
                null)),
            // The cursor goes to orders, which is below the open customers, so no checked line is under the cursor.
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
        ]);

        TerminalScreen screen = screens[^1];
        Assert.Equal(OutlineRow, screen.RowOf("sales.customers"));
        Assert.Equal(OutlineRow + 1, screen.RowOf("Columns (1)"));
        Assert.Equal(OutlineRow + 2, screen.RowOf("name"));
        Assert.Equal(OutlineRow + 3, screen.RowOf("bigint"));

        // The fill of an unselected row is the normal attribute, which the view draws in the terminal's own colours here.
        Terminal.Gui.Drawing.Attribute normal = screen.Cells[OutlineRow + 1][Width - 1].Attribute;

        // Schema, object, section and table header have their own colors without bold.
        Terminal.Gui.Drawing.Attribute name = CellOf(screen, OutlineRow, "sales.customers");
        Assert.Equal(OutlineColors.Schema(Color.None), name.Foreground);
        Assert.Equal(OutlineColors.Name(Color.None), CellOf(screen, OutlineRow, "customers").Foreground);
        Assert.False(name.Style.HasFlag(TextStyle.Bold));
        Terminal.Gui.Drawing.Attribute section = CellOf(screen, OutlineRow + 1, "Columns");
        Assert.Equal(new Color(0x8F, 0xA3, 0xB8), section.Foreground);
        Assert.False(section.Style.HasFlag(TextStyle.Bold));
        Assert.Equal(new Color(0xEB, 0xCB, 0x8B), CellOf(screen, OutlineRow + 2, "name").Foreground);

        // The primary-key position is normal; column names and types have distinct colors.
        Assert.Equal(normal.Foreground, CellOf(screen, OutlineRow + 3, "1↑").Foreground);
        Assert.Equal(OutlineColors.ColumnName(Color.None), CellOf(screen, OutlineRow + 3, "id").Foreground);
        Assert.Equal(OutlineColors.ColumnType(Color.None), CellOf(screen, OutlineRow + 3, "bigint").Foreground);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Outline_draws_role_foregrounds_on_light_and_dark_backgrounds(bool light)
    {
        Color background = light ? new Color(255, 255, 255) : new Color(30, 30, 30);
        var customers = Ref("sales", "customers");
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => View.SubViews.OfType<OutlineArea>().Single().SetScheme(new Scheme(new Terminal.Gui.Drawing.Attribute(new Color(0, 0, 0), background))),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(Details(customers, Column(1, "id", "bigint", false))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
        ]);
        TerminalScreen screen = screens[^1];
        Assert.Equal(OutlineColors.Schema(background), CellOf(screen, OutlineRow, "sales").Foreground);
        Assert.Equal(OutlineColors.Name(background), CellOf(screen, OutlineRow, "customers").Foreground);
        Assert.Equal(OutlineColors.ColumnName(background), CellOf(screen, OutlineRow + 3, "id").Foreground);
        Assert.Equal(OutlineColors.ColumnType(background), CellOf(screen, OutlineRow + 3, "bigint").Foreground);
    }

    [Fact]
    public void With_the_outline_focused_the_cursor_object_shows_its_text_on_its_own_colours_and_the_rest_of_the_line_is_plain()
    {
        var customers = Ref("sales", "customers");
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(Details(customers, Column(1, "id", "bigint", false))),
        ]);

        TerminalScreen screen = screens[^1];
        Assert.Equal(OutlineRow, screen.RowOf("sales.customers"));
        Terminal.Gui.Drawing.Attribute normal = screen.Cells[OutlineRow + 1][Width - 1].Attribute;

        // The schema has its own selection color.
        Terminal.Gui.Drawing.Attribute name = CellOf(screen, OutlineRow, "sales.customers");
        Assert.Equal(OutlineColors.Schema(Color.None), name.Background);
        Assert.False(name.Style.HasFlag(TextStyle.Bold));

        // The fold glyph is on its own dim colour; the space after it is the line's text gap and keeps the normal background.
        Assert.Equal(TablesAndViewsView.DimText, screen.Cells[OutlineRow][0].Attribute.Background);
        Assert.Equal(normal.Background, screen.Cells[OutlineRow][1].Attribute.Background);
        Assert.Equal(normal.Background, screen.Cells[OutlineRow][Width - 1].Attribute.Background);
    }

    [Fact]
    public void With_the_outline_focused_the_cursor_column_row_shows_its_type_on_its_colour_and_the_padding_stays_plain()
    {
        var customers = Ref("sales", "customers");
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(Details(customers, Column(1, "id", "bigint", false))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
        ]);

        TerminalScreen screen = screens[^1];
        int row = OutlineRow + 3;
        Assert.Equal(row, screen.RowOf("bigint"));
        Color code = OutlineColors.ColumnType(Color.None);
        Assert.Equal(code, CellOf(screen, row, "bigint").Background);

        // The column name uses its own selection color.
        Assert.Equal(OutlineColors.ColumnName(Color.None), CellOf(screen, row, "id").Background);

        // The name "id" is padded to the width of its column: the padding after it is not in the name's text, so it keeps the normal background.
        Terminal.Gui.Drawing.Attribute normal = screen.Cells[OutlineRow + 1][Width - 1].Attribute;
        int idColumn = screen.Text(row).IndexOf("id", StringComparison.Ordinal);
        Assert.Equal(normal.Background, screen.Cells[row][idColumn + 3].Attribute.Background);
    }

    [Fact]
    public void Without_the_focus_the_cursor_line_is_drawn_as_the_others()
    {
        var customers = Ref("sales", "customers");
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(Details(customers, Column(1, "id", "bigint", false))),
            () => Press(Key.CursorUp),
        ]);

        TerminalScreen screen = screens[^1];
        Assert.True(View.FilterBox.HasFocus);
        Terminal.Gui.Drawing.Attribute name = CellOf(screen, OutlineRow, "sales.customers");
        Terminal.Gui.Drawing.Attribute normal = screen.Cells[OutlineRow + 1][Width - 1].Attribute;
        Assert.Equal(normal.Background, name.Background);
        Assert.Equal(OutlineColors.Schema(Color.None), name.Foreground);
    }

    [Fact]
    public void A_failed_details_load_shows_its_error_and_Right_again_retries_it()
    {
        var customers = Ref("sales", "customers");
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Fail("connection 'alpha': could not read the catalog: boom"),
            () => Press(Key.CursorRight),
        ]);

        Assert.True(screens[6].RowOf("boom") > OutlineRow);
        Assert.Equal(2, _loader.Details.Count);
        Assert.Equal([customers], _loader.Details[1].Objects);
    }

    [Fact]
    public void An_object_the_database_no_longer_has_shows_not_found()
    {
        TerminalScreen screen = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "dropped"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(),
        ]).Last();

        Assert.True(screen.RowOf("not found (dropped?)") > OutlineRow);
    }

    [Fact]
    public void Left_on_a_table_row_goes_to_its_section()
    {
        var customers = Ref("sales", "customers");
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(Details(customers, Column(1, "id", "bigint", false))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorLeft),
        ]);

        // The Left from the row is on the section (line 1: the object, then the Columns section).
        Assert.Equal(1, View.CursorLine);
        Assert.True(View.Outline.IsExpanded(customers));
    }

    [Fact]
    public void Left_on_an_open_section_closes_it_and_Left_on_an_open_object_closes_the_object()
    {
        var customers = Ref("sales", "customers");
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(Details(customers, Column(1, "id", "bigint", false))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorLeft),
            () => Press(Key.CursorLeft),
            () => Press(Key.CursorLeft),
        ]);

        // Left on the open Columns section closes it, so its rows are hidden; Left on the closed section goes to the object; Left on the open object closes it.
        Assert.True(Find(screens[^3], "Columns (1)") > OutlineRow);
        Assert.Equal(-1, Find(screens[^3], "bigint"));
        Assert.False(View.Outline.IsExpanded(customers));
        Assert.Equal(0, View.CursorLine);
        Assert.Equal(-1, Find(screens[^1], "Columns (1)"));
    }

    [Fact]
    public void Enter_on_a_table_row_opens_the_value_dialog_with_its_title_and_closes_with_Esc()
    {
        var customers = Ref("sales", "customers");
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(Details(customers, Column(1, "id", "bigint", false))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => PressAndPlay(Key.Enter, PlayerStep.On<ValueDialog>(dialog =>
            {
                Assert.Equal("sales.customers — Columns", dialog.Title);
                Press(Key.Esc);
            })),
        ]);

        Assert.Equal(3, View.CursorLine);
    }

    [Fact]
    public void Ctrl_C_copies_the_row_cells_tab_separated_as_an_OSC_52_sequence()
    {
        var customers = Ref("sales", "customers");
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(Details(customers, Column(1, "id", "bigint", false), Column(2, "customer_id", "bigint", true, "0"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => Press(Key.C.WithCtrl),
        ]);

        // The first row: the name, the type, the nullability ("not null") and the default, which is empty for this row. The table has no
        // primary key, so it has no pk column to copy.
        Assert.Contains(Osc52.Build("id\tbigint\tnot null\t"), _written);
    }

    [Fact]
    public void A_printable_key_in_the_outline_goes_to_the_filter_and_takes_the_focus()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => Press(new Key('c')),
        ]);

        Assert.Equal("c", View.FilterBox.Text);
        Assert.True(View.FilterBox.HasFocus);
    }

    [Fact]
    public void Typing_on_after_a_printable_key_in_the_outline_appends_to_the_filter_and_does_not_replace_it()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => Press(new Key('a')),
            () => Press(new Key('b')),
        ]);

        Assert.Equal("ab", View.FilterBox.Text);
    }

    [Fact]
    public void Alt_R_loads_the_listing_again_and_says_the_counts()
    {
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.R.WithAlt),
            () => _loader.Listings[1].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"), View("sales", "v_open_orders"))),
        ]);

        Assert.Equal(2, _loader.Listings.Count);
        Assert.Contains("Tables and views of alpha: 2 tables, 1 view", screens[^1].Text(HintsRow), StringComparison.Ordinal);
    }

    [Fact]
    public void Closing_the_tab_cancels_its_load_and_a_late_result_changes_nothing()
    {
        Run([
            .. OpenTab(),
            () => Press(Key.F4.WithCtrl),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
        ]);

        Assert.True(_loader.Listings[0].Token.IsCancellationRequested);
        Assert.Equal(ListingState.Loading, View.Outline.ListingState);
        Assert.Null(_window.Message);
    }

    [Fact]
    public void A_failure_that_is_not_a_database_error_shows_its_type_in_the_outline()
    {
        TerminalScreen screen = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Fail(new InvalidOperationException("x")),
        ]).Last();

        Assert.True(screen.RowOf("unexpected error: InvalidOperationException") == OutlineRow);
    }

    [Fact]
    public void Ctrl_Right_scrolls_a_wide_line_sideways_by_eight_columns()
    {
        string name = string.Concat(Enumerable.Range(0, 30).Select(i => $"{i:00}_"));
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", name))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight.WithCtrl),
        ]);

        Assert.Contains("sales.00_01_", screens[^2].Text(OutlineRow), StringComparison.Ordinal);
        Assert.DoesNotContain("sales.", screens[^1].Text(OutlineRow), StringComparison.Ordinal);
        Assert.Contains("00_01_", screens[^1].Text(OutlineRow), StringComparison.Ordinal);
    }

    [Fact]
    public void The_cursor_stays_on_its_object_when_details_arrive_for_an_object_above_it()
    {
        var first = Ref("sales", "customers");
        var second = Ref("sales", "orders");
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => _loader.Details[0].Complete(Details(first, Column(1, "id", "bigint", false), Column(2, "customer_id", "bigint", true))),
        ]);

        Assert.Equal(second, View.Lines()[View.CursorLine].Object);
        Assert.Equal(View.Outline.LineOf(second), View.CursorLine);
        Assert.True(View.CursorLine > 2);
    }

    [Fact]
    public void Shift_Right_opens_the_object_with_all_its_sections()
    {
        var customers = Ref("sales", "customers");
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight.WithShift),
        ]);

        Assert.True(View.Outline.IsExpanded(customers));
        Assert.True(View.Outline.IsSectionExpanded(customers, CatalogSection.Indexes));
        Assert.True(View.Outline.IsSectionExpanded(customers, CatalogSection.Keys));
        Assert.Single(_loader.Details);
    }

    [Fact]
    public void A_click_on_the_fold_glyph_of_an_object_opens_it()
    {
        var customers = Ref("sales", "customers");
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Click(0, OutlineRow),
        ]);

        Assert.True(View.Outline.IsExpanded(customers));
        Assert.Single(_loader.Details);
    }

    [Fact]
    public void Ctrl_F_opens_the_search_bar_on_the_last_row_with_its_field_focused()
    {
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"))),
            () => Press(Key.F.WithCtrl),
        ]);

        TerminalScreen screen = screens[^1];
        Assert.True(View.SearchOpen);
        Assert.True(View.SearchBox.HasFieldFocus);
        Assert.Equal(HintsRow - 1, screen.RowOf("Find: "));
        Assert.Equal(FilterRow, screen.RowOf("Filter: "));
    }

    [Fact]
    public void Typing_a_query_highlights_its_matches_in_the_outline_lines_and_the_current_match_is_dropped()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"), Table("sales", "customer_notes"))),
            () => Press(Key.F.WithCtrl),
            () => Type("customer"),
        ]);

        int customers = LineWith("sales.customers");
        int orders = LineWith("sales.orders");
        Assert.Equal(new SearchMatch(10, 8), Assert.Single(View.MatchesOf(customers)));
        Assert.Empty(View.MatchesOf(orders));
        Assert.Equal(-1, View.CurrentMatchLine);
    }

    [Fact]
    public void F3_moves_to_the_next_match_and_opens_the_collapsed_section_that_holds_it()
    {
        var customers = Ref("sales", "customers");
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(WithIndex(customers, "ix_zebra")),
            () => Press(Key.CursorLeft),
            () => Press(Key.F.WithCtrl),
            () => Type("zebra"),
            () => Press(Key.F3),
        ]);

        Assert.True(View.Outline.IsExpanded(customers));
        Assert.True(View.Outline.IsSectionExpanded(customers, CatalogSection.Indexes));
        Assert.Contains("ix_zebra", View.Lines()[View.CursorLine].Text, StringComparison.Ordinal);
        Assert.Equal(View.CursorLine, View.CurrentMatchLine);
        Assert.Single(View.MatchesOf(View.CursorLine));
    }

    [Fact]
    public void Shift_F3_goes_back_to_the_previous_match()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"), Table("sales", "customer_notes"))),
            () => Press(Key.F.WithCtrl),
            () => Type("customer"),
            () => Press(Key.F3),
            () => Assert.Equal(LineWith("sales.customer_notes"), View.CursorLine),
            () => Press(Key.F3.WithShift),
        ]);

        Assert.Equal(LineWith("sales.customers"), View.CursorLine);
    }

    [Fact]
    public void Going_past_the_last_match_wraps_to_the_first_and_says_so()
    {
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "customer_notes"))),
            () => Press(Key.F.WithCtrl),
            () => Type("customer"),
            () => Press(Key.F3),
            () => Press(Key.F3),
        ]);

        Assert.Equal(LineWith("sales.customers"), View.CursorLine);
        Assert.Contains("Search wrapped", screens[^1].Text(HintsRow), StringComparison.Ordinal);
    }

    [Fact]
    public void A_query_with_no_match_says_so_and_moves_nothing()
    {
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.F.WithCtrl),
            () => Type("qqq"),
            () => Press(Key.F3),
        ]);

        Assert.Equal(0, View.CursorLine);
        Assert.Contains("No matches", screens[^1].Text(HintsRow), StringComparison.Ordinal);
    }

    [Fact]
    public void An_invalid_regex_shows_its_status_in_the_bar_and_matches_nothing()
    {
        TerminalScreen screen = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.F.WithCtrl),
            () => Press(Key.R.WithAlt),
            () => Type("("),
        ]).Last();

        Assert.Contains("invalid pattern", screen.Text(screen.RowOf("Find: ")), StringComparison.Ordinal);
        Assert.Empty(View.MatchesOf(LineWith("sales.customers")));
    }

    [Fact]
    public void Esc_clears_the_query_and_a_second_Esc_closes_the_bar()
    {
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.F.WithCtrl),
            () => Type("abc"),
            () => Press(Key.Esc),
            () =>
            {
                Assert.True(View.SearchOpen);
                Assert.Equal(string.Empty, View.SearchBox.Query.Text);
            },
            () => Press(Key.Esc),
        ]);

        Assert.False(View.SearchOpen);
        Assert.Equal(-1, Find(screens[^1], "Find: "));
    }

    [Fact]
    public void Esc_in_the_outline_closes_the_bar_and_Tab_from_the_field_gives_the_outline_the_focus()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.F.WithCtrl),
            () => Type("cust"),
            () => Press(Key.Tab),
            () => Assert.False(View.SearchBox.HasFieldFocus),
            () => Press(Key.Esc),
        ]);

        Assert.False(View.SearchOpen);
        Assert.False(View.FilterBox.HasFocus);
    }

    [Fact]
    public void F3_with_the_bar_closed_reopens_it_with_the_last_query_and_moves()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"), Table("sales", "customer_notes"))),
            () => Press(Key.F.WithCtrl),
            () => Type("customer"),
            () => Press(Key.Esc),
            () => Press(Key.Esc),
            () => Assert.False(View.SearchOpen),
            () => Press(Key.F3),
        ]);

        Assert.True(View.SearchOpen);
        Assert.Equal("customer", View.SearchBox.Query.Text);
        Assert.Equal(LineWith("sales.customer_notes"), View.CursorLine);
    }

    [Fact]
    public void A_search_never_loads_the_details_of_an_object_that_has_none()
    {
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"))),
            () => Press(Key.F.WithCtrl),
            () => Type("zebra"),
            () => Press(Key.F3),
        ]);

        Assert.Empty(_loader.Details);
        Assert.Contains("No matches", screens[^1].Text(HintsRow), StringComparison.Ordinal);
    }

    // The details of a table with one column and one index of the name, so that the index's row can be searched in its closed section.
    private static CatalogDetails WithIndex(CatalogObjectRef obj, string index) => new(
        obj,
        [],
        [Column(1, "id", "bigint", false)],
        [new CatalogIndex(index, "BTREE", false, false, [new CatalogIndexColumn("id", false)], [], null, false)],
        [],
        null);

    // The line of the outline whose text contains the text, or -1 when none does.
    private int LineWith(string text)
    {
        IReadOnlyList<OutlineLine> lines = View.Lines();
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Text.Contains(text, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    [Fact]
    public void Alt_C_switches_the_filter_label_to_columns_and_the_palette_offers_column_search()
    {
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Assert.Contains("Column search", View.PaletteCommands.Select(command => command.Name)),
            () => Press(Key.C.WithAlt),
        ]);

        Assert.True(View.ColumnMode);
        TerminalScreen screen = screens[^1];
        Assert.StartsWith("Columns: ", screen.Text(FilterRow), StringComparison.Ordinal);
        Assert.Equal(FilterRow, screen.RowOf("Columns: "));
        Assert.Empty(_loader.Searches);
    }

    [Fact]
    public void Typing_in_the_column_mode_starts_one_search_after_the_pause_with_the_text()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.C.WithAlt),
            () => Type("needle"),
            () => Assert.True(View.SearchPending),
            () => Assert.Empty(_loader.Searches),
            () => View.FireSearchPause(),
        ]);

        Assert.False(View.SearchPending);
        FakeSearchLoad search = Assert.Single(_loader.Searches);
        Assert.Equal("needle", search.Text);
        Assert.False(search.Token.IsCancellationRequested);
    }

    [Fact]
    public void Typing_again_cancels_the_running_search_and_only_the_newer_result_applies()
    {
        TerminalScreen screen = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"))),
            () => Press(Key.C.WithAlt),
            () => Type("ord"),
            () => View.FireSearchPause(),
            () => Type("ers"),
            () => View.FireSearchPause(),
            () => _loader.Searches[0].Complete([Match("sales", "customers", "id")]),
            () => _loader.Searches[1].Complete([Match("sales", "orders", "customer_id")]),
        ]).Last();

        Assert.Equal(["ord", "orders"], _loader.Searches.Select(search => search.Text));
        Assert.True(_loader.Searches[0].Token.IsCancellationRequested);
        Assert.False(_loader.Searches[1].Token.IsCancellationRequested);
        Assert.Equal(-1, Find(screen, "sales.customers"));
        Assert.Equal(OutlineRow, screen.RowOf("sales.orders"));
    }

    [Fact]
    public void A_column_search_result_narrows_the_outline_to_its_objects_with_their_columns_and_counts_them()
    {
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers", 12004), Table("sales", "orders", 1204331), View("sales", "v_open_orders"))),
            () => Press(Key.C.WithAlt),
            () => Type("cust"),
            () => View.FireSearchPause(),
            () => _loader.Searches[0].Complete([Match("sales", "customers", "customer_id", "email")], capped: true),
        ]);

        TerminalScreen screen = screens[^1];
        Assert.Equal(-1, Find(screen, "sales.orders"));
        int row = screen.RowOf("sales.customers");
        Assert.Equal(OutlineRow, row);
        Assert.Contains("columns: customer_id, email", screen.Text(row), StringComparison.Ordinal);
        Assert.EndsWith("1 of 3 (first 1)", screen.Text(FilterRow), StringComparison.Ordinal);
    }

    [Fact]
    public void A_running_search_shows_searching_in_the_count()
    {
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"))),
            () => Press(Key.C.WithAlt),
            () => Type("x"),
            () => View.FireSearchPause(),
        ]);

        Assert.EndsWith("searching…", screens[^1].Text(FilterRow), StringComparison.Ordinal);
    }

    [Fact]
    public void Empty_text_shows_every_object_again_and_starts_no_search()
    {
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"), View("sales", "v_open_orders"))),
            () => Press(Key.C.WithAlt),
            () => Type("x"),
            () => View.FireSearchPause(),
            () => _loader.Searches[0].Complete([Match("sales", "customers", "x")]),
            () => Press(Key.Esc),
        ]);

        Assert.Single(_loader.Searches);
        Assert.False(View.SearchPending);
        Assert.EndsWith("3", screens[^1].Text(FilterRow), StringComparison.Ordinal);
        Assert.Equal(OutlineRow, screens[^1].RowOf("sales.customers"));
        Assert.Equal(OutlineRow + 2, screens[^1].RowOf("sales.v_open_orders"));
    }

    [Fact]
    public void A_failed_search_shows_its_message_and_the_outline_keeps_what_it_had()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"))),
            () => Press(Key.C.WithAlt),
            () => Type("x"),
            () => View.FireSearchPause(),
            () => _loader.Searches[0].Fail("permission denied for table orders"),
        ]);

        Assert.Equal("permission denied for table orders", _window.Message);
        Assert.Equal("2", View.Outline.CountText);
        Assert.Equal(2, View.Outline.VisibleCount);
    }

    [Fact]
    public void A_failure_that_is_not_a_database_error_in_a_search_shows_its_type()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.C.WithAlt),
            () => Type("x"),
            () => View.FireSearchPause(),
            () => _loader.Searches[0].Fail(new InvalidOperationException("boom")),
        ]);

        Assert.Equal("unexpected error: InvalidOperationException", _window.Message);
    }

    [Fact]
    public void Alt_C_without_column_search_says_the_provider_does_not_support_it_and_the_palette_does_not_offer_it()
    {
        _loader.Capabilities = CatalogCapabilities.Metadata | CatalogCapabilities.RowEstimates | CatalogCapabilities.ViewDefinitions;
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Assert.DoesNotContain("Column search", View.PaletteCommands.Select(command => command.Name)),
            () => Press(Key.C.WithAlt),
        ]);

        Assert.False(View.ColumnMode);
        Assert.Equal("Column search is not supported by this provider.", _window.Message);
        Assert.Empty(_loader.Searches);
    }

    [Fact]
    public void Alt_C_again_restores_the_name_filter_and_its_text_and_cancels_the_search_and_the_column_text_is_kept()
    {
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"), View("sales", "v_open_orders"))),
            () => Type("orders"),
            () => Press(Key.C.WithAlt),
            () => Assert.Equal(string.Empty, View.FilterBox.Text),
            () => Type("abc"),
            () => View.FireSearchPause(),
            () => Press(Key.C.WithAlt),
            () => Assert.False(View.ColumnMode),
            () => Assert.Equal("orders", View.FilterBox.Text),
            () => Assert.True(_loader.Searches[0].Token.IsCancellationRequested),
            () => Press(Key.C.WithAlt),
        ]);

        // The name filter's text is back, and the column text is the one the field had when the mode was left: the next entry searches it.
        Assert.True(View.ColumnMode);
        Assert.StartsWith("Columns: ", screens[^1].Text(FilterRow), StringComparison.Ordinal);
        Assert.Equal(["abc"], _loader.Searches.Skip(1).Select(search => search.Text));
        Assert.Equal("abc", View.FilterBox.Text);
    }

    [Fact]
    public void Alt_R_keeps_the_column_mode_and_runs_the_search_again_after_the_listing_loads()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.C.WithAlt),
            () => Type("cust"),
            () => View.FireSearchPause(),
            () => Press(Key.R.WithAlt),
            () => Assert.True(_loader.Searches[0].Token.IsCancellationRequested),
            () => Assert.Single(_loader.Searches),
            () => _loader.Listings[1].Complete(Listing(Table("sales", "customers"))),
            () => Assert.Equal(2, _loader.Searches.Count),
        ]);

        Assert.True(View.ColumnMode);
        Assert.Equal("cust", _loader.Searches[1].Text);
    }

    [Fact]
    public void Closing_the_tab_removes_the_pause_and_cancels_a_running_search()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.C.WithAlt),
            () => Type("cu"),
            () => View.FireSearchPause(),
            () => Type("st"),
            () => Assert.True(View.SearchPending),
            () => Press(Key.F4.WithCtrl),
        ]);

        Assert.False(View.SearchPending);
        Assert.Single(_loader.Searches);
        Assert.True(_loader.Searches[0].Token.IsCancellationRequested);
    }

    [Fact]
    public void F10_on_a_table_opens_the_statement_menu_and_Insert_opens_it_after_the_selected_tab()
    {
        var customers = Ref("sales", "customers");
        var details = Details(customers, Column(1, "id", "bigint", false), Column(2, "customer_id", "bigint", true));
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(details),
            () => PressAndPlay(Key.F10, PaletteKeys(Key.CursorDown, Key.Enter)),
        ]);

        QueryTab query = SelectedQuery()!;
        Assert.Equal("insert customers", query.Title);
        Assert.Equal(StatementScripts.Insert(details, DialectOfAlpha), query.Text);
        Assert.False(query.IsModified);
        Assert.Equal(2, _window.Workspace.SelectedConnectionTab!.Tabs.Count);
        Assert.Equal(1, _window.Workspace.SelectedConnectionTab.SelectedIndex);
    }

    [Fact]
    public void Right_click_on_another_table_opens_its_menu_without_moving_the_cursor()
    {
        var orders = Ref("sales", "orders");
        var details = Details(orders, Column(1, "id", "bigint", false));
        TerminalScreen? menu = null;
        int cursor = -1;
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"))),
            () => Press(Key.CursorDown),
            () => cursor = View.CursorLine,
            () => RightClickAndPlay(ScreenReader.Read(_app, Width, Height).RowOf("sales.orders"), PlayerStep.Palette(_ =>
            {
                menu = ScreenReader.Read(_app, Width, Height);
                Press(Key.Esc);
            })),
            () => Assert.Equal(cursor, View.CursorLine),
            () => Assert.False(View.Outline.IsExpanded(orders)),
            () => RightClickAndPlay(ScreenReader.Read(_app, Width, Height).RowOf("sales.orders"), PaletteKeys(Key.Enter)),
            () => _loader.Details[0].Complete(details),
        ]);
        Assert.Contains("Insert", AllText(menu!), StringComparison.Ordinal);
        Assert.Contains("Drop and recreate", AllText(menu!), StringComparison.Ordinal);
        Assert.Equal("select orders", SelectedQuery()!.Title);
        Assert.Equal(StatementScripts.Select(details, DialectOfAlpha), SelectedQuery()!.Text);
    }

    [Fact]
    public void Right_click_on_expanded_line_and_deferred_index_picker_uses_clicked_table()
    {
        var customers = Ref("sales", "customers");
        var orders = Ref("sales", "orders");
        var details = DdlDetails(orders);
        TerminalScreen? picker = null;
        using var player = new DialogPlayer(_app, null, [PlayerStep.Palette(_ =>
        {
            picker = ScreenReader.Read(_app, Width, Height);
            Type("ix_other");
            Press(Key.Enter);
        })]);
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"), Table("sales", "orders"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(Details(customers, Column(1, "id", "bigint", false))),
            () => RightClickAndPlay(ScreenReader.Read(_app, Width, Height).RowOf("Columns (1)"), PaletteKeys(Key.Esc)),
            () => Assert.True(View.Outline.IsExpanded(customers)),
            () => RightClickAndPlay(ScreenReader.Read(_app, Width, Height).RowOf("sales.orders"), PlayerStep.Palette(_ => { Type("Drop and recreate index"); Press(Key.Enter); })),
            () => player.Start(),
            () => _loader.Details[1].Complete(details),
        ]);
        player.Finish();
        Assert.Contains("ix_customers", AllText(picker!), StringComparison.Ordinal);
        Assert.Equal(DdlScripts.RecreateIndex(details, SqlDialectKind.PostgreSql, details.Indexes!.Single(i => i.Name == "ix_other")), SelectedQuery()!.Text);
        Assert.Contains("sales.orders", SelectedQuery()!.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Right_click_in_definitions_opens_the_table_menu()
    {
        var customers = Ref("sales", "customers");
        var details = Details(customers, Column(1, "customer_id", "int", false));
        Run([
            .. DefinitionQuery(),
            () => _loader.Details[0].Complete(details),
            () => RightClickAndPlay(ScreenReader.Read(_app, Width, Height).RowOf("customer_id"), PaletteKeys(Key.Enter)),
        ]);
        Assert.Equal("select customers", SelectedQuery()!.Title);
        Assert.Equal(StatementScripts.Select(details, DialectOfAlpha), SelectedQuery()!.Text);
    }

    [Fact]
    public void Right_click_on_view_and_empty_space_does_not_open_sql()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(View("sales", "v_open_orders"))),
            () => RightClick(ScreenReader.Read(_app, Width, Height).RowOf("sales.v_open_orders")),
            () => RightClick(Height - 3),
        ]);
        Assert.Null(SelectedQuery());
        Assert.Empty(_loader.Details);
    }

    [Fact]
    public void Enter_in_the_statement_menu_picks_Select_the_first_entry()
    {
        var customers = Ref("sales", "customers");
        var details = Details(customers, Column(1, "id", "bigint", false));
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(details),
            () => PressAndPlay(Key.F10, PaletteKeys(Key.Enter)),
        ]);

        QueryTab query = SelectedQuery()!;
        Assert.Equal("select customers", query.Title);
        Assert.Equal(StatementScripts.Select(details, DialectOfAlpha), query.Text);
    }

    [Fact]
    public void F10_on_a_table_shows_the_four_statements_in_order_on_the_row_below_the_cursor_line_at_the_name()
    {
        var customers = Ref("sales", "customers");
        TerminalScreen? drawn = null;
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(Details(customers, Column(1, "id", "bigint", false))),
            () => PressAndPlay(Key.F10, PlayerStep.Palette(_ => { drawn = ScreenReader.Read(_app, Width, Height); Press(Key.Esc); })),
        ]);

        TerminalScreen screen = drawn!;
        int cursorRow = OutlineRow + View.CursorLine - View.FirstLine;
        int select = screen.RowOf("Select");
        Assert.Contains("X", screen.Text(cursorRow + 2), StringComparison.Ordinal);
        Assert.Equal(cursorRow + 3, select);
        Assert.Equal(select + 1, screen.RowOf("Insert"));
        Assert.Equal(select + 2, screen.RowOf("Update"));
        Assert.Equal(select + 3, screen.RowOf("Delete"));
        // The entries start two columns after the name's column: the border and the padding of the menu.
        int name = screen.Text(cursorRow).IndexOf("sales.customers", StringComparison.Ordinal);
        Assert.Equal(name + 2, screen.Text(select).IndexOf("Select", StringComparison.Ordinal));
        Assert.Single(_window.Workspace.SelectedConnectionTab!.Tabs);
    }

    [Fact]
    public void Esc_in_the_statement_menu_opens_nothing()
    {
        var customers = Ref("sales", "customers");
        List<TerminalScreen> screens = Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(Details(customers, Column(1, "id", "bigint", false))),
            () => PressAndPlay(Key.F10, PaletteKeys(Key.Esc)),
        ]);

        Assert.DoesNotContain("Insert", AllText(screens[^1]), StringComparison.Ordinal);
        Assert.Null(SelectedQuery());
        Assert.Single(_window.Workspace.SelectedConnectionTab!.Tabs);
    }

    [Theory]
    [InlineData("Drop and recreate table", "recreate customers")]
    [InlineData("Drop and recreate primary key", "recreate primary key customers")]
    [InlineData("Drop and recreate index ix_customers", "recreate index ix_customers")]
    public void Ddl_commands_open_scripts_in_query_tabs(string command, string title)
    {
        var customers = Ref("sales", "customers");
        var details = DdlDetails(customers);
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(details),
            () => PressAndPlay(Key.F10, PlayerStep.Palette(_ => { Type(command); Press(Key.Enter); })),
        ]);

        QueryTab query = SelectedQuery()!;
        Assert.Equal(title, query.Title);
        string expected = title switch
        {
            "recreate customers" => DdlScripts.RecreateTable(details, SqlDialectKind.PostgreSql),
            "recreate primary key customers" => DdlScripts.RecreatePrimaryKey(details, SqlDialectKind.PostgreSql),
            _ => DdlScripts.RecreateIndex(details, SqlDialectKind.PostgreSql, details.Indexes!.Single(i => i.Name == "ix_customers")),
        };
        Assert.Equal(expected, query.Text);
        Assert.Empty(_runners.Made.SelectMany(runner => runner.Runs));
        Assert.False(query.IsModified);
        Assert.Equal(2, _window.Workspace.SelectedConnectionTab!.Tabs.Count);
    }

    [Theory]
    [InlineData("Drop and recreate primary key", "This table has no primary key to recreate.")]
    [InlineData("Drop and recreate index", "This table has no standalone indexes to recreate.")]
    public void Pending_ddl_reports_missing_primary_key_or_standalone_index(string command, string message)
    {
        var customers = Ref("sales", "customers");
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => PressAndPlay(Key.F10, PlayerStep.Palette(_ => { Type(command); Press(Key.Enter); })),
            () => _loader.Details[0].Complete(Details(customers, Column(1, "id", "bigint", false))),
        ]);

        Assert.Equal(message, _window.Message);
        Assert.Single(_window.Workspace.SelectedConnectionTab!.Tabs);
    }

    [Fact]
    public void Pending_index_uses_searchable_picker_after_loading_and_excludes_constraint_indexes()
    {
        var customers = Ref("sales", "customers");
        var details = DdlDetails(customers);
        TerminalScreen? picker = null;
        using var player = new DialogPlayer(_app, null, [PlayerStep.Palette(_ =>
        {
            picker = ScreenReader.Read(_app, Width, Height);
            Type("ix_customers");
            Press(Key.Enter);
        })]);
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => PressAndPlay(Key.F10, PlayerStep.Palette(_ => { Type("Drop and recreate index"); Press(Key.Enter); })),
            () => player.Start(),
            () => _loader.Details[0].Complete(details),
        ]);
        player.Finish();

        Assert.Contains("ix_other", AllText(picker!), StringComparison.Ordinal);
        Assert.Contains("ix_customers", AllText(picker!), StringComparison.Ordinal);
        Assert.DoesNotContain("pk_customers", AllText(picker!), StringComparison.Ordinal);
        Assert.Equal("recreate index ix_customers", SelectedQuery()!.Title);
        Assert.Equal(DdlScripts.RecreateIndex(details, SqlDialectKind.PostgreSql, details.Indexes!.Single(i => i.Name == "ix_customers")), SelectedQuery()!.Text);
    }

    private static CatalogDetails DdlDetails(CatalogObjectRef obj) => new(
        obj, [], [Column(1, "id", "bigint", false)],
        [
            new CatalogIndex("pk_customers", "btree", true, true, [new CatalogIndexColumn("id", false)], [], null, false) { ConstraintBacked = true },
            new CatalogIndex("ix_other", "btree", false, false, [new CatalogIndexColumn("id", true)], [], null, false),
            new CatalogIndex("ix_customers", "btree", false, false, [new CatalogIndexColumn("id", false)], [], null, false) { CreateSql = "CREATE INDEX ix_customers ON sales.customers USING btree (id)" },
        ],
        [new CatalogKey("pk_customers", CatalogKeyKind.PrimaryKey, ["id"], null, [], null, null, null, false)], null);

    [Fact]
    public void F10_on_a_view_opens_its_select_at_once_without_a_menu()
    {
        var orders = Ref("sales", "v_open_orders");
        var details = Details(orders, Column(1, "order_id", "bigint", false));
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(View("sales", "v_open_orders"))),
            () => Press(Key.CursorDown),
            () => Press(Key.F10),
            () => Assert.Single(_loader.Details),
            () => _loader.Details[0].Complete(details),
        ]);

        Assert.Equal("select v_open_orders", SelectedQuery()!.Title);
        Assert.Equal(StatementScripts.Select(details, DialectOfAlpha), SelectedQuery()!.Text);
    }

    [Fact]
    public void Alt_D_and_Ctrl_P_work_from_the_catalog_filter_and_outline_F10_writes_from_the_filter_and_Alt_S_does_nothing()
    {
        var orders = Ref("sales", "v_open_orders");
        var details = Details(orders, Column(1, "order_id", "bigint", false));
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(View("sales", "v_open_orders"))),
            () => Assert.True(View.FilterBox.HasFocus),
            () => PressAndPlay(Key.D.WithAlt, PlayerStep.Palette(_ => Press(Key.Esc))),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.Palette(_ => Press(Key.Esc))),
            () => Press(Key.CursorDown),
            () => Assert.False(View.FilterBox.HasFocus),
            () => PressAndPlay(Key.D.WithAlt, PlayerStep.Palette(_ => Press(Key.Esc))),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.Palette(_ => Press(Key.Esc))),
            () => Press(Key.S.WithAlt),
            () => Assert.Empty(_loader.Details),
            () => Press(Key.Tab),
            () => Press(Key.F10),
            () => _loader.Details[0].Complete(details),
        ]);

        Assert.Equal("select v_open_orders", SelectedQuery()!.Title);
    }

    [Fact]
    public void F10_on_a_column_row_of_an_expanded_table_works_on_that_table()
    {
        var customers = Ref("sales", "customers");
        var details = Details(customers, Column(1, "id", "bigint", false));
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(details),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => PressAndPlay(Key.F10, PaletteKeys(Key.CursorDown, Key.CursorDown, Key.Enter)),
        ]);

        Assert.Equal("update customers", SelectedQuery()!.Title);
        Assert.Equal(StatementScripts.Update(details, DialectOfAlpha), SelectedQuery()!.Text);
    }

    [Fact]
    public void F10_on_a_table_whose_details_are_not_loaded_asks_for_them_and_opens_the_statement_when_they_arrive()
    {
        var customers = Ref("sales", "customers");
        var details = Details(customers, Column(1, "id", "bigint", false));
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => PressAndPlay(Key.F10, PaletteKeys(Key.CursorDown, Key.Enter)),
            () =>
            {
                Assert.Single(_loader.Details);
                Assert.Equal([customers], _loader.Details[0].Objects);
                Assert.Single(_window.Workspace.SelectedConnectionTab!.Tabs);
            },
            () => _loader.Details[0].Complete(details),
        ]);

        Assert.Equal("insert customers", SelectedQuery()!.Title);
        Assert.Equal(StatementScripts.Insert(details, DialectOfAlpha), SelectedQuery()!.Text);
    }

    [Fact]
    public void A_failed_details_load_for_a_statement_shows_its_error_and_opens_nothing()
    {
        var customers = Ref("sales", "customers");
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => PressAndPlay(Key.F10, PaletteKeys(Key.Enter)),
            () => _loader.Details[0].Fail("connection 'alpha': could not read the catalog: boom"),
        ]);

        Assert.Equal("connection 'alpha': could not read the catalog: boom", _window.Message);
        Assert.Single(_window.Workspace.SelectedConnectionTab!.Tabs);
        Assert.Equal([customers], _loader.Details[0].Objects);
    }

    [Fact]
    public void Details_with_no_columns_show_the_message_at_once_and_open_nothing()
    {
        var customers = Ref("sales", "customers");
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorRight),
            () => _loader.Details[0].Complete(new CatalogDetails(customers, [], null, null, null, null)),
            // No menu: the message is shown at once, and the key opens nothing.
            () => Press(Key.F10),
        ]);

        Assert.Equal("The provider does not list this table's columns.", _window.Message);
        Assert.Single(_window.Workspace.SelectedConnectionTab!.Tabs);
    }

    [Fact]
    public void F10_on_a_status_line_does_nothing()
    {
        Run([
            .. OpenTab(),
            () => Press(Key.F10),
        ]);

        Assert.Single(_window.Workspace.SelectedConnectionTab!.Tabs);
        Assert.Empty(_loader.Details);
    }

    [Fact]
    public void A_newer_F10_replaces_the_pending_statement()
    {
        var customers = Ref("sales", "customers");
        var details = Details(customers, Column(1, "id", "bigint", false));
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => PressAndPlay(Key.F10, PaletteKeys(Key.CursorDown, Key.Enter)),
            () => PressAndPlay(Key.F10, PaletteKeys(Key.CursorDown, Key.CursorDown, Key.Enter)),
            () => _loader.Details[0].Complete(details),
        ]);

        Assert.Single(_loader.Details);
        Assert.Equal("update customers", SelectedQuery()!.Title);
        Assert.Equal(2, _window.Workspace.SelectedConnectionTab!.Tabs.Count);
    }

    [Fact]
    public void Collapsing_the_object_drops_its_pending_statement()
    {
        var customers = Ref("sales", "customers");
        var details = Details(customers, Column(1, "id", "bigint", false));
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Press(Key.CursorDown),
            () => PressAndPlay(Key.F10, PaletteKeys(Key.CursorDown, Key.Enter)),
            () => Press(Key.CursorLeft),
            () => _loader.Details[0].Complete(details),
        ]);

        Assert.Null(SelectedQuery());
        Assert.Single(_window.Workspace.SelectedConnectionTab!.Tabs);
    }

    [Fact]
    public void The_palette_offers_the_statement_key_on_F10()
    {
        Run([
            .. OpenTab(),
            () => _loader.Listings[0].Complete(Listing(Table("sales", "customers"))),
            () => Assert.Equal(Key.F10, View.PaletteCommands.Single(command => command.Name == "Statement…").Key),
        ]);
    }

    private Action[] DefinitionQuery() =>
    [
        () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
        () => _schemas.NamesLoads[0].Complete(new DbSchema(["sales"],
            [new("sales", "customers", SchemaObjectKind.Table), new("sales", "orders", SchemaObjectKind.Table)], [], ["sales"], false)),
        () => Press(Key.N.WithCtrl),
        () =>
        {
            var editor = _window.EditorFor(SelectedQuery()!)!;
            editor.Text = "select * from sales.customers join orders";
            editor.CaretOffset = editor.Text.IndexOf("customers", StringComparison.Ordinal) + 2;
            Press(Key.F12);
        },
    ];

    [Fact]
    public void F12_context_menu_shows_definition_at_the_right_click_without_moving_the_caret()
    {
        var orders = Ref("sales", "orders");
        var screens = Run([
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _schemas.NamesLoads[0].Complete(new DbSchema(["sales"],
                [new("sales", "customers", SchemaObjectKind.Table), new("sales", "orders", SchemaObjectKind.Table)], [], ["sales"], false)),
            () => Press(Key.N.WithCtrl),
            () =>
            {
                var editor = _window.EditorFor(SelectedQuery()!)!;
                editor.Text = "select * from customers join orders";
                editor.SelectRange(editor.Text.IndexOf("customers", StringComparison.Ordinal), 2);
            },
            () =>
            {
                var editor = _window.EditorFor(SelectedQuery()!)!;
                var position = editor.ViewportToScreen(new System.Drawing.Point(editor.Text.IndexOf("orders", StringComparison.Ordinal) + 2, 0));
                _app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = position });
                Assert.Equal(editor.Text.IndexOf("customers", StringComparison.Ordinal) + 2, editor.CaretOffset);
                Assert.Equal("cu", editor.SelectedText);
            },
            () =>
            {
                var editor = _window.EditorFor(SelectedQuery()!)!;
                var menu = editor.ContextMenu!.Root!;
                var item = menu.SubViews.OfType<MenuItem>().Single(i => i.Title == "Show definition");
                Assert.Equal(Key.F12, item.Key);
                var position = item.ViewportToScreen(new System.Drawing.Point(1, 0));
                _app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonPressed, ScreenPosition = position });
                _app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonReleased, ScreenPosition = position });
                Assert.False(editor.ContextMenu.Visible);
            },
            () => _loader.Details[0].Complete(Details(orders, Column(1, "order_id", "int", false))),
        ]);

        Assert.Contains("Undo", AllText(screens[5]));
        Assert.Contains("Copy", AllText(screens[5]));
        Assert.Contains("Paste", AllText(screens[5]));
        Assert.Contains("Show definition", AllText(screens[5]));
        Assert.Contains("F12", AllText(screens[5]));
        Assert.Contains("order_id", AllText(screens[^1]));
        Assert.Equal([orders], ((ResultsPane)_window.ResultsView).Definitions!.Outline.Listing!.Objects.Select(item => item.Ref));
    }

    [Fact]
    public void F12_uses_the_caret_after_a_dismissed_mouse_menu()
    {
        var customers = Ref("sales", "customers");
        Run([
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _schemas.NamesLoads[0].Complete(new DbSchema(["sales"],
                [new("sales", "customers", SchemaObjectKind.Table), new("sales", "orders", SchemaObjectKind.Table)], [], ["sales"], false)),
            () => Press(Key.N.WithCtrl),
            () =>
            {
                var editor = _window.EditorFor(SelectedQuery()!)!;
                editor.Text = "select * from customers join orders";
                editor.CaretOffset = editor.Text.IndexOf("customers", StringComparison.Ordinal) + 2;
            },
            () =>
            {
                var editor = _window.EditorFor(SelectedQuery()!)!;
                var position = editor.ViewportToScreen(new System.Drawing.Point(editor.Text.IndexOf("orders", StringComparison.Ordinal) + 2, 0));
                _app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = position });
            },
            () => Press(Key.Esc),
            () => Press(Key.F12),
            () => _loader.Details[0].Complete(Details(customers, Column(1, "customer_id", "int", false))),
        ]);

        Assert.Equal([customers], ((ResultsPane)_window.ResultsView).Definitions!.Outline.Listing!.Objects.Select(item => item.Ref));
    }

    [Fact]
    public void F12_appends_definitions_in_order_before_a_run_and_revisits_a_table()
    {
        var customers = Ref("sales", "customers");
        var orders = Ref("sales", "orders");
        var screens = Run([
            .. DefinitionQuery(),
            () =>
            {
                var editor = _window.EditorFor(SelectedQuery()!)!;
                Assert.True(editor.HasFocus);
                editor.CaretOffset = editor.Text.Length;
                Press(Key.F12);
            },
            () => _loader.Details[0].Complete(Details(customers, Column(1, "customer_id", "int", false))),
            () => _loader.Details[1].Complete(Details(orders, Column(1, "order_id", "bigint", false))),
            () => Press(Key.F12),
            () => Press(Key.F6),
            () => Press(Key.Home),
            () => Press(Key.CursorLeft),
            () => Press(Key.Tab),
        ]);
        Assert.Contains("Definitions", AllText(screens[4]));
        Assert.Contains("order_id", AllText(screens[7]));
        Assert.True(_window.EditorFor(SelectedQuery()!)!.HasFocus);
        var outline = ((ResultsPane)_window.ResultsView).Definitions!.Outline;
        Assert.Equal([customers, orders], outline.Listing!.Objects.Select(item => item.Ref));
        Assert.False(outline.IsExpanded(customers));
        Assert.True(outline.IsExpanded(orders));
        Assert.Equal(2, _loader.Details.Count);
        Assert.Single(_loader.Listings);
        Assert.Empty(_runners.Made);
    }

    [Fact]
    public void F12_unknown_table_preserves_existing_definition_without_loading_details_again()
    {
        var customers = Ref("sales", "customers");
        var screens = Run([
            .. DefinitionQuery(),
            () => _loader.Details[0].Complete(Details(customers, Column(1, "customer_id", "int", false))),
            () =>
            {
                var editor = _window.EditorFor(SelectedQuery()!)!;
                editor.Text = "select * from missing_table";
                editor.CaretOffset = editor.Text.Length;
                Press(Key.F12);
            },
        ]);

        Assert.Contains("customer_id", AllText(screens[^1]));
        Assert.Equal([customers], ((ResultsPane)_window.ResultsView).Definitions!.Outline.Listing!.Objects.Select(item => item.Ref));
        Assert.Single(_loader.Details);
    }

    [Fact]
    public void F12_preserves_definitions_across_runs_and_supports_tab_navigation()
    {
        Run([
            .. DefinitionQuery(),
            () =>
            {
                var results = _window.ResultsOf(SelectedQuery()!)!;
                results.Start(TimeSpan.Zero);
                results.ResultSetStarted(0, []);
                _window.RefreshResults();
            },
            () => Press(Key.Tab.WithShift),
            () =>
            {
                Assert.True(_window.ResultsOf(SelectedQuery()!)!.DefinitionsSelected);
                Press(Key.CursorLeft.WithAlt);
            },
            () =>
            {
                Assert.True(_window.ResultsOf(SelectedQuery()!)!.MessagesSelected);
                Press(Key.Tab);
            },
            () =>
            {
                Assert.True(_window.ResultsOf(SelectedQuery()!)!.DefinitionsSelected);
                Press(Key.Tab);
            },
        ]);
        Assert.True(_window.EditorFor(SelectedQuery()!)!.HasFocus);
    }

    [Fact]
    public void F12_is_local_to_the_query_and_close_cancels_its_load()
    {
        Run([
            .. DefinitionQuery(),
            () => Press(Key.N.WithCtrl),
            () =>
            {
                Assert.Null(((ResultsPane)_window.ResultsView).Definitions);
                Press(Key.F4.WithCtrl);
            },
            () =>
            {
                Assert.NotNull(((ResultsPane)_window.ResultsView).Definitions);
                _window.EditorFor(SelectedQuery()!)!.Text = "";
                Press(Key.F4.WithCtrl);
            },
        ]);
        Assert.True(_loader.Details[0].Token.IsCancellationRequested);
    }

    private QueryTab? SelectedQuery() => _window.Workspace.SelectedQueryTab;

    // The dialect of the connection "alpha", as the statements are written in it.
    private static SqlDialectKind? DialectOfAlpha => SqlVocabulary.For(WorkspaceTests.Spec("alpha").ProviderInfo.Dialect)?.Dialect;

    // The text of every row of a screen, one line each, for the assertions that a text is not drawn anywhere.
    private static string AllText(TerminalScreen screen) => string.Join("\n", Enumerable.Range(0, Height).Select(screen.Text));

    private List<TerminalScreen> Run(params Action[] steps) => TerminalHarness.RunWindow(_app, _window, Width, Height, steps);

    // The attribute of the cell where the text starts on a row of the screen; the text must be on the row.
    private static Terminal.Gui.Drawing.Attribute CellOf(TerminalScreen screen, int row, string text)
    {
        int column = screen.Text(row).IndexOf(text, StringComparison.Ordinal);
        Assert.True(column >= 0, $"\"{text}\" is not on row {row}.");
        return screen.Cells[row][column].Attribute;
    }

    // The row that shows the text, or -1 when no row does (TerminalScreen.RowOf throws instead).
    private static int Find(TerminalScreen screen, string text)
    {
        for (int row = 0; row < Height; row++)
        {
            if (screen.Text(row).Contains(text, StringComparison.Ordinal))
            {
                return row;
            }
        }

        return -1;
    }

    // The tab's view is made by the window's definition of the kind, and kept for the assertions.
    private IReadOnlyList<BuiltInTabDefinition> Tracked(ProviderInfo provider) =>
        BuiltInTabs.For(provider).Select(definition => definition with
        {
            Create = context =>
            {
                var view = (TablesAndViewsView)definition.Create(context);
                _views.Add(view);
                return view;
            },
        }).ToList();

    // Types the text into the focused view, one key at a time, as the terminal does.
    private void Type(string text)
    {
        foreach (char ch in text)
        {
            Press(new Key(ch));
        }
    }

    // Plays the steps in the dialogs that the key opens; the key returns when they have all run, and the steps' failures are rethrown.
    private PlayerStep PaletteKeys(params Key[] keys) => PlayerStep.Palette(_ =>
    {
        foreach (Key key in keys)
        {
            Press(key);
        }
    });

    private void PressAndPlay(Key key, params PlayerStep[] steps)
    {
        using var player = new DialogPlayer(_app, null, steps);
        player.Start();
        Press(key);
        player.Finish();
    }

    /// <summary>Presses a key through the application's keyboard, as the terminal does.</summary>
    private void Press(Key key) => _app.Keyboard.RaiseKeyDownEvent(key);

    private void RightClick(int row) => _app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = new(5, row) });

    private void RightClickAndPlay(int row, params PlayerStep[] steps)
    {
        using var player = new DialogPlayer(_app, null, steps);
        player.Start();
        RightClick(row);
        player.Finish();
    }

    /// <summary>Clicks a column of a row of the screen with the real input pipeline.</summary>
    private void Click(int column, int row) => _app.InjectSequence(InputInjectionExtensions.LeftButtonClick(new(column, row)));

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
