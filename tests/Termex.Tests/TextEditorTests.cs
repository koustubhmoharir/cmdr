using System.Text;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Termex;

namespace Termex.Tests;

public sealed class TextEditorTests
{
    [Fact]
    public void Folding_a_method_moves_the_marker_to_the_signature_and_survives_hiding_line_numbers()
    {
        const string source = "public void Save()\r\n{\r\n    Persist();\r\n}\r\nafter";
        OpenInWorkspace(source, (app, session) =>
        {
            var view = session.Editor;
            session.GoToLine(3, 4);
            app.Keyboard.RaiseKeyDownEvent(Key.Z.WithAlt);
            app.Keyboard.RaiseKeyDownEvent(Key.L.WithAlt);
            app.LayoutAndDraw();
            // The caret is on the signature, and its mark leaves the fold glyph as it is.
            Assert.Contains("▸ public void Save() {...}", RowText(app, view, 0));
            Assert.Contains("after", RowText(app, view, 1));
            app.Keyboard.RaiseKeyDownEvent(Key.D0.WithAlt);
            app.LayoutAndDraw();
            Assert.Contains("Persist();", RowText(app, view, 2));
            Assert.False(session.IsDirty);
        }, ".cs");
    }

    [Fact]
    public void Wrap_starts_on_and_scrolling_preserves_the_caret_and_selection()
    {
        OpenInWorkspace(string.Join("\n", Enumerable.Repeat("text", 60)), (app, session) =>
        {
            var area = session.Editor.Area;
            app.LayoutAndDraw();
            Assert.True(area.WordWrap);
            session.GoToLine(10, 1);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorRight.WithShift);
            int caret = area.CaretOffset;
            int anchor = area.SelectionStart;
            int top = area.Viewport.Y;
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown.WithCtrl);
            Assert.Equal(top + 1, area.Viewport.Y);
            Assert.Equal(caret, area.CaretOffset);
            Assert.True(area.HasSelection);
            Assert.Equal(anchor, area.SelectionStart);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorUp.WithCtrl);
            Assert.Equal(top, area.Viewport.Y);
            app.Keyboard.RaiseKeyDownEvent(Key.W.WithAlt);
            Assert.False(area.WordWrap);
            Assert.False(ReadingPreferences.For(app).Wrap);
        });
    }

    [Fact]
    public void Folded_code_displays_marker_with_wrap_and_preserves_suffix()
    {
        const string source = "class C {\n  void M() {}\n};\nafter";
        OpenInWorkspace(source, (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            if (!view.Area.WordWrap) app.Keyboard.RaiseKeyDownEvent(Key.W.WithAlt);
            app.Keyboard.RaiseKeyDownEvent(Key.Z.WithAlt);
            app.LayoutAndDraw();
            var row = RowText(app, view, 0);
            Assert.Contains("class C {...};", row);
            Assert.Equal(source, view.Area.Text);
        }, ".cs");
    }

    [Fact]
    public void Mounted_editor_round_trips_mixed_endings_and_undo_clears_dirty()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "one\r\ntwo\nthree\rfour");
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            using var workspace = new Workspace(app, [new TextEditorFactory()], Path.GetDirectoryName(path)!, null);
            Exception? error = null;
            app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
            {
                try
                {
                    Assert.True(workspace.Open(path));
                    var session = Assert.IsType<TextEditorSession>(workspace.Active);
                    var view = Assert.IsType<TextEditorView>(session.View);
                    Assert.Equal("one\r\ntwo\nthree\rfour", view.Area.Text);
                    var search = view.SubViews.OfType<SearchBar>().Single();
                    app.Keyboard.RaiseKeyDownEvent(Key.F.WithCtrl);
                    Assert.True(search.Visible);
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                    Assert.False(search.Visible);
                    view.Area.CaretOffset = view.Area.Text.Length;
                    app.Keyboard.RaiseKeyDownEvent(Key.X);
                    Assert.True(session.IsDirty);
                    app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl);
                    Assert.False(session.IsDirty);
                    bool saved = false;
                    session.Save(ok => saved = ok);
                    Assert.True(saved);
                    Assert.Equal("one\r\ntwo\nthree\rfour", File.ReadAllText(path));
                }
                catch (Exception ex) { error = ex; }
                finally { app.RequestStop(workspace); }
                return false;
            });
            app.Run(workspace);
            if (error is not null) throw error;
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_file_taller_than_the_screen_opens_with_the_caret_and_the_view_at_the_top()
    {
        string text = string.Join("\n", Enumerable.Range(1, 40).Select(line => $"line {line}"));

        OpenInWorkspace(text, (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            Assert.Equal(0, view.Area.CaretOffset);
            Assert.Equal(0, view.Area.Viewport.Y);
            Assert.EndsWith("UTF-8  LF  1:1  40 lines", MessageRow(app, view), StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Ctrl_Z_right_after_opening_leaves_the_text_and_the_file_not_dirty()
    {
        string text = "one\ntwo\nthree";

        OpenInWorkspace(text, (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl);
            Assert.Equal(text, view.Area.Text);
            Assert.False(session.IsDirty);
        });
    }

    [Fact]
    public void Reload_keeps_the_caret_line_and_column_and_the_undo_history()
    {
        OpenInWorkspace("one\ntwo\nthree", (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            view.Area.CaretOffset = 5;
            app.Keyboard.RaiseKeyDownEvent(Key.X);
            Assert.Equal("one\ntxwo\nthree", view.Area.Text);

            view.Reload(SourceText.Create("one\nalpha\nbeta\ngamma", Encoding.UTF8, false));
            Assert.Equal("one\nalpha\nbeta\ngamma", view.Area.Text);
            Assert.Equal(6, view.Area.CaretOffset);
            Assert.EndsWith("UTF-8  LF  2:3  4 lines", MessageRow(app, view), StringComparison.Ordinal);

            app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl);
            Assert.Equal("one\ntxwo\nthree", view.Area.Text);
        });
    }

    [Fact]
    public void Reload_clamps_the_caret_to_a_shorter_file()
    {
        OpenInWorkspace("one\ntwo!\nthree", (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            view.Area.CaretOffset = 7;
            Assert.EndsWith("UTF-8  LF  2:4  3 lines", MessageRow(app, view), StringComparison.Ordinal);

            view.Reload(SourceText.Create("one\nxy\nzzz", Encoding.UTF8, false));
            Assert.Equal(6, view.Area.CaretOffset);
            Assert.EndsWith("UTF-8  LF  2:3  3 lines", MessageRow(app, view), StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData(".cs", "class A { }", "C#")]
    [InlineData(".yaml", "a: 1", "Yaml")]
    [InlineData("", "#!/usr/bin/env bash\necho", "Shell")]
    [InlineData(".txt", "plain", null)]
    public void The_text_is_highlighted_by_the_file_name_or_the_shebang(string extension, string text, string? expected)
    {
        OpenInWorkspace(
            text,
            (_, session) => Assert.Equal(expected, Assert.IsType<TextEditorView>(session.View).Area.HighlightingDefinition?.Name),
            extension);
    }

    [Fact]
    public void Rejects_invalid_binary_and_oversized_files()
    {
        string path = Path.GetTempFileName();
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            using var workspace = new Workspace(app, [new TextEditorFactory()], Path.GetDirectoryName(path)!, null);
            var factory = new TextEditorFactory();
            File.WriteAllBytes(path, [0xff]);
            Assert.Throws<IOException>(() => factory.Open(workspace, path, FileCreation.None));
            File.WriteAllBytes(path, [0]);
            Assert.Throws<IOException>(() => factory.Open(workspace, path, FileCreation.None));
            using (var stream = File.OpenWrite(path)) stream.SetLength(TextEditorFactory.MaxBytes + 1L);
            Assert.Throws<IOException>(() => factory.Open(workspace, path, FileCreation.None));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_confirmed_new_file_is_opened_as_a_new_document_without_the_create_question()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, null);
            string path = Path.Combine(folder, "note.txt");

            // The question would be a dialog of the application: it is answered No, so a question makes the open fail.
            bool asked = false;
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (app.TopRunnable is not { } question) return true;
                asked = true;
                app.RequestStop(question);
                return false;
            });

            using IEditorSession? session = new TextEditorFactory().Open(workspace, path, FileCreation.Confirmed);

            Assert.False(asked);
            Assert.NotNull(session);
            Assert.Equal(path, session.Path);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void The_message_line_and_the_hints_are_the_last_two_rows_and_the_search_bar_takes_the_first_row_when_open()
    {
        OpenInWorkspace("one\ntwo\nthree", (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            var search = view.SubViews.OfType<SearchBar>().Single();
            int height = view.Viewport.Height;
            app.LayoutAndDraw();
            Assert.Equal(height - 2, view.Area.Viewport.Height);
            Assert.EndsWith("UTF-8  LF  1:1  3 lines", MessageRow(app, view), StringComparison.Ordinal);
            Assert.StartsWith("^S Save  ^F Find  ^R Replace", HintsRow(app, view), StringComparison.Ordinal);
            Assert.EndsWith("^P Commands  ^Q Quit", HintsRow(app, view), StringComparison.Ordinal);
            Assert.DoesNotContain("^H", HintsRow(app, view), StringComparison.Ordinal);

            app.Keyboard.RaiseKeyDownEvent(Key.F.WithCtrl);
            Assert.True(search.Visible);
            app.LayoutAndDraw();
            Assert.Equal(height - 3, view.Area.Viewport.Height);
            Assert.StartsWith("Find:", RowText(app, view, 0), StringComparison.Ordinal);
            Assert.Equal(1, view.Area.Frame.Y);
            Assert.EndsWith("UTF-8  LF  1:1  3 lines", MessageRow(app, view), StringComparison.Ordinal);
            Assert.StartsWith("Alt+C Case  Alt+W Word  Alt+R Regex", HintsRow(app, view), StringComparison.Ordinal);

            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            Assert.False(search.Visible);
            app.LayoutAndDraw();
            Assert.Equal(height - 2, view.Area.Viewport.Height);
        });
    }

    [Fact]
    public void The_position_names_the_encoding_with_its_bom_and_the_caret_and_the_line_count()
    {
        OpenInWorkspace("a\nb", (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            Assert.EndsWith("UTF-8 BOM  LF  1:1  2 lines", MessageRow(app, view), StringComparison.Ordinal);

            view.Area.CaretOffset = 2;
            Assert.EndsWith("UTF-8 BOM  LF  2:1  2 lines", MessageRow(app, view), StringComparison.Ordinal);
        }, bom: true);
    }

    [Fact]
    public void Esc_in_the_text_closes_the_search_bar_and_gives_the_focus_to_the_text()
    {
        OpenInWorkspace("one two", (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            var search = view.SubViews.OfType<SearchBar>().Single();
            app.Keyboard.RaiseKeyDownEvent(TextEditorView.FindKey);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            Assert.True(view.Area.HasFocus);
            Assert.True(search.Visible);

            app.Keyboard.RaiseKeyDownEvent(Key.Esc);

            Assert.False(search.Visible);
            Assert.True(view.Area.HasFocus);
        });
    }

    [Fact]
    public void Ctrl_R_opens_the_search_bar_and_reaches_replace()
    {
        OpenInWorkspace("one", (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            var search = view.SubViews.OfType<SearchBar>().Single();
            Assert.False(search.Visible);

            app.Keyboard.RaiseKeyDownEvent(TextEditorView.ReplaceKey);

            Assert.True(search.Visible);
            Assert.Equal("Enter a search term first", search.Status);
        });
    }

    [Fact]
    public void Ctrl_H_does_not_invoke_replace()
    {
        OpenInWorkspace("one", (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            var search = view.SubViews.OfType<SearchBar>().Single();

            app.Keyboard.RaiseKeyDownEvent(Key.H.WithCtrl);

            Assert.False(search.Visible);
            Assert.DoesNotContain("^H", HintsRow(app, view), StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Ctrl_R_from_the_search_field_passes_through_to_replace()
    {
        OpenInWorkspace("one", (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            var search = view.SubViews.OfType<SearchBar>().Single();
            app.Keyboard.RaiseKeyDownEvent(TextEditorView.FindKey);
            Assert.True(search.HasFieldFocus);

            app.Keyboard.RaiseKeyDownEvent(TextEditorView.ReplaceKey);

            Assert.Equal("Enter a search term first", search.Status);
        });
    }

    [Fact]
    public void Ctrl_P_opens_the_command_palette_from_the_text_and_from_the_search_field()
    {
        OpenInWorkspace("one", (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            var search = view.SubViews.OfType<SearchBar>().Single();
            Assert.True(Opens<CommandPaletteDialog>(app, CommandPalette.OpenKey));

            app.Keyboard.RaiseKeyDownEvent(TextEditorView.FindKey);
            Assert.True(Opens<CommandPaletteDialog>(app, CommandPalette.OpenKey));
            Assert.True(search.HasFieldFocus);
        });
    }

    [Fact]
    public void F10_opens_editor_context_menu()
    {
        OpenInWorkspace("one\ntwo", (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            view.Area.CaretOffset = 5;
            app.LayoutAndDraw();
            var caret = view.Area.Cursor.Position;
            Assert.NotNull(caret);
            app.Keyboard.RaiseKeyDownEvent(Key.F10);
            app.LayoutAndDraw();
            Assert.True(view.Area.ContextMenu!.Visible);
            Assert.Equal(caret, view.Area.ContextMenu.Root!.FrameToScreen().Location);
        });
    }

    [Fact]
    public void Choosing_a_language_recolours_the_editor_and_a_preview_of_the_file_and_keeps_the_view()
    {
        OpenInWorkspace(string.Join("\n", Enumerable.Range(0, 80).Select(i => $"line {i}")), (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            app.LayoutAndDraw();
            using var preview = new FilePreview(app);
            preview.Read = (path, _) => new PreviewRead(new PreviewFile(path, "a = 1", false, 5, default, PreviewText.Layout("a = 1")), null);
            preview.Begin(session.Path);
            for (int i = 0; i < 500 && !preview.IsShown; i++)
            {
                Thread.Sleep(10);
                app.TimedEvents!.RunTimers();
            }

            Assert.True(preview.IsShown);
            Assert.Null(view.Area.HighlightingDefinition);
            view.Area.Document!.Insert(0, "typed ");
            session.GoToLine(60, 3);
            app.LayoutAndDraw();
            int caret = view.Area.CaretOffset, top = view.Area.Viewport.Y;
            Assert.True(top > 0);

            Assert.Contains(view.Area.ContextMenu!.Root!.SubViews.OfType<Terminal.Gui.Views.MenuItem>(), item => item.Title == SyntaxChoices.CommandName);
            IReadOnlyList<PaletteCommand>? shown = null;
            view.ShowChoices = commands => shown = commands;
            view.ChooseLanguage();
            shown!.Single(command => command.Name == "  JSON").Execute!();
            app.LayoutAndDraw();

            Assert.Equal("Json", view.Area.HighlightingDefinition?.Name);
            Assert.Equal("Json", preview.Area.HighlightingDefinition?.Name);
            Assert.Equal(caret, view.Area.CaretOffset);
            Assert.Equal(top, view.Area.Viewport.Y);
            Assert.StartsWith("Language of ", MessageRow(app, view), StringComparison.Ordinal);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorLeft);
            Assert.False(view.Status.HasMessage);

            // A reload from disk keeps the choice, and the undo history is as it was.
            view.Reload(SourceText.Create("other", Encoding.UTF8, false));
            Assert.Equal("Json", view.Area.HighlightingDefinition?.Name);
            view.Area.Document.UndoStack.Undo();
            view.Area.Document.UndoStack.Undo();
            Assert.StartsWith("line 0", view.Area.Text, StringComparison.Ordinal);

            view.ChooseLanguage();
            shown![0].Execute!();
            Assert.Null(view.Area.HighlightingDefinition);
            Assert.Null(preview.Area.HighlightingDefinition);
        });
    }

    [Fact]
    public void Ctrl_G_opens_go_to_line()
    {
        OpenInWorkspace("one\ntwo", (app, session) =>
        {
            // The question is hosted in the editor's tab, so the workspace stays the top runnable (see TabDialogTests).
            var view = Assert.IsType<TextEditorView>(session.View);
            app.Keyboard.RaiseKeyDownEvent(TextEditorView.GoToLineKey);
            Assert.IsType<TextInputDialog>(DialogScope.Of(view)!.TopDialog);
            Assert.IsNotType<TextInputDialog>(app.TopRunnableView);
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        });
    }

    [Fact]
    public void GoToLine_clamps_the_line_and_the_column_shows_the_position_and_keeps_the_caret_in_view()
    {
        string text = string.Join("\n", Enumerable.Range(1, 40).Select(line => $"line {line}"));

        OpenInWorkspace(text, (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            ILineNavigation navigation = session;

            // Line 3 starts 14 characters in, after "line 1" and "line 2" with their breaks, and column 2 is 16.
            navigation.GoToLine(3, 2);
            Assert.Equal(16, view.Area.CaretOffset);
            Assert.EndsWith("3:3  40 lines", MessageRow(app, view), StringComparison.Ordinal);

            // A column past the end of line 2 is the end of that line, which is 13 characters in.
            navigation.GoToLine(2, 99);
            Assert.Equal(13, view.Area.CaretOffset);
            Assert.EndsWith("2:7  40 lines", MessageRow(app, view), StringComparison.Ordinal);

            // A line past the last is the last line, at its end.
            navigation.GoToLine(99, 500);
            Assert.Equal(text.Length, view.Area.CaretOffset);
            Assert.EndsWith("40:8  40 lines", MessageRow(app, view), StringComparison.Ordinal);
            app.LayoutAndDraw();
            Assert.InRange(39, view.Area.Viewport.Y, view.Area.Viewport.Y + view.Area.Viewport.Height - 1);

            // A line and a column before the start are the start of the text.
            navigation.GoToLine(0, -5);
            Assert.Equal(0, view.Area.CaretOffset);
            Assert.Equal(0, view.Area.Viewport.Y);
            Assert.EndsWith("1:1  40 lines", MessageRow(app, view), StringComparison.Ordinal);
        });
    }

    [Fact]
    public void F3_and_Shift_F3_move_between_the_matches_of_the_search()
    {
        OpenInWorkspace("one two one", (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            var search = view.SubViews.OfType<SearchBar>().Single();
            app.Keyboard.RaiseKeyDownEvent(TextEditorView.FindKey);
            search.SetQuery(new SearchQuery("one", false, false, false));

            app.Keyboard.RaiseKeyDownEvent(TextEditorView.FindNextKey);
            int first = view.Area.SelectionStart;
            app.Keyboard.RaiseKeyDownEvent(TextEditorView.FindNextKey);
            int second = view.Area.SelectionStart;
            Assert.NotEqual(first, second);

            app.Keyboard.RaiseKeyDownEvent(TextEditorView.FindPreviousKey);
            int third = view.Area.SelectionStart;
            Assert.NotEqual(second, third);
        });
    }

    [Fact]
    public void Ctrl_Y_redoes_what_Ctrl_Z_undid()
    {
        OpenInWorkspace("one", (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            view.Area.CaretOffset = view.Area.Text.Length;
            app.Keyboard.RaiseKeyDownEvent(Key.X);

            app.Keyboard.RaiseKeyDownEvent(TextEditorView.UndoKey);
            Assert.Equal("one", view.Area.Text);

            app.Keyboard.RaiseKeyDownEvent(TextEditorView.RedoKey);
            Assert.Equal("onex", view.Area.Text);
        });
    }

    [Fact]
    public void Each_label_of_the_hints_performs_the_key_it_names()
    {
        var expected = new (string Label, Key Key)[]
        {
            ("^S Save", TextEditorView.SaveKey),
            ("^F Find", TextEditorView.FindKey),
            ("^R Replace", TextEditorView.ReplaceKey),
            ("Alt+W Wrap", Key.W.WithAlt),
            ("^G Go to line", TextEditorView.GoToLineKey),
            ("Alt+L Lines", TextEditorView.LineNumbersKey),
        };
        Hint hint = TextEditorHints.Edit;
        var labels = hint.Targets.Select(target => (Label: hint.Text.Substring(target.Start, target.Length), target.Key)).ToList();
        Assert.Equal(expected, labels);
        var right = new (string Label, Key Key)[] { ("F10 Menu", Key.F10), ("^P Commands", CommandPalette.OpenKey), ("^Q Quit", TextEditorView.QuitKey) };
        Hint rightHint = TextEditorHints.Right;
        Assert.Equal(right, rightHint.Targets.Select(target => (Label: rightHint.Text.Substring(target.Start, target.Length), target.Key)));
    }

    [Fact]
    public void The_palette_lists_the_keys_of_the_hints_then_file_path_and_quit()
    {
        IReadOnlyList<PaletteCommand> commands = TextEditorHints.Commands();

        string[] names = ["Context menu", "Find", "Find next", "Find previous", "Replace", "Word wrap", "Go to line", "Line numbers", "Syntax language…", "Undo", "Redo", "Save", "Copy file path…", "Quit"];
        Assert.Equal(names, commands.Select(command => command.Name));
        Assert.DoesNotContain(commands, command => command.Key == Key.H.WithCtrl);
        Assert.NotNull(commands[^2].Execute);
    }

    [Fact]
    public void Focusing_the_find_field_shows_its_keys_on_the_hints_row_and_Enter_brings_the_editor_hints_back()
    {
        OpenInWorkspace("one\ntwo\nthree", (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            string editing = HintsRow(app, view);

            app.Keyboard.RaiseKeyDownEvent(Key.F.WithCtrl);
            Assert.StartsWith("Alt+C Case  Alt+W Word  Alt+R Regex", HintsRow(app, view), StringComparison.Ordinal);

            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            Assert.Equal(editing, HintsRow(app, view));
        });
    }

    [Fact]
    public void The_palette_lists_Line_numbers_as_Alt_L_after_Go_to_line()
    {
        IReadOnlyList<PaletteCommand> commands = TextEditorHints.Commands();
        int index = commands.ToList().FindIndex(command => command.Name == "Line numbers");

        Assert.Equal(TextEditorView.LineNumbersKey, commands[index].Key);
        Assert.Equal("Alt+L", commands[index].KeyText);
        Assert.Equal("Go to line", commands[index - 1].Name);
    }

    [Fact]
    public void Alt_L_hides_the_line_numbers_so_the_text_starts_at_the_first_column_and_shows_them_again()
    {
        OpenInWorkspace("one\ntwo\nthree", (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            // The caret is on the first line, and its mark is only a background.
            Assert.Matches(@"^\s*1 one", RowText(app, view, 0));

            app.Keyboard.RaiseKeyDownEvent(TextEditorView.LineNumbersKey);
            Assert.StartsWith("one", RowText(app, view, 0), StringComparison.Ordinal);

            app.Keyboard.RaiseKeyDownEvent(TextEditorView.LineNumbersKey);
            Assert.Matches(@"^\s*1 one", RowText(app, view, 0));
        });
    }

    [Fact]
    public void Alt_L_works_while_the_find_bar_is_open_with_the_focus_in_the_text()
    {
        OpenInWorkspace("one\ntwo\nthree", (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            app.Keyboard.RaiseKeyDownEvent(Key.F.WithCtrl);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            Assert.False(view.SubViews.OfType<SearchBar>().Single().HasFieldFocus);

            app.Keyboard.RaiseKeyDownEvent(TextEditorView.LineNumbersKey);
            Assert.StartsWith("one", RowText(app, view, 1), StringComparison.Ordinal);
        });
    }

    [Fact]
    public void A_new_tab_and_a_tab_shown_again_follow_the_line_number_choice_of_the_run()
    {
        string folder = Directory.CreateTempSubdirectory("termex-lines").FullName;
        string first = Path.Combine(folder, "first.txt");
        string second = Path.Combine(folder, "second.txt");
        try
        {
            File.WriteAllText(first, "alpha\nbeta");
            File.WriteAllText(second, "gamma\ndelta");
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, null);
            Exception? error = null;
            app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
            {
                try
                {
                    Assert.True(workspace.Open(first));
                    var firstView = Assert.IsType<TextEditorView>(Assert.IsType<TextEditorSession>(workspace.Active).View);
                    app.Keyboard.RaiseKeyDownEvent(TextEditorView.LineNumbersKey);

                    Assert.True(workspace.Open(second));
                    var secondView = Assert.IsType<TextEditorView>(Assert.IsType<TextEditorSession>(workspace.Active).View);
                    Assert.StartsWith("gamma", RowText(app, secondView, 0), StringComparison.Ordinal);

                    app.Keyboard.RaiseKeyDownEvent(TextEditorView.LineNumbersKey);
                    Assert.Matches(@"^\s*1 gamma", RowText(app, secondView, 0));

                    Assert.True(workspace.Open(first));
                    Assert.Matches(@"^\s*1 alpha", RowText(app, firstView, 0));
                }
                catch (Exception ex) { error = ex; }
                finally { app.RequestStop(workspace); }
                return false;
            });
            app.Run(workspace);
            if (error is not null) throw error;
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>Opens a temporary text file in a workspace, and runs the steps on the application's loop with its session.</summary>
    /// <param name="text">The text of the file.</param>
    /// <param name="steps">The steps, which receive the application and the opened session.</param>
    /// <param name="extension">The extension of the file, with its dot.</param>
    /// <param name="bom">Whether the file starts with a UTF-8 byte order mark.</param>
    private static void OpenInWorkspace(string text, Action<IApplication, TextEditorSession> steps, string extension = ".txt", bool bom = false)
    {
        string path = Path.Combine(Path.GetTempPath(), $"termex-text-{Guid.NewGuid():N}{extension}");
        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            if (bom)
            {
                bytes = [.. Encoding.UTF8.GetPreamble(), .. bytes];
            }

            File.WriteAllBytes(path, bytes);
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            using var workspace = new Workspace(app, [new TextEditorFactory()], Path.GetDirectoryName(path)!, null);
            Exception? error = null;
            app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
            {
                try
                {
                    Assert.True(workspace.Open(path));
                    steps(app, Assert.IsType<TextEditorSession>(workspace.Active));
                }
                catch (Exception ex) { error = ex; }
                finally { app.RequestStop(workspace); }
                return false;
            });
            app.Run(workspace);
            if (error is not null) throw error;
        }
        finally { File.Delete(path); }
    }

    /// <summary>The text of the message line's row, which is the second row from the bottom of the view: the position is on its right.</summary>
    private static string MessageRow(IApplication app, TextEditorView view) => RowText(app, view, view.Viewport.Height - 2);

    /// <summary>The text of the hints row, the last row of the view.</summary>
    private static string HintsRow(IApplication app, TextEditorView view) => RowText(app, view, view.Viewport.Height - 1);

    /// <summary>
    /// The text of a row of the view as the screen draws it. The view is laid out and drawn first, so the rows follow the current state of the
    /// search bar.
    /// </summary>
    /// <param name="app">The application, whose driver holds the screen.</param>
    /// <param name="view">The view.</param>
    /// <param name="row">The row, counted from the top of the view.</param>
    private static string RowText(IApplication app, View view, int row)
    {
        app.LayoutAndDraw();
        System.Drawing.Point origin = view.ViewportToScreen(new System.Drawing.Point(0, row));
        var driver = app.Driver!;
        return string.Concat(Enumerable.Range(origin.X, view.Viewport.Width).Select(x => driver.Contents![origin.Y, x].Grapheme)).TrimEnd();
    }

    /// <summary>
    /// Raises a key, and reports whether it opened a dialog of the type. The dialog is cancelled with Esc. The dialog's loop runs the application's
    /// timers, which is where the dialog is seen; the timer is removed when the key returns, so a key that opens nothing leaves no timer behind.
    /// </summary>
    /// <typeparam name="TDialog">The type of the dialog.</typeparam>
    /// <param name="app">The application.</param>
    /// <param name="key">The key.</param>
    private static bool Opens<TDialog>(IApplication app, Key key)
        where TDialog : View
    {
        bool opened = false;
        object? timer = app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
        {
            if (app.TopRunnableView is TDialog)
            {
                opened = true;
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            }

            return false;
        });
        app.Keyboard.RaiseKeyDownEvent(key);
        if (timer is not null)
        {
            app.RemoveTimeout(timer);
        }

        return opened;
    }
}
