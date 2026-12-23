using System.Text;
using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Csvedit.Tui;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Csvedit.Tests;

/// <summary>
/// The cell editing of the window, driven by the keys and read back from the screen and the document: the inline field (F2, Enter, typing, Tab,
/// Esc), the multi-line editor, the header rename, clearing, cut, paste (Ctrl+V and the terminal's paste), undo and redo, the unsaved mark of the session,
/// and the gutter marks and notes of malformed and inserted rows.
/// </summary>
/// <remarks>
/// The keys go to the focused view (<c>Keyboard.RaiseKeyDownEvent</c>), so typing reaches the inline field when it is open. A dialog is watched by
/// <see cref="DialogWatch"/>, which fails a test whose dialog does not open. The window is disposed when a run ends, so the document is read in the
/// steps, and a refusal is caught there.
/// </remarks>
[Collection("Terminal GUI")]
public sealed class CellEditingTests : IDisposable
{
    // The window is 60 columns by 10 rows, as in the window's other tests: the header on row 0, the rows below, the message line on row 8 (its
    // right part is the position) and the hints on row 9.
    private const int Width = 60;
    private const int Height = 10;
    private const int MessageRow = 8;

    // A header and three rows: the first column numeric, the second text, the third numeric.
    private const string Small = "id,name,amount\n1,Ann,10.5\n2,Bob,7\n3,Cy,100\n";

    // A layout of a file without a header, with the comma delimiter and LF line breaks, for the files the guess would read with a header.
    private static readonly CsvLayout NoHeaderLayout = new(',', 0, false, CsvEncoding.Utf8, "\n", false);

    private readonly List<string> _folders = [];
    private readonly List<CsvDocument> _documents = [];

