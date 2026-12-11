using System.Drawing;
using Dbx.Core.Config;
using Dbx.Core.Schema;
using Dbx.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.Testing;
using Terminal.Gui.ViewBase;

namespace Dbx.Tests;

/// <summary>
/// The completion of the query editor in the main window at 80 by 24 with the fake driver: the popup's rows and colours as drawn, each key's
/// effect (open, move, accept, close), the undo of an accept, the clicks, the placements, and the closing when the tab changes.
/// </summary>
[Collection("Terminal GUI")]
public sealed class QueryEditorTests : IDisposable
{
    private const int Width = 80;
    private const int Height = 24;

    // The editor's first row, below the top row and the rule, and the popup's first row below the caret's row.
    private const int EditorTop = 2;
    private const int PopupTop = 3;

    private static readonly SchemaObject SalesOrders = new("sales", "orders", SchemaObjectKind.Table);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dbx-tests", Guid.NewGuid().ToString("N"));
    private readonly string _path;
    private readonly IApplication _app;
    private readonly FakeSchemaLoader _loader = new();
    private readonly MainWindow _window;
    private bool _disposed;

    public QueryEditorTests()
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
            runners: _ => new FakeQueryRunnerFactory(),
            schemas: _ => _loader,
            builtInTabs: _ => []);
    }

    [Fact]
    public void F5_closes_an_open_popup_so_that_no_popup_stays_over_the_run()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("se"),
            () => Assert.True(ShownEditor().Completion.IsOpen),
            () => Press(Key.F5));

        QueryEditor editor = ShownEditor();
        Assert.False(editor.Completion.IsOpen);
        Assert.False(editor.Popup.Visible);
    }

    [Fact]
    public void Typing_se_opens_a_suggesting_popup_below_the_caret_with_the_arrow_on_the_first_row_and_no_selection_background()
    {
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("se"));

        QueryEditor editor = ShownEditor();
        Assert.True(editor.Completion.IsOpen);
        Assert.Equal(CompletionMode.Suggesting, editor.Completion.Mode);
        Assert.Equal("security", editor.Completion.SelectedItem);
        TerminalScreen screen = screens[^1];
        Assert.Equal("se", screen.Text(EditorTop));
        Assert.Equal("▸ ⋄ security", screen.Text(PopupTop));
        Assert.Equal("  ⋄ select", screen.Text(PopupTop + 1));
        Assert.NotEqual(AppLook.DialogScheme.Focus.Background, screen.At("▸ ⋄ security").Background);
    }

    [Fact]
    public void The_caret_position_is_current_once_the_editor_has_drawn()
    {
        // The position is set by the editor's draw: a read right after the key, before any draw, still has the old column.
        Point? beforeDraw = null;
        Point? afterDraw = null;
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () =>
            {
                Type("se");
                beforeDraw = ShownEditor().Cursor.Position;
            },
            () => afterDraw = ShownEditor().Cursor.Position);

        Assert.Equal(new Point(0, EditorTop), beforeDraw);
        Assert.Equal(new Point(2, EditorTop), afterDraw);
    }

    [Fact]
    public void Committing_with_Ctrl_Space_selects_the_first_item_and_the_arrow_row_has_the_selection_background()
    {
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("se"),
            () => Press(Key.Space.WithCtrl));

        Assert.Equal(CompletionMode.Committing, ShownEditor().Completion.Mode);
        Assert.Equal(AppLook.DialogScheme.Focus.Background, screens[^1].At("▸ ⋄ security").Background);
        Assert.Equal(AppLook.DialogScheme.Normal.Background, screens[^1].At("⋄ select").Background);
    }

    [Fact]
    public void Space_in_suggesting_mode_types_a_space_and_closes_the_popup_without_inserting()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("se"),
            () => Press(Key.Space));

        QueryEditor editor = ShownEditor();
        Assert.Equal("se ", editor.Text);
        Assert.False(editor.Completion.IsOpen);
        Assert.False(editor.Popup.Visible);
    }

    [Fact]
    public void Ctrl_Space_on_sel_then_Space_inserts_select_and_the_space()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("sel"),
            () => Press(Key.Space.WithCtrl),
            () => Press(Key.Space));

        QueryEditor editor = ShownEditor();
        Assert.Equal("select ", editor.Text);
        Assert.Equal(editor.Text.Length, editor.CaretOffset);
        Assert.False(editor.Completion.IsOpen);
    }

    [Fact]
    public void Upper_case_SEL_with_Ctrl_Space_then_Space_inserts_SELECT_with_the_space()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("SEL"),
            () => Press(Key.Space.WithCtrl),
            () => Press(Key.Space));

        Assert.Equal("SELECT ", ShownEditor().Text);
    }

    [Fact]
    public void Down_then_Enter_inserts_the_second_item_and_the_popup_closes()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("se"),
            () => Press(Key.CursorDown),
            () => Assert.Equal(CompletionMode.Committing, ShownEditor().Completion.Mode),
            () => Press(Key.Enter));

        QueryEditor editor = ShownEditor();
        Assert.Equal("select", editor.Text);
        Assert.False(editor.Completion.IsOpen);
    }

    [Fact]
    public void Tab_inserts_the_selected_item_and_the_editor_keeps_the_focus()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("se"),
            () => Press(Key.Tab));

        QueryEditor editor = ShownEditor();
        Assert.Equal("security", editor.Text);
        Assert.False(editor.Completion.IsOpen);
        Assert.True(editor.HasFocus);
        Assert.False(_window.ResultsView.HasFocus);
    }

    [Fact]
    public void Esc_closes_the_popup_keeps_the_focus_and_changes_nothing_else()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("se"),
            () => Press(Key.Esc));

        QueryEditor editor = ShownEditor();
        Assert.False(editor.Completion.IsOpen);
        Assert.Equal("se", editor.Text);
        Assert.True(editor.HasFocus);
        Assert.False(_window.ResultsView.HasFocus);
    }

    [Fact]
    public void With_the_popup_closed_Tab_moves_the_focus_to_the_results_pane()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Press(Key.Tab));

        Assert.True(_window.ResultsView.HasFocus);
    }

    [Fact]
    public void Typing_inside_a_comment_does_not_open_the_popup()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("-- se"));

        QueryEditor editor = ShownEditor();
        Assert.False(editor.Completion.IsOpen);
        Assert.Equal("-- se", editor.Text);
    }

    [Fact]
    public void Typing_inside_a_string_does_not_open_the_popup()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("'se"));

        Assert.False(ShownEditor().Completion.IsOpen);
    }

    [Fact]
    public void A_placeholder_dot_opens_the_popup_with_the_connections_variables()
    {
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WithVariables()),
            () => Press(Key.N.WithCtrl),
            () => Type("{{."));

        QueryEditor editor = ShownEditor();
        Assert.True(editor.Completion.IsOpen);
        Assert.Equal(["schema", "table"], editor.Completion.Result!.Items.Select(item => item.Text));
        Assert.Equal("▸ ∗ schema", screens[^1].Text(PopupTop));
    }

    [Fact]
    public void A_placeholder_at_opens_the_popup_with_the_parameter_names_the_text_uses()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("{{@id}} "),
            () => Type("{{@"));

        QueryEditor editor = ShownEditor();
        Assert.True(editor.Completion.IsOpen);
        Assert.Equal(["id"], editor.Completion.Result!.Items.Select(item => item.Text));
    }

    [Fact]
    public void Backspace_refilters_an_open_popup_and_does_not_open_a_closed_one()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("sel"),
            () => Press(Key.Backspace));

        QueryEditor editor = ShownEditor();
        Assert.Equal("se", editor.Text);
        Assert.True(editor.Completion.IsOpen);
        Assert.Equal(10, editor.Completion.Count);
    }

    [Fact]
    public void Backspace_does_not_open_a_popup_that_was_closed()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("sel"),
            () => Press(Key.Esc),
            () => Press(Key.Backspace));

        QueryEditor editor = ShownEditor();
        Assert.Equal("se", editor.Text);
        Assert.False(editor.Completion.IsOpen);
    }

    [Fact]
    public void A_paste_of_a_word_does_not_open_the_popup()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () =>
            {
                _app.Driver!.Clipboard = new TextClipboard("secret");
                Press(Key.V.WithCtrl);
            });

        QueryEditor editor = ShownEditor();
        Assert.Equal("secret", editor.Text);
        Assert.False(editor.Completion.IsOpen);
    }

    [Fact]
    public void A_dot_typed_over_a_selected_dot_and_column_opens_the_columns_of_the_alias()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _loader.NamesLoads[0].Complete(SalesNames()),
            () => Press(Key.N.WithCtrl),
            () => ShownEditor().Text = "select o.id from sales.orders o",
            () => _loader.ColumnLoads[0].Complete(SalesColumns()),
            () => SelectInEditor(".id"),
            () => Type("."));

        QueryEditor editor = ShownEditor();
        Assert.Equal("select o. from sales.orders o", editor.Text);
        Assert.True(editor.Completion.IsOpen);
        Assert.Equal(CompletionMode.Suggesting, editor.Completion.Mode);
        Assert.Equal(new[] { "id", "total" }, editor.Completion.Result!.Items.Select(item => item.Text));
    }

    [Fact]
    public void A_letter_typed_over_a_selection_opens_the_popup_as_it_does_without_one()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _loader.NamesLoads[0].Complete(SalesNames()),
            () => Press(Key.N.WithCtrl),
            () => ShownEditor().Text = "sx",
            () => ShownEditor().SelectRange(1, 1),
            () => Type("e"));

        QueryEditor editor = ShownEditor();
        Assert.Equal("se", editor.Text);
        Assert.True(editor.Completion.IsOpen);
        Assert.Equal(CompletionMode.Suggesting, editor.Completion.Mode);
        Assert.Equal("security", editor.Completion.SelectedItem);
    }

    [Fact]
    public void A_paste_of_a_dot_over_a_selection_does_not_open_the_columns()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _loader.NamesLoads[0].Complete(SalesNames()),
            () => Press(Key.N.WithCtrl),
            () => ShownEditor().Text = "select o.id from sales.orders o",
            () => _loader.ColumnLoads[0].Complete(SalesColumns()),
            () => SelectInEditor(".id"),
            () =>
            {
                _app.Driver!.Clipboard = new TextClipboard(".");
                Press(Key.V.WithCtrl);
            });

        QueryEditor editor = ShownEditor();
        Assert.Equal("select o. from sales.orders o", editor.Text);
        Assert.False(editor.Completion.IsOpen);
    }

    [Fact]
    public void One_Ctrl_Z_after_an_accept_restores_the_typed_word()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("sel"),
            () => Press(Key.Space.WithCtrl),
            () => Press(Key.Enter),
            () => Assert.Equal("select", ShownEditor().Text),
            () => Press(Key.Z.WithCtrl));

        Assert.Equal("sel", ShownEditor().Text);
    }

    [Fact]
    public void Ctrl_K_comments_the_caret_line_and_a_second_Ctrl_K_uncomments_it()
    {
        // Each press toggles once: the editor takes Ctrl+K, so the window does not run the command a second time.
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => SetEditor("alpha\nbeta\ngamma", caret: 8),
            () => Press(Key.K.WithCtrl),
            () => Assert.Equal("alpha\n-- beta\ngamma", ShownEditor().Text),
            () => Press(Key.K.WithCtrl),
            () => Assert.Equal("alpha\nbeta\ngamma", ShownEditor().Text));

        Assert.Equal(8, ShownEditor().CaretOffset);
    }

    [Fact]
    public void Ctrl_K_with_a_multi_line_selection_comments_its_lines_and_keeps_the_selection_on_its_text()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => SetEditor("alpha\nbeta\ngamma", caret: 0),
            () => ShownEditor().SelectRange(0, 10),
            () => Press(Key.K.WithCtrl));

        QueryEditor editor = ShownEditor();
        Assert.Equal("-- alpha\n-- beta\ngamma", editor.Text);
        Assert.Equal("-- alpha\n-- beta", editor.SelectedText);
        Assert.Equal(16, editor.CaretOffset);
    }

    [Fact]
    public void A_backward_selection_is_restored_forward_with_the_caret_at_its_end()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => SetEditor("alpha\nbeta\ngamma", caret: 10),
            () =>
            {
                for (int i = 0; i < 10; i++)
                {
                    Press(Key.CursorLeft.WithShift);
                }
            },
            () => Press(Key.K.WithCtrl));

        QueryEditor editor = ShownEditor();
        Assert.Equal("-- alpha\n-- beta\ngamma", editor.Text);
        Assert.Equal(0, editor.SelectionStart);
        Assert.Equal(16, editor.SelectionEnd);
        Assert.Equal(16, editor.CaretOffset);
    }

    [Fact]
    public void A_selection_ending_at_column_0_of_the_next_line_leaves_that_line_out()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => SetEditor("alpha\nbeta\ngamma", caret: 0),
            () => ShownEditor().SelectRange(0, 6),
            () => Press(Key.K.WithCtrl));

        QueryEditor editor = ShownEditor();
        Assert.Equal("-- alpha\nbeta\ngamma", editor.Text);
        Assert.Equal("-- alpha\n", editor.SelectedText);
    }

    [Fact]
    public void One_Ctrl_Z_after_a_comment_restores_the_lines()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => SetEditor("alpha\nbeta\ngamma", caret: 0),
            () => ShownEditor().SelectRange(0, 16),
            () => Press(Key.K.WithCtrl),
            () => Assert.Equal("-- alpha\n-- beta\n-- gamma", ShownEditor().Text),
            () => Press(Key.Z.WithCtrl));

        Assert.Equal("alpha\nbeta\ngamma", ShownEditor().Text);
    }

    [Fact]
    public void Ctrl_K_in_a_read_only_editor_changes_nothing()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => SetEditor("alpha", caret: 2),
            () => ShownEditor().ReadOnly = true,
            () => Press(Key.K.WithCtrl));

        Assert.Equal("alpha", ShownEditor().Text);
        Assert.Equal(2, ShownEditor().CaretOffset);
    }

    [Fact]
    public void Ctrl_K_on_a_blank_line_puts_the_prefix_at_its_start()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => SetEditor("alpha\n\ngamma", caret: 6),
            () => Press(Key.K.WithCtrl));

        Assert.Equal("alpha\n-- \ngamma", ShownEditor().Text);
        Assert.Equal(9, ShownEditor().CaretOffset);
    }

    [Fact]
    public void The_caret_stays_on_its_character_when_the_prefix_is_removed()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => SetEditor("-- alpha", caret: 7),
            () => Press(Key.K.WithCtrl));

        QueryEditor editor = ShownEditor();
        Assert.Equal("alpha", editor.Text);
        Assert.Equal(4, editor.CaretOffset);
        Assert.Equal('a', editor.Text[editor.CaretOffset]);
    }

    [Fact]
    public void A_caret_inside_the_removed_prefix_goes_to_the_start_of_the_line()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => SetEditor("-- alpha", caret: 1),
            () => Press(Key.K.WithCtrl));

        Assert.Equal("alpha", ShownEditor().Text);
        Assert.Equal(0, ShownEditor().CaretOffset);
    }

    [Fact]
    public void Ctrl_K_closes_an_open_completion_popup_and_does_not_reopen_it()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("se"),
            () => Assert.True(ShownEditor().Completion.IsOpen),
            () => Press(Key.K.WithCtrl));

        QueryEditor editor = ShownEditor();
        Assert.Equal("-- se", editor.Text);
        Assert.False(editor.Completion.IsOpen);
        Assert.False(editor.Popup.Visible);
    }

    [Fact]
    public void A_click_on_a_row_inserts_its_item()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("se"),
            () => Click(4, PopupTop + 1));

        QueryEditor editor = ShownEditor();
        Assert.Equal("select", editor.Text);
        Assert.False(editor.Completion.IsOpen);
    }

    [Fact]
    public void Switching_to_another_query_tab_closes_the_popup_of_the_one_left()
    {
        QueryEditor? typing = null;
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Press(Key.N.WithCtrl),
            () =>
            {
                Type("se");
                typing = ShownEditor();
            },
            () => Press(Key.PageUp.WithCtrl));

        Assert.NotSame(typing, ShownEditor());
        Assert.False(typing!.Completion.IsOpen);
        Assert.False(typing.Popup.Visible);
        Assert.False(ShownEditor().Completion.IsOpen);
    }

    [Fact]
    public void Near_the_bottom_of_the_window_the_popup_opens_above_the_caret()
    {
        // At seven rows (the top row, the rule, then the editor and the hints) the editor shows three rows, the caret is on the third, and three items leave no room below the caret.
        List<TerminalScreen> screens = TerminalHarness.RunWindow(
            _app,
            _window,
            Width,
            7,
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Press(Key.Enter),
            () => Press(Key.Enter),
            () => Type("ta"));

        QueryEditor editor = ShownEditor();
        Assert.True(editor.Completion.IsOpen);
        Assert.Equal(3, editor.Completion.VisibleRows);
        // The popup is 16 columns wide (the longest item, the arrow gutter, the kind symbol and a space to spare), and the tab row's text shows past it.
        TerminalScreen screen = screens[^1];
        Assert.Equal("ta", screen.Text(4));
        Assert.StartsWith("▸ ⋄ table ", screen.Text(1), StringComparison.Ordinal);
        Assert.StartsWith("  ⋄ tablesample", screen.Text(2), StringComparison.Ordinal);
        Assert.StartsWith("  ƒ tan", screen.Text(3), StringComparison.Ordinal);
    }

    // The theme's code colours for keywords and functions (Terminal.Gui's base scheme, as the editor's highlighting draws them), written out so that
    // the test does not read them from the scheme the popup reads.
    private static readonly Terminal.Gui.Drawing.Color KeywordColour = new Terminal.Gui.Drawing.Attribute("#569cd6", "None").Foreground;
    private static readonly Terminal.Gui.Drawing.Color FunctionColour = new Terminal.Gui.Drawing.Attribute("#dcdcaa", "None").Foreground;

    [Fact]
    public void Each_row_is_the_arrow_gutter_then_the_kind_symbol_in_its_role_colour_then_the_text()
    {
        // "ta" on PostgreSQL: "table" and "tablesample" are keywords, "tan" a function (the design's symbols for those kinds).
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("ta"));

        TerminalScreen screen = screens[^1];
        Assert.Equal("▸ ⋄ table", screen.Text(PopupTop));
        Assert.Equal("  ⋄ tablesample", screen.Text(PopupTop + 1));
        Assert.Equal("  ƒ tan", screen.Text(PopupTop + 2));
        Assert.Equal(KeywordColour, screen.At("⋄ table").Foreground);
        Assert.Equal(FunctionColour, screen.At("ƒ tan").Foreground);
        Assert.Equal(AppLook.DialogScheme.Normal.Foreground, screen.At("table").Foreground);
    }

    [Fact]
    public void The_kind_symbol_keeps_its_role_colour_on_the_selected_row_with_the_selection_background()
    {
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Type("ta"),
            () => Press(Key.Space.WithCtrl));

        TerminalScreen screen = screens[^1];
        Assert.Equal(AppLook.DialogScheme.Focus.Background, screen.At("⋄ table").Background);
        Assert.Equal(KeywordColour, screen.At("⋄ table").Foreground);
        Assert.Equal(AppLook.DialogScheme.Focus.Background, screen.At("table").Background);
    }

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

    /// <summary>Sets the text of the shown editor and puts the caret at an offset, for the tests of the editor's commands.</summary>
    /// <param name="text">The text.</param>
    /// <param name="caret">The caret's offset.</param>
    private void SetEditor(string text, int caret)
    {
        QueryEditor editor = ShownEditor();
        editor.Text = text;
        editor.CaretOffset = caret;
    }

    /// <summary>Selects the first occurrence of a text in the shown editor, with the caret at its end.</summary>
    /// <param name="text">The text to select.</param>
    private void SelectInEditor(string text)
    {
        QueryEditor editor = ShownEditor();
        int start = editor.Text.IndexOf(text, StringComparison.Ordinal);
        editor.SelectRange(start, text.Length);
    }

    /// <summary>The names of a schema with one table, <c>sales.orders</c>, for the alias tests.</summary>
    private static DbSchema SalesNames() => new(["sales"], [SalesOrders], [], ["sales"], objectCapReached: false);

    /// <summary>The columns of <c>sales.orders</c>, <c>id</c> and <c>total</c>.</summary>
    private static Dictionary<SchemaObject, IReadOnlyList<SchemaColumn>> SalesColumns() => new()
    {
        [SalesOrders] = [new SchemaColumn("id", "integer", 1), new SchemaColumn("total", "numeric", 2)],
    };

    /// <summary>Clicks a column of a row of the screen with the real input pipeline.</summary>
    private void Click(int column, int row) => _app.InjectSequence(InputInjectionExtensions.LeftButtonClick(new(column, row)));

    /// <summary>The editor of the shown query tab.</summary>
    private QueryEditor ShownEditor() => _window.EditorFor(_window.Workspace.SelectedQueryTab!)!;

    /// <summary>A PostgreSQL connection with two variables, <c>schema</c> and <c>table</c>, for the placeholder tests.</summary>
    private ConnectionSpec WithVariables() => DbxConfigFile.Parse(
        _path,
        "{ \"connections\": { \"vars\": { \"provider\": \"Npgsql\", \"connectionString\": \"Host=postgres;Database=vars\", \"variables\": { \"table\": \"t\", \"schema\": \"public\" } } } }")
        .Connections[0];

    /// <summary>A clipboard that holds a fixed text, so that a paste takes it.</summary>
    private sealed class TextClipboard(string text) : ClipboardBase
    {
        public override bool IsSupported => true;

        protected override string GetClipboardDataImpl() => text;

        protected override void SetClipboardDataImpl(string value)
        {
        }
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
