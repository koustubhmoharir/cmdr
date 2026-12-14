using Csvedit.Core.Document;
using Csvedit.Tui;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Csvedit.Tests;

/// <summary>
/// The Replace of the window: the Replace dialog (Ctrl+R, Ctrl+H and the palette), its scope and its messages, the answers that keep it open, the
/// refusals, the skipped values, a large replace through the window, Esc during a replace, and a replace that waits for the index. The dialog is
/// watched by <see cref="DialogWatch"/>, the palette by its title, and the background work is applied by draining the window's queue.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ReplaceTests : IDisposable
{
    // A header and two rows with "match" in the name column, and one without: the rows 1 and 3 change.
    private const string Matches = "id,name\n1,match\n2,x\n3,match\n";

    // Three columns, all "a": a rectangle of the middle columns of the first two rows changes.
    private const string Letters = "c1,c2,c3\na,a,a\na,a,a\na,a,a\n";

    // A budget of one byte: any change is over the quarter of it that a small replace may take, so the replace runs as a generation.
    private static readonly DocumentOptions TinyBudget = new() { OverlayBudgetBytes = 1 };

    private readonly WindowFixture _fixture = new();

    // The windows of the runs on the 80 by 24 screen, disposed with the test.
    private readonly List<MainWindow> _windows = [];

    [Fact]
    public void Ctrl_R_from_the_search_bar_opens_the_dialog_prefilled_with_the_bars_text_and_options()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Matches);
        ReplaceDialog? opened = null;

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, window) =>
            {
                app.Keyboard.RaiseKeyDownEvent(MainWindow.FindKey);
                SearchField(window).Text = "match";
                app.Keyboard.RaiseKeyDownEvent(Key.W.WithAlt);
            },
            (app, _) =>
            {
                using var dialog = new DialogWatch(app, "the Replace dialog", view => view is ReplaceDialog, view =>
                {
                    opened = (ReplaceDialog)view;
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                });
                app.Keyboard.RaiseKeyDownEvent(MainWindow.ReplaceKey);
                dialog.Finish();
            });

        Assert.NotNull(opened);
        Assert.Equal("match", opened.Find.Text);
        Assert.Equal(string.Empty, opened.Replacement.Text);
        Assert.False(opened.CaseBox.Value == CheckState.Checked);
        Assert.True(opened.WordBox.Value == CheckState.Checked);
        Assert.False(opened.RegexBox.Value == CheckState.Checked);
        Assert.Equal("In all columns", opened.ScopeText);
        Assert.False(session.Window.Document.IsDirty);
    }

    [Fact]
    public void With_the_bar_closed_the_dialog_is_prefilled_with_the_last_query_of_the_search()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Matches);
        ReplaceDialog? opened = null;

        _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, window) =>
            {
                app.Keyboard.RaiseKeyDownEvent(MainWindow.FindKey);
                SearchField(window).Text = "match";
                app.Keyboard.RaiseKeyDownEvent(Key.W.WithAlt);
                window.Search.Close();
            },
            (app, _) =>
            {
                using var dialog = new DialogWatch(app, "the Replace dialog", view => view is ReplaceDialog, view =>
                {
                    opened = (ReplaceDialog)view;
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                });
                app.Keyboard.RaiseKeyDownEvent(MainWindow.ReplaceKey);
                dialog.Finish();
            });

        Assert.NotNull(opened);
        Assert.Equal("match", opened.Find.Text);
        Assert.Equal(CheckState.Checked, opened.WordBox.Value);
    }

    [Fact]
    public void Up_and_Down_in_the_Find_field_step_through_the_terms_of_the_search_and_Down_past_the_newest_returns_the_draft()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Matches);
        var shown = new List<string>();

        _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, window) => AnswerDialog(app, "match", "hit"),
            (app, window) => WaitForMessage(queue, app, window, "2 replaced"),
            (app, window) => AnswerDialog(app, "x", "y"),
            (app, window) => WaitForMessage(queue, app, window, "1 replaced"),
            (app, _) =>
            {
                using var dialog = new DialogWatch(app, "the Replace dialog", view => view is ReplaceDialog, view =>
                {
                    var replace = (ReplaceDialog)view;
                    try
                    {
                        replace.Find.Text = "draft";
                        app.Keyboard.RaiseKeyDownEvent(Key.CursorUp);
                        shown.Add(replace.Find.Text);
                        app.Keyboard.RaiseKeyDownEvent(Key.CursorUp);
                        shown.Add(replace.Find.Text);
                        app.Keyboard.RaiseKeyDownEvent(Key.CursorUp);
                        shown.Add(replace.Find.Text);
                        app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
                        shown.Add(replace.Find.Text);
                        app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
                        shown.Add(replace.Find.Text);
                    }
                    finally
                    {
                        if (app.TopRunnableView == replace && replace is IRunnable runnable)
                        {
                            app.RequestStop(runnable);
                        }
                    }
                });
                app.Keyboard.RaiseKeyDownEvent(MainWindow.ReplaceKey);
                dialog.Finish();
            });

        // The terms are "match" then "x" (the replaces remembered their queries): the first step shows the newest, the oldest stays at the top,
        // and Down past the newest returns the text the field had when the walk started.
        Assert.Equal(new[] { "x", "match", "match", "x", "draft" }, shown);
    }

    [Fact]
    public void Replace_all_over_all_columns_changes_the_matching_cells_shows_the_count_and_one_undo_restores_them()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Matches);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, window) =>
            {
                window.Search.Bar.SetQuery(new SearchQuery("match", false, false, false));
                AnswerDialog(app, "match", "hit");
            },
            (app, window) => WaitForMessage(queue, app, window, "2 replaced in 2 rows"),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.UndoKey),
            (_, window) => queue.WaitUntil(() => Snapshot(window) == Matches));

        Assert.Equal("2 replaced in 2 rows", WindowFixture.MessageLeft(session.Screens[2].Line(WindowFixture.MessageRow)));
        Assert.Equal(new[] { new[] { "1", "match" }, new[] { "2", "x" }, new[] { "3", "match" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal(Matches, Snapshot(session.Window));
    }

    [Fact]
    public void The_replace_leaves_the_bar_with_the_dialogs_find_text_and_options_so_that_F3_finds_the_same()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Matches);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, window) =>
            {
                window.Search.Bar.SetQuery(new SearchQuery("match", false, false, false));
                AnswerDialog(app, "Match", "hit", caseSensitive: true);
            },
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy));

        Assert.Equal(new SearchQuery("Match", true, false, false), session.Window.Search.Bar.Query);
        Assert.False(session.Window.Search.IsOpen);
    }

    [Fact]
    public void A_rectangle_selection_is_the_scope_and_the_scope_line_names_its_rows_and_columns()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("letters.csv", Letters);
        string? scope = null;

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (_, window) =>
            {
                // The cursor moves to the second column, then Shift+Down and Shift+Right select the rectangle of the first two rows, columns 2 and 3.
                window.NewKeyDownEvent(Key.CursorRight);
                window.NewKeyDownEvent(Key.CursorDown.WithShift);
                window.NewKeyDownEvent(Key.CursorRight.WithShift);
            },
            (app, _) => AnswerDialog(app, "a", "b", afterEnter:dialog => scope = dialog.ScopeText),
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy));

        Assert.Equal("In the selection: rows 1–2, columns 2–3", scope);
        Assert.Equal(new[] { new[] { "a", "b", "b" }, new[] { "a", "b", "b" }, new[] { "a", "a", "a" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal("4 replaced in 2 rows", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
    }

    [Fact]
    public void A_selected_column_is_the_scope_and_the_scope_line_names_it()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", "id,name,other\n1,match,match\n2,x,match\n");
        string? scope = null;

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (_, window) =>
            {
                window.NewKeyDownEvent(Key.CursorRight);
                window.NewKeyDownEvent(MainWindow.SelectColumnKey);
            },
            (app, _) => AnswerDialog(app, "match", "hit", afterEnter:dialog => scope = dialog.ScopeText),
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy));

        Assert.Equal("In the column name", scope);
        Assert.Equal(new[] { new[] { "1", "hit", "match" }, new[] { "2", "x", "match" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal("1 replaced in 1 row", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
    }

    [Fact]
    public void Two_selected_columns_are_the_scope_and_the_scope_line_lists_their_names()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", "id,name,other\n1,match,match\n2,x,match\n");
        string? scope = null;

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (_, window) =>
            {
                window.NewKeyDownEvent(Key.CursorRight);
                window.NewKeyDownEvent(MainWindow.SelectColumnKey);
                window.NewKeyDownEvent(Key.CursorRight);
                window.NewKeyDownEvent(MainWindow.SelectColumnKey);
            },
            (app, _) => AnswerDialog(app, "match", "hit", afterEnter:dialog => scope = dialog.ScopeText),
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy));

        Assert.Equal("In the columns name, other", scope);
        Assert.Equal(new[] { new[] { "1", "hit", "hit" }, new[] { "2", "x", "hit" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal("3 replaced in 2 rows", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
    }

    [Fact]
    public void Ctrl_H_opens_the_dialog_too()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Matches);
        bool opened = false;

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) =>
            {
                using var dialog = new DialogWatch(app, "the Replace dialog", view => view is ReplaceDialog, view =>
                {
                    opened = true;
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                });
                app.Keyboard.RaiseKeyDownEvent(MainWindow.ReplaceAliasKey);
                dialog.Finish();
            });

        Assert.True(opened);
        Assert.Equal(Matches, Snapshot(session.Window));
    }

    [Fact]
    public void The_palette_command_Replace_opens_the_dialog()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Matches);
        bool opened = false;

        _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) =>
            {
                using var replace = new DialogWatch(app, "the Replace dialog", view => view is ReplaceDialog, view =>
                {
                    opened = true;
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                });
                using var palette = new DialogWatch(app, "the command palette", view => view is CommandPaletteDialog, _ =>
                {
                    foreach (char letter in "Replace")
                    {
                        app.Keyboard.RaiseKeyDownEvent(new Key(letter));
                    }

                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                });
                app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
                palette.Finish();
                replace.Finish();
            });

        Assert.True(opened);
    }

    [Fact]
    public void Esc_closes_the_dialog_and_changes_nothing()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Matches);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, window) =>
            {
                window.Search.Bar.SetQuery(new SearchQuery("match", false, false, false));
                using var dialog = new DialogWatch(app, "the Replace dialog", view => view is ReplaceDialog, view =>
                {
                    var replace = (ReplaceDialog)view;
                    replace.Replacement.Text = "hit";
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                });
                app.Keyboard.RaiseKeyDownEvent(MainWindow.ReplaceKey);
                dialog.Finish();
            },
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy));

        Assert.Equal(Matches, Snapshot(session.Window));
        Assert.False(session.Window.Document.IsDirty);
        Assert.Equal("id: 1", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
    }

    [Fact]
    public void A_click_on_an_option_box_and_then_on_Replace_all_takes_effect()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Matches);
        bool wordOn = false;

        WindowFixture.Session session = RunAt80(
            file,
            queue,
            (app, _) =>
            {
                using var dialog = new DialogWatch(app, "the Replace dialog", view => view is ReplaceDialog, view =>
                {
                    var replace = (ReplaceDialog)view;
                    replace.Find.Text = "match";
                    replace.Replacement.Text = "hit";
                    Click(app, replace, "Whole word (Alt+W)");
                    wordOn = replace.WordBox.Value == CheckState.Checked;
                    Click(app, replace, "Replace all");
                });
                app.Keyboard.RaiseKeyDownEvent(MainWindow.ReplaceKey);
                dialog.Finish();
            },
            (_, window) => queue.WaitUntil(() => window.Document.IsDirty && !window.Document.IsBusy));

        Assert.True(wordOn);
        Assert.Equal(new[] { new[] { "1", "hit" }, new[] { "2", "x" }, new[] { "3", "hit" } }, WindowFixture.Rows(session.Window.Document));
    }

    [Fact]
    public void A_click_on_Cancel_changes_nothing()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Matches);

        WindowFixture.Session session = RunAt80(
            file,
            queue,
            (app, _) =>
            {
                using var dialog = new DialogWatch(app, "the Replace dialog", view => view is ReplaceDialog, view =>
                {
                    var replace = (ReplaceDialog)view;
                    replace.Find.Text = "match";
                    replace.Replacement.Text = "hit";
                    try
                    {
                        Click(app, replace, "Cancel");
                    }
                    finally
                    {
                        if (app.TopRunnableView == replace && replace is IRunnable runnable)
                        {
                            app.RequestStop(runnable);
                        }
                    }
                });
                app.Keyboard.RaiseKeyDownEvent(MainWindow.ReplaceKey);
                dialog.Finish();
            },
            // A replace that the click had started would finish here, so the test sees its result before it asserts nothing changed.
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy));

        Assert.False(session.Window.Document.IsDirty);
        Assert.Equal(Matches, Snapshot(session.Window));
    }

    [Fact]
    public void An_empty_Find_keeps_the_dialog_open_with_its_message()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Matches);
        bool stillOpen = false;

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => AnswerDialog(app, string.Empty, "hit", afterEnter:dialog =>
            {
                Assert.Equal(ReplaceDialog.EmptyFind, dialog.Message);
                stillOpen = true;
            }));

        Assert.True(stillOpen);
        Assert.Equal(Matches, Snapshot(session.Window));
    }

    [Fact]
    public void An_invalid_regex_keeps_the_dialog_open_with_the_error()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Matches);
        string? message = null;

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => AnswerDialog(app, "(", "x", regex: true, afterEnter:dialog => message = dialog.Message));

        Assert.Equal(GridSearchController.InvalidPattern, message);
        Assert.Equal(Matches, Snapshot(session.Window));
    }

    [SkippableFact]
    public void A_read_only_file_refuses_the_replace_without_a_dialog()
    {
        var queue = new PostQueue();
        OpenedCsv file = ReadOnlyFile("data.csv");
        bool opened = false;

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) =>
            {
                using var dialog = new DialogWatch(app, "the Replace dialog", view => view is ReplaceDialog, view =>
                {
                    opened = true;
                    app.RequestStop((IRunnable)view);
                });
                app.Keyboard.RaiseKeyDownEvent(MainWindow.ReplaceKey);
            });

        Assert.False(opened);
        Assert.Equal(MainWindow.ReadOnlyMessage, WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.False(session.Window.Document.IsDirty);
    }

    [Fact]
    public void A_replace_running_refuses_another_Ctrl_R_with_the_busy_message_and_no_dialog()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Matches);
        bool opened = false;

        // The steps drain nothing, so the first replace stays running until the last step.
        WindowFixture.Session session = _fixture.RunWith(
            file,
            file.Guess.Layout!,
            queue,
            null,
            null,
            waitForIndex: true,
            drain: false,
            (app, window) =>
            {
                window.Search.Bar.SetQuery(new SearchQuery("match", false, false, false));
                AnswerDialog(app, "match", "hit");
            },
            (app, _) =>
            {
                using var dialog = new DialogWatch(app, "the Replace dialog", view => view is ReplaceDialog, view =>
                {
                    opened = true;
                    app.RequestStop((IRunnable)view);
                });
                app.Keyboard.RaiseKeyDownEvent(MainWindow.ReplaceKey);
            },
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy));

        Assert.False(opened);
        Assert.Equal("Please wait: replacing.", WindowFixture.MessageLeft(session.Screens[2].Line(WindowFixture.MessageRow)));
        Assert.Equal(new[] { new[] { "1", "hit" }, new[] { "2", "x" }, new[] { "3", "hit" } }, WindowFixture.Rows(session.Window.Document));
    }

    [Fact]
    public void A_replace_with_no_matches_says_so_and_changes_nothing()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Matches);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => AnswerDialog(app, "zzz", "hit"),
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy));

        Assert.Equal("No matches", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.False(session.Window.Document.IsDirty);
        Assert.Equal(Matches, Snapshot(session.Window));
    }

    [Fact]
    public void A_malformed_row_with_a_matching_value_is_left_unchanged_and_counted_in_the_message()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("bad.csv", "id,name\n1,match\n2,\"open match\n3,match\n");

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => AnswerDialog(app, "match", "hit"),
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy));

        Assert.Equal("2 replaced in 2 rows · 1 malformed ro…", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.True(session.Window.Document.Rows.IsMalformed(1));
        Assert.Equal(new[] { "1", "hit" }, WindowFixture.Rows(session.Window.Document)[0]);
        Assert.Equal(new[] { "3", "hit" }, WindowFixture.Rows(session.Window.Document)[2]);
        Assert.Contains("open match", string.Join(',', WindowFixture.Rows(session.Window.Document)[1]), StringComparison.Ordinal);
    }

    [Fact]
    public void A_truncated_value_with_a_match_is_left_unchanged_and_counted_in_the_message()
    {
        var queue = new PostQueue();
        string longValue = "match" + new string('x', 40_000);
        OpenedCsv file = _fixture.Opened("long.csv", $"id,name\n1,match\n2,{longValue}\n");

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => AnswerDialog(app, "match", "hit"),
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy));

        Assert.Equal("1 replaced in 1 row · 1 truncated val…", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
        List<string[]> rows = WindowFixture.Rows(session.Window.Document);
        Assert.Equal(new[] { "1", "hit" }, rows[0]);

        // The document keeps the value cut at its limit, read-only: its start is still the match, and nothing was put in it.
        Assert.Equal("2", rows[1][0]);
        Assert.StartsWith("match", rows[1][1], StringComparison.Ordinal);
        Assert.DoesNotContain("hit", rows[1][1], StringComparison.Ordinal);
        Assert.True(session.Window.Document.Rows.Cell(1, 1).HasFlag(CellState.Truncated));
    }

    [Fact]
    public void A_large_replace_through_the_window_says_how_many_and_one_undo_restores_every_row()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Matches);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            TinyBudget,
            null,
            (app, _) => AnswerDialog(app, "match", "hit"),
            (app, window) => WaitForMessage(queue, app, window, "2 replaced in 2 rows"),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.UndoKey),
            (_, window) => queue.WaitUntil(() => Snapshot(window) == Matches));

        Assert.Equal("2 replaced in 2 rows", WindowFixture.MessageLeft(session.Screens[2].Line(WindowFixture.MessageRow)));
        Assert.Equal(Matches, Snapshot(session.Window));
        Assert.False(session.Window.Document.IsDirty);
    }

    [Fact]
    public void Esc_during_a_running_replace_cancels_it_and_changes_nothing()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Matches);

        // The steps drain nothing: the replace's completion waits in the queue, so Esc is pressed while it runs.
        WindowFixture.Session session = _fixture.RunWith(
            file,
            file.Guess.Layout!,
            queue,
            null,
            null,
            waitForIndex: true,
            drain: false,
            (app, _) => AnswerDialog(app, "match", "hit"),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Esc),
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy));

        // Esc only asks for the cancellation: the outcome is the finish's, and the cancel arrives before the result is applied, so it is cancelled.
        Assert.Equal("Replacing… 0 rows — Esc cancels", WindowFixture.MessageLeft(session.Screens[1].Line(WindowFixture.MessageRow)));
        Assert.Equal("Cancelling…", WindowFixture.MessageLeft(session.Screens[2].Line(WindowFixture.MessageRow)));
        Assert.Equal("Replace cancelled", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.Equal(Matches, Snapshot(session.Window));
        Assert.False(session.Window.Document.IsDirty);
    }

    [Fact]
    public void A_replace_waits_for_the_index_with_the_progress_and_then_runs()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Matches);

        WindowFixture.Session session = _fixture.RunWith(
            file,
            file.Guess.Layout!,
            queue,
            null,
            null,
            waitForIndex: false,
            drain: false,
            (app, _) => AnswerDialog(app, "match", "hit"),
            // Dirty only once the replace has been applied: the index completing alone does not end the wait.
            (_, window) => queue.WaitUntil(() => window.Document.Index.Complete && window.Document.IsDirty && !window.Document.IsBusy));

        Assert.Equal("Reading the file… 0 rows", WindowFixture.MessageLeft(session.Screens[1].Line(WindowFixture.MessageRow)));
        Assert.Equal(new[] { new[] { "1", "hit" }, new[] { "2", "x" }, new[] { "3", "hit" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal("2 replaced in 2 rows", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
    }

    [Fact]
    public void Esc_while_a_replace_waits_for_the_index_cancels_the_wait_and_changes_nothing()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Matches);

        WindowFixture.Session session = _fixture.RunWith(
            file,
            file.Guess.Layout!,
            queue,
            null,
            null,
            waitForIndex: false,
            drain: false,
            (app, _) => AnswerDialog(app, "match", "hit"),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Esc),
            // The index is read to its end, and the cancelled replace must not start then.
            (_, window) => queue.WaitUntil(() => window.Document.Index.Complete));

        Assert.Equal("Reading the file… 0 rows", WindowFixture.MessageLeft(session.Screens[1].Line(WindowFixture.MessageRow)));
        Assert.Equal("Replace cancelled", WindowFixture.MessageLeft(session.Screens[2].Line(WindowFixture.MessageRow)));
        Assert.False(session.Window.Document.IsBusy);
        Assert.False(session.Window.Document.IsDirty);
        Assert.Equal(Matches, Snapshot(session.Window));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (MainWindow window in _windows)
        {
            window.Dispose();
        }

        _fixture.Dispose();
    }

    // Runs the window on an 80 by 24 screen, the size at which every row of the dialog is shown. The window is kept until the test is disposed, so
    // that its document can be read after the run.
    private WindowFixture.Session RunAt80(OpenedCsv file, PostQueue queue, params Action<IApplication, MainWindow>[] steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        var host = new FakeEditorHost(app);
        var window = new MainWindow(file, host, file.Guess.Layout!, 0, new LayoutMemory(null), queue.Post, (_, _) => () => { }, null, watchDisk: false);
        host.Window = window;
        var editor = new CsvEditorSession(window, file.Path);
        editor.Activate();
        window.WriteRaw = _ => { };
        _windows.Add(window);
        queue.WaitUntil(() => window.Document.Index.Complete);
        List<TerminalScreen> screens = TerminalHarness.RunWindow(
            app,
            window,
            80,
            24,
            steps.Select(step => (Action)(() =>
            {
                queue.Drain();
                step(app, window);
            })).ToArray());
        return new WindowFixture.Session(screens, window, host, editor);
    }

    // Clicks the text of a control of the dialog on the screen: a left click at the text's first column, as a click of the user at it does.
    private static void Click(IApplication app, View dialog, string text)
    {
        TerminalScreen screen = TerminalHarness.Snapshot(app, dialog, 80, 24);
        int row = screen.RowOf(text);
        int column = screen.Text(row).IndexOf(text, StringComparison.Ordinal);
        app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new(column, row) });
    }

    // Presses Ctrl+R, then types the Find and Replace texts in the dialog (its options are the bar's), and presses Enter (Replace all). The dialog
    // is watched, so one that does not open fails the test. afterEnter runs once Enter has answered: a dialog that the answer kept open (a refusal)
    // is still open then, and it is closed here in any case, so that a failing assertion never leaves a modal dialog open.
    private static void AnswerDialog(
        IApplication app,
        string find,
        string replacement,
        bool caseSensitive = false,
        bool regex = false,
        Action<ReplaceDialog>? afterEnter = null)
    {
        using var dialog = new DialogWatch(app, "the Replace dialog", view => view is ReplaceDialog, view =>
        {
            var replace = (ReplaceDialog)view;
            try
            {
                if (caseSensitive)
                {
                    replace.CaseBox.Value = CheckState.Checked;
                }

                if (regex)
                {
                    replace.RegexBox.Value = CheckState.Checked;
                }

                replace.Find.Text = find;
                replace.Replacement.Text = replacement;
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                afterEnter?.Invoke(replace);
            }
            finally
            {
                if (app.TopRunnableView == replace && replace is IRunnable runnable)
                {
                    app.RequestStop(runnable);
                }
            }
        });
        app.Keyboard.RaiseKeyDownEvent(MainWindow.ReplaceKey);
        dialog.Finish();
    }

    // Waits until the message line shows the text: the result of a job is applied when the queue is drained, and a message says when it is.
    private static void WaitForMessage(PostQueue queue, IApplication app, MainWindow window, string text) =>
        queue.WaitUntil(() => TerminalHarness.Snapshot(app, window, WindowFixture.Width, WindowFixture.Height).Text(WindowFixture.MessageRow).StartsWith(text, StringComparison.Ordinal));

    // The header and the rows of the document, joined with commas and line feeds, for the tests that check that nothing changed. The fields are
    // not quoted, so the texts of these tests (no quotes or commas in a value) are compared as they are.
    private static string Snapshot(MainWindow window)
    {
        var lines = new List<string> { string.Join(',', window.Document.Rows.HeaderFields) };
        lines.AddRange(Enumerable.Range(0, window.Document.RowCount).Select(row => string.Join(',', window.Document.Rows.Fields(row))));
        return string.Concat(lines.Select(line => line + "\n"));
    }

    // The text of a search field of the window's bar, the one that takes the query.
    private static TextField SearchField(MainWindow window) => window.Search.Bar.SubViews.OfType<TextField>().Single();

    // The file of a path, made read-only as the editing tests make one. Skipped where the Unix mode does not make a file read-only.
    private OpenedCsv ReadOnlyFile(string name)
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "A read-only file is made with its Unix mode, which is only tested on Linux.");
        Skip.If(Environment.UserName == "root", "Root writes a read-only file, so the file cannot be read-only here.");

        string path = _fixture.WriteFile(name, Matches);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead);
        }
        (OpenedCsv? file, string? error) = CsveditHost.TryLoad(path);
        Assert.Null(error);
        return file!;
    }
}