    [Fact]
    public void F2_opens_the_field_with_the_value_and_Enter_commits_it_moves_down_and_marks_the_document_dirty()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.EditKey),
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(new Key('9'));
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            });

        Assert.Equal("19", session.Window.Document.Rows.Fields(0)[0]);
        Assert.Equal("row 2 / 3  col 1 / 3", WindowFixture.MessagePosition(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.True(session.Editor.IsDirty);
        Assert.Equal(Line("1         19 │ Ann    │      10.5"), session.Screens[^1].Line(2));
        Assert.Equal("id: 2", WindowFixture.MessageLeft(session.Screens[^1].Line(MessageRow)));
    }

    [Fact]
    public void Ctrl_Z_restores_the_value_and_clears_the_dirty_mark()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.EditKey),
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(new Key('9'));
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            },
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.UndoKey));

        Assert.Equal("1", session.Window.Document.Rows.Fields(0)[0]);
        Assert.Equal("row 1 / 3  col 1 / 3", WindowFixture.MessagePosition(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.False(session.Editor.IsDirty);
    }

    [Fact]
    public void Typing_a_character_opens_the_field_with_that_character_in_place_of_the_value()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            null,
            (app, window) =>
            {
                // The cursor moves to the name "Ann"; the typed x replaces it, and Enter commits.
                window.NewKeyDownEvent(Key.CursorRight);
                app.Keyboard.RaiseKeyDownEvent(new Key('x'));
            },
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Enter));

        Assert.Equal("x", session.Window.Document.Rows.Fields(0)[1]);
        Assert.Equal("row 2 / 3  col 2 / 3", WindowFixture.MessagePosition(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.True(session.Editor.IsDirty);
    }

    [Fact]
    public void Esc_cancels_the_edit_and_changes_nothing()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.EditKey),
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(new Key('9'));
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            });

        Assert.Equal("1", session.Window.Document.Rows.Fields(0)[0]);
        Assert.False(session.Window.IsEditing);
        Assert.Equal("row 1 / 3  col 1 / 3", WindowFixture.MessagePosition(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.False(session.Editor.IsDirty);
    }

    [Fact]
    public void Tab_commits_the_value_and_moves_right()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.EditKey),
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(new Key('9'));
                app.Keyboard.RaiseKeyDownEvent(Key.Tab);
            });

        Assert.Equal("19", session.Window.Document.Rows.Fields(0)[0]);
        Assert.Equal("row 1 / 3  col 2 / 3", WindowFixture.MessagePosition(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.True(session.Editor.IsDirty);
    }

    [Fact]
    public void Committing_an_unchanged_value_is_no_edit()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.EditKey),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Enter));

        Assert.Equal("row 2 / 3  col 1 / 3", WindowFixture.MessagePosition(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.False(session.Editor.IsDirty);
    }

    [Fact]
    public void A_truncated_value_is_refused_with_the_documents_message_and_no_editor_opens()
    {
        OpenedCsv file = Opened("long.csv", $"id,name\n1,{new string('x', 32_768)}\n");

        // At 120 columns the refusal's whole message fits on the message line.
        Session session = RunAt(
            file,
            null,
            120,
            (app, window) =>
            {
                window.NewKeyDownEvent(Key.CursorDown);
                window.NewKeyDownEvent(Key.CursorRight);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.EditKey);
            });

        Assert.False(session.Window.IsEditing);
        Assert.Contains(MainWindow.TruncatedCell, session.Screens[^1].Line(MessageRow), StringComparison.Ordinal);
    }

    [Fact]
    public void The_truncated_refusal_text_is_the_text_the_document_throws()
    {
        OpenedCsv file = Opened("long.csv", $"id,name\n1,{new string('x', 32_768)}\n");
        CsvEditException? refused = null;

        Run(file, null, (_, window) => refused = Assert.Throws<CsvEditException>(() => window.Document.Edit(o => o.SetCells(0, 1, [["y"]]))));

        Assert.Equal(MainWindow.TruncatedCell, refused?.Message);
    }

    [Fact]
    public void The_no_header_refusal_text_is_the_text_the_document_throws()
    {
        OpenedCsv file = Opened("plain.csv", "1,2\n3,4\n");
        CsvEditException? refused = null;

        RunWith(file, NoHeaderLayout, null, Width, (_, window) => refused = Assert.Throws<CsvEditException>(() => window.Document.Edit(o => o.SetHeaderCells(0, ["x"]))));

        Assert.Equal(MainWindow.NoHeader, refused?.Message);
    }

    [Fact]
    public void F2_on_a_value_with_a_line_break_opens_the_multi_line_editor_and_Ctrl_Enter_commits_the_text_with_the_layouts_newline()
    {
        OpenedCsv file = Opened("note.csv", "id,note\n1,\"one\ntwo\"\n");

        Session session = Run(
            file,
            null,
            (app, window) =>
            {
                window.NewKeyDownEvent(Key.CursorRight);
                using var dialog = new DialogWatch(
                    app,
                    "the multi-line editor",
                    view => view is ValueEditorDialog,
                    _ =>
                    {
                        app.Keyboard.RaiseKeyDownEvent(new Key('!'));
                        app.Keyboard.RaiseKeyDownEvent(Key.Enter.WithCtrl);
                    });
                app.Keyboard.RaiseKeyDownEvent(MainWindow.EditKey);
                dialog.Finish();
            });

        Assert.Equal("one\ntwo!", session.Window.Document.Rows.Fields(0)[1]);
        Assert.False(session.Window.IsEditing);
    }

    [Fact]
    public void Shift_F2_opens_the_multi_line_editor_and_Esc_cancels_it()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            null,
            (app, _) =>
            {
                using var dialog = new DialogWatch(
                    app,
                    "the multi-line editor",
                    view => view is ValueEditorDialog,
                    _ => app.Keyboard.RaiseKeyDownEvent(Key.Esc));
                app.Keyboard.RaiseKeyDownEvent(MainWindow.MultilineKey);
                dialog.Finish();
            });

        Assert.False(session.Window.Document.IsDirty);
        Assert.Equal("1", session.Window.Document.Rows.Fields(0)[0]);
    }

    [Fact]
    public void Ctrl_F2_renames_the_cursor_column_in_its_header_cell()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            null,
            (app, window) =>
            {
                window.NewKeyDownEvent(Key.CursorRight);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.RenameKey);
            },
            (app, _) =>
            {
                // The field starts with the name, and the typed character is added where the caret is; the header is the name with the suffix.
                app.Keyboard.RaiseKeyDownEvent(new Key('2'));
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            });

        Assert.Equal("name2", session.Window.Document.Rows.HeaderFields[1]);
        Assert.Contains("name2", session.Screens[^1].Text(1), StringComparison.Ordinal);
        Assert.Equal("row 1 / 3  col 2 / 3", WindowFixture.MessagePosition(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.True(session.Editor.IsDirty);
    }

    [Fact]
    public void Ctrl_F2_on_a_file_without_a_header_is_refused_with_its_message()
    {
        OpenedCsv file = Opened("plain.csv", "1,2\n3,4\n");

        Session session = RunWith(file, NoHeaderLayout, null, Width, (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.RenameKey));

        Assert.False(session.Window.IsEditing);
        Assert.Equal(MainWindow.NoHeader, WindowFixture.MessageLeft(session.Screens[^1].Line(MessageRow)));
    }

    [Fact]
    public void Delete_clears_the_selected_block_and_Ctrl_Z_restores_it_in_one_step()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session cleared = Run(
            file,
            null,
            (app, window) =>
            {
                window.NewKeyDownEvent(Key.CursorRight);
                window.NewKeyDownEvent(Key.CursorDown.WithShift);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.ClearKey);
            });

        Assert.Equal(new[] { "1", "", "10.5" }, cleared.Window.Document.Rows.Fields(0).ToArray());
        Assert.Equal(new[] { "2", "", "7" }, cleared.Window.Document.Rows.Fields(1).ToArray());

        Session restored = Run(
            file,
            null,
            (app, window) =>
            {
                window.NewKeyDownEvent(Key.CursorRight);
                window.NewKeyDownEvent(Key.CursorDown.WithShift);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.ClearKey);
            },
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.UndoKey));

        Assert.Equal(new[] { "1", "Ann", "10.5" }, restored.Window.Document.Rows.Fields(0).ToArray());
        Assert.Equal(new[] { "2", "Bob", "7" }, restored.Window.Document.Rows.Fields(1).ToArray());
        Assert.False(restored.Window.Document.IsDirty);
    }

    [Fact]
    public void Delete_does_not_append_fields_to_a_row_that_is_shorter_than_the_block()
    {
        OpenedCsv file = Opened("ragged.csv", "a,b,c\n1,2,3\n4\n");

        Session session = Run(
            file,
            null,
            (app, window) =>
            {
                // The block of the last two columns of the first two rows: the third row has one field, so it is not touched.
                window.NewKeyDownEvent(Key.CursorRight);
                window.NewKeyDownEvent(Key.CursorRight);
                window.NewKeyDownEvent(Key.CursorDown.WithShift);
                window.NewKeyDownEvent(Key.CursorLeft.WithShift);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.ClearKey);
            });

        Assert.Equal(new[] { "1", "", "" }, session.Window.Document.Rows.Fields(0).ToArray());
        Assert.Equal(new[] { "4" }, session.Window.Document.Rows.Fields(1).ToArray());
    }

    [Fact]
    public void Ctrl_X_copies_the_cell_and_clears_it()
    {
        OpenedCsv file = Opened("data.csv", Small);
        var clipboard = new FakeClipboard();

        Session session = Run(
            file,
            clipboard,
            (app, window) =>
            {
                window.NewKeyDownEvent(Key.CursorRight);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.CutKey);
            });

        Assert.Equal("Ann", clipboard.Text);
        Assert.Equal(string.Empty, session.Window.Document.Rows.Fields(0)[1]);
        Assert.Equal("row 1 / 3  col 2 / 3", WindowFixture.MessagePosition(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.True(session.Editor.IsDirty);
    }

    [Fact]
    public void Ctrl_V_pastes_tab_separated_text_as_a_block_at_the_cursor()
    {
        OpenedCsv file = Opened("data.csv", Small);
        var clipboard = new FakeClipboard();
        clipboard.SetClipboardData("a\tb\nc\td");

        Session session = Run(
            file,
            clipboard,
            (app, window) =>
            {
                window.NewKeyDownEvent(Key.CursorDown);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.PasteKey);
            });

        Assert.Equal("1", session.Window.Document.Rows.Fields(0)[0]);
        Assert.Equal("a", session.Window.Document.Rows.Fields(1)[0]);
        Assert.Equal("b", session.Window.Document.Rows.Fields(1)[1]);
        Assert.Equal("c", session.Window.Document.Rows.Fields(2)[0]);
        Assert.Equal("d", session.Window.Document.Rows.Fields(2)[1]);
    }

    [Fact]
    public void A_paste_starts_at_the_top_left_cell_of_a_selection_that_was_made_upwards_and_selects_the_block()
    {
        OpenedCsv file = Opened("data.csv", Small);
        var clipboard = new FakeClipboard();
        clipboard.SetClipboardData("a\tb");

        Session session = Run(
            file,
            clipboard,
            (app, window) =>
            {
                window.NewKeyDownEvent(Key.End.WithCtrl);
                window.NewKeyDownEvent(Key.CursorRight);
                window.NewKeyDownEvent(Key.CursorUp.WithShift);
                window.NewKeyDownEvent(Key.CursorLeft.WithShift);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.PasteKey);
            });

        Assert.Equal(new[] { "a", "b" }, session.Window.Document.Rows.Fields(1).Take(2).ToArray());
        Assert.Equal("3", session.Window.Document.Rows.Fields(2)[0]);
        Assert.Equal((1, 0), (session.Window.Model.Position.Row, session.Window.Model.Position.Column));
        Assert.Equal((1, 1), (session.Window.Model.Position.AnchorRow, session.Window.Model.Position.AnchorColumn));
    }

    [Fact]
    public void A_paste_after_select_all_starts_at_the_first_cell()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            null,
            (app, window) =>
            {
                window.NewKeyDownEvent(Key.End.WithCtrl);
                window.NewKeyDownEvent(MainWindow.SelectAllKey);
                app.RaisePasteEvent("a\tb");
            });

        Assert.Equal(new[] { "a", "b" }, session.Window.Document.Rows.Fields(0).Take(2).ToArray());
        Assert.Equal((0, 0), (session.Window.Model.Position.Row, session.Window.Model.Position.Column));
    }

    [Fact]
    public void A_pasted_block_that_adds_rows_and_columns_is_selected_and_undo_drops_that()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            null,
            (app, window) =>
            {
                window.NewKeyDownEvent(Key.End.WithCtrl);
                window.NewKeyDownEvent(Key.End);
                app.RaisePasteEvent("p\tq\nr\ts");
                Assert.Equal((2, 2, 3, 3), (window.Model.Position.Row, window.Model.Position.Column,
                    window.Model.Position.AnchorRow, window.Model.Position.AnchorColumn));
            },
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.UndoKey));

        Assert.Null(session.Window.Model.Position.AnchorRow);
        Assert.Equal((2, 2), (session.Window.Model.Position.Row, session.Window.Model.Position.Column));
    }

    [Fact]
    public void A_single_pasted_value_fills_the_selection_as_one_step()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            null,
            (app, window) =>
            {
                window.NewKeyDownEvent(Key.CursorDown);
                window.NewKeyDownEvent(Key.CursorDown.WithShift);
                window.NewKeyDownEvent(Key.CursorRight.WithShift);
                app.RaisePasteEvent("x");
                Assert.Equal(new[] { "x", "x", "7" }, window.Document.Rows.Fields(1).ToArray());
                Assert.Equal(new[] { "x", "x", "100" }, window.Document.Rows.Fields(2).ToArray());
                Assert.Equal("1", window.Document.Rows.Fields(0)[0]);
                Assert.Equal((1, 0, 2, 1), (window.Model.Position.Row, window.Model.Position.Column,
                    window.Model.Position.AnchorRow, window.Model.Position.AnchorColumn));
            },
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.UndoKey));

        Assert.Equal(new[] { "2", "Bob", "7" }, session.Window.Document.Rows.Fields(1).ToArray());
        Assert.Equal(new[] { "3", "Cy", "100" }, session.Window.Document.Rows.Fields(2).ToArray());
    }

    [Fact]
    public void A_paste_past_the_last_row_appends_inserted_rows_which_show_the_plus_mark()
    {
        OpenedCsv file = Opened("data.csv", Small);
        var clipboard = new FakeClipboard();
        clipboard.SetClipboardData("p\tq\nr\ts");

        Session session = Run(
            file,
            clipboard,
            (app, window) =>
            {
                window.NewKeyDownEvent(Key.End.WithCtrl);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.PasteKey);
            });

        // The cursor is on the last row: its first two cells take p and q, and the second pasted row is appended after it.
        Assert.Equal(4, session.Window.Document.RowCount);
        Assert.Equal(new[] { "p", "q" }, session.Window.Document.Rows.Fields(2).Take(2).ToArray());
        Assert.Equal(new[] { "r", "s" }, session.Window.Document.Rows.Fields(3).Take(2).ToArray());
        Assert.True(session.Window.Document.Rows.IsInserted(3));
        Assert.StartsWith("4+", session.Screens[^1].Line(5), StringComparison.Ordinal);
    }

    [Fact]
    public void The_terminals_bracketed_paste_writes_the_text_at_the_cursor()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            null,
            (app, window) =>
            {
                window.NewKeyDownEvent(Key.CursorDown);
                app.RaisePasteEvent("x\ty");
            });

        Assert.Equal("x", session.Window.Document.Rows.Fields(1)[0]);
        Assert.Equal("y", session.Window.Document.Rows.Fields(1)[1]);
    }

    [Fact]
    public void A_paste_without_a_tab_is_read_in_the_files_delimiter()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(file, null, (app, _) => app.RaisePasteEvent("a,b\nc,d"));

        Assert.Equal(new[] { "a", "b" }, session.Window.Document.Rows.Fields(0).Take(2).ToArray());
        Assert.Equal(new[] { "c", "d" }, session.Window.Document.Rows.Fields(1).Take(2).ToArray());
    }

    [Fact]
    public void A_truncated_cell_shows_its_cut_mark_and_the_read_only_note_on_the_message_line()
    {
        OpenedCsv file = Opened("long.csv", $"id,name\n1,{new string('x', 32_768)}\n");

        Session session = RunAt(file, null, 120, (_, window) =>
        {
            window.NewKeyDownEvent(Key.CursorDown);
            window.NewKeyDownEvent(Key.CursorRight);
        });

        Assert.EndsWith("…✂", session.Screens[^1].Text(2), StringComparison.Ordinal);
        Assert.Contains(" · cut at 32,767 characters, read-only", session.Screens[^1].Line(MessageRow), StringComparison.Ordinal);
    }

    [Fact]
    public void The_hints_name_the_edit_keys_when_the_row_has_room()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = RunAt(file, null, 120);

        Assert.Contains("F2 Edit  Del Clear  ^Z Undo", session.Screens[0].Line(9), StringComparison.Ordinal);
    }

    [Fact]
    public void A_paste_wider_than_the_file_adds_columns_named_by_their_letters_and_the_position_counts_them()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            null,
            (app, window) =>
            {
                // The cursor on the last column of the first row, where the block of four cells starts: three columns are added past the header.
                window.NewKeyDownEvent(Key.End);
                app.RaisePasteEvent("a\tb\tc\td");
            });

        Assert.Equal(6, session.Window.Model.Layout.ColumnCount);
        Assert.Equal(new[] { "1", "Ann", "a", "b", "c", "d" }, session.Window.Document.Rows.Fields(0).ToArray());
        Assert.Equal("row 1 / 3  col 3 / 6", WindowFixture.MessagePosition(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.True(session.Editor.IsDirty);
        Assert.Contains("│ F", session.Screens[^1].Line(0), StringComparison.Ordinal);
    }

    [Fact]
    public void A_quoted_value_with_a_line_break_pastes_as_one_value()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(file, null, (app, _) => app.RaisePasteEvent("\"a\nb\"\tc"));

        Assert.Equal("a\nb", session.Window.Document.Rows.Fields(0)[0]);
        Assert.Equal("c", session.Window.Document.Rows.Fields(0)[1]);
    }

    [Fact]
    public void Ctrl_Z_and_Ctrl_Y_undo_and_redo_an_edit_and_the_unsaved_mark_follows()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.EditKey),
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(new Key('9'));
                app.Keyboard.RaiseKeyDownEvent(Key.Tab);
            },
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.UndoKey),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.RedoKey));

        Assert.Equal("19", session.Window.Document.Rows.Fields(0)[0]);
        Assert.Equal("row 1 / 3  col 2 / 3", WindowFixture.MessagePosition(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.True(session.Editor.IsDirty);
    }

    [Fact]
    public void A_malformed_row_shows_the_warning_mark_and_its_reason_on_the_message_line()
    {
        OpenedCsv file = Opened("bad.csv", "id,name\n1,Ann\n2,\"open\n3,Cy\n");

        Session session = Run(file, null, (_, window) => window.NewKeyDownEvent(Key.CursorDown));

        Assert.True(session.Window.Document.Rows.IsMalformed(1));
        Assert.StartsWith("2⚠", session.Screens[^1].Line(3), StringComparison.Ordinal);
        Assert.Contains(" · malformed: ", session.Screens[^1].Line(MessageRow), StringComparison.Ordinal);
    }

    [Fact]
    public void A_row_with_hidden_fields_names_them_on_the_message_line()
    {
        // The field limit is 1,000 fields: the row below has more, so the last ones are kept but not shown.
        string wide = string.Join(",", Enumerable.Repeat("v", 1_005));
        OpenedCsv file = Opened("wide.csv", $"id,name\n1,{wide}\n");

        Session session = RunAt(file, null, 120);

        Assert.Contains(" · +", session.Screens[^1].Line(MessageRow), StringComparison.Ordinal);
    }

    [Fact]
    public void Enter_on_a_cell_starts_the_inline_field()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(file, null, (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Enter));

        Assert.True(session.Window.IsEditing);
    }

    // Opens a file of the test's folder, which is removed with the test.
    private OpenedCsv Opened(string name, string text)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"csvedit-cells-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _folders.Add(dir);
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        (OpenedCsv? file, string? error) = CsveditHost.TryLoad(path);
        Assert.Null(error);
        return file!;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (CsvDocument document in _documents)
        {
            document.Dispose();
        }

        foreach (string dir in _folders)
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    // A line of the window: the text at the left edge, padded to the full width.
    private static string Line(string text) => text.PadRight(Width);

    // Runs the window at the usual width, with the clipboard given (when given).
    private Session Run(OpenedCsv file, FakeClipboard? clipboard, params Action<IApplication, MainWindow>[] steps) =>
        RunAt(file, clipboard, Width, steps);

    // Runs the window in a fresh application at a width, with the clipboard given (when given). The scan is drained before the first screen, and
    // before each step.
    private Session RunAt(OpenedCsv file, FakeClipboard? clipboard, int width, params Action<IApplication, MainWindow>[] steps) =>
        RunWith(file, file.Guess.Layout!, clipboard, width, steps);

    // Runs the window on a layout (the file's guessed layout unless a test needs another), as RunAt does.
    private Session RunWith(OpenedCsv file, CsvLayout layout, FakeClipboard? clipboard, int width, params Action<IApplication, MainWindow>[] steps)
    {
        var queue = new PostQueue();
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, Height);
        if (clipboard is not null)
        {
            app.Driver.Clipboard = clipboard;
        }

        // The window is not disposed here: a test reads the document after the run, so its document is disposed with the test (see Dispose).
        var host = new FakeEditorHost(app);
        var window = new MainWindow(file, host, layout, 0, new LayoutMemory(null), queue.Post, (_, _) => () => { });
        host.Window = window;
        var editor = new CsvEditorSession(window, file.Path);
        editor.Activate();
        window.WriteRaw = _ => { };
        _documents.Add(window.Document);
        queue.WaitUntil(() => window.Document.Index.Complete);
        List<TerminalScreen> screens = TerminalHarness.RunWindow(
            app,
            window,
            width,
            Height,
            steps.Select(step => (Action)(() =>
            {
                queue.Drain();
                step(app, window);
            })).ToArray());
        return new Session(screens, window, host, editor);
    }

    private sealed record Session(List<TerminalScreen> Screens, MainWindow Window, FakeEditorHost Host, IEditorSession Editor);

    /// <summary>An in-memory clipboard, so that the tests read the text the window copied and pastes.</summary>
    private sealed class FakeClipboard : ClipboardBase
    {
        private string _text = string.Empty;

        /// <summary>The text last set.</summary>
        public string Text => _text;

        public override bool IsSupported => true;

        protected override string GetClipboardDataImpl() => _text;

        protected override void SetClipboardDataImpl(string text) => _text = text;
    }
}
