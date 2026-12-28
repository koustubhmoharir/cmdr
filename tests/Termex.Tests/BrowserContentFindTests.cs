using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.Input;

namespace Termex.Tests;

/// <summary>
/// The find in files of the browser through its keys: Alt+F and its two rows, the text and the toggles, the globs, the Ignored toggle, the status, the
/// focus between the fields, and the switch with the name find.
/// </summary>
public sealed partial class BrowserViewTests
{
    // "alpha" (ignoring case) matches six lines in five files: two in docs/a.txt, one in docs/b.log, one in src/Lib/c.cs, one in top.txt (in capitals),
    // and one in misc/alphabet.txt. misc/d.txt has none. With the case kept, top.txt drops out; with the whole word, alphabet.txt does.
    private static void ContentTree(string root)
    {
        string docs = Path.Combine(root, "docs");
        string lib = Path.Combine(root, "src", "Lib");
        string misc = Path.Combine(root, "misc");
        Directory.CreateDirectory(docs);
        Directory.CreateDirectory(lib);
        Directory.CreateDirectory(misc);
        File.WriteAllText(Path.Combine(docs, "a.txt"), "alpha beta\nGamma\nalpha again\n");
        File.WriteAllText(Path.Combine(docs, "b.log"), "alpha in log\n");
        File.WriteAllText(Path.Combine(lib, "c.cs"), "let alpha = 1;\n");
        File.WriteAllText(Path.Combine(root, "top.txt"), "ALPHA shout\n");
        File.WriteAllText(Path.Combine(misc, "alphabet.txt"), "alphabet\n");
        File.WriteAllText(Path.Combine(misc, "d.txt"), "nothing here\n");
    }

    // Shows the content find, types the text, and waits for the search of that text to finish with the lines it gives. Typing does not search: Enter does.
    private static IEnumerable<bool> TypeContent(Harness h, string text, int lines)
    {
        Press(h, Key.F.WithAlt);
        Type(h, text);
        foreach (bool tick in Search(h, lines)) yield return tick;
    }

    // Enter in a field runs the search of the area's query, and the focus stays in the field. Waits for the lines it gives.
    private static IEnumerable<bool> Search(Harness h, int lines)
    {
        Press(h, Key.Enter);
        foreach (bool tick in WaitForLines(h, lines)) yield return tick;
    }

    // Waits for the content search shown to finish with the lines it gives.
    private static IEnumerable<bool> WaitForLines(Harness h, int lines)
    {
        foreach (bool tick in WaitFor(() => h.List.ContentQuery is not null && !h.List.IsSearchRunning && h.List.MatchCount == lines, "The content search"))
        {
            yield return tick;
        }
    }

    // The text of the whole screen, one row after another, for the lines of the results.
    private static string ScreenText(Harness h) => string.Join("\n", Enumerable.Range(0, h.App.Screen.Height).Select(row => Row(h, row)));

    [Fact]
    public void Alt_F_shows_the_text_and_the_files_rows_below_the_path_and_focuses_the_text_field()
    {
        Scenario(ContentTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            int last = h.App.Screen.Height - 1;
            Press(h, Key.F.WithAlt);
            yield return true;
            Assert.True(h.Browser.ContentFind.Visible);
            Assert.False(h.Browser.FindRow.Visible);
            Assert.True(h.Browser.ContentFind.TextField.HasFocus);
            Assert.Equal(4, h.List.FrameToScreen().Y);
            Assert.Equal(last, h.List.FrameToScreen().Bottom);
            Assert.Contains("Text: ", Row(h, 2));
            Assert.Contains("Aa", Row(h, 2));
            Assert.Contains("Word", Row(h, 2));
            Assert.Contains(".*", Row(h, 2));
            Assert.Contains("Files: ", Row(h, 3));
            Assert.Contains(" Not: ", Row(h, 3));
            Assert.Contains("Ignored", Row(h, 3));
        }
    }

    [Fact]
    public void Enter_in_the_text_searches_and_lists_the_files_and_their_lines_and_counts_them_in_the_status()
    {
        Scenario(ContentTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in TypeContent(h, "alpha", lines: 6)) yield return tick;
            Assert.Equal(FindMode.Content, h.List.SearchMode);
            Assert.True(h.Browser.ContentFind.TextField.HasFocus);
            Assert.Contains("6 lines in 5 files", Row(h, 0));
            Assert.Contains("alphabet.txt", Names(h.List));
            Assert.DoesNotContain("d.txt", Names(h.List));
            Assert.Contains("alpha again", ScreenText(h));

            // The focus is still in the field after Enter, so the hints are the field's until Down takes the focus to the results.
            Assert.Contains("Alt+C Case  Alt+W Word", Row(h, h.App.Screen.Height - 1));
            Press(h, Key.CursorDown);
            Assert.Contains("^D Hide", Row(h, h.App.Screen.Height - 1));
        }
    }

    [Fact]
    public void Typing_does_not_search_until_Enter_and_Enter_searches_the_text_typed_so_far()
    {
        Scenario(ContentTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F.WithAlt);
            Type(h, "alpha");
            yield return true;
            Assert.False(h.List.IsSearching);
            Assert.Null(h.List.ContentQuery);
            Assert.DoesNotContain("lines in", Row(h, 0));
            Assert.Contains("Text: alpha", Row(h, 2));

            foreach (bool tick in Search(h, lines: 6)) yield return tick;
            Assert.Equal("alpha", h.List.SearchTerms);
            Assert.True(h.Browser.ContentFind.TextField.HasFocus);
        }
    }

    [Fact]
    public void Alt_C_keeps_the_case_and_Alt_W_matches_whole_words_and_Alt_R_matches_a_regex()
    {
        Scenario(ContentTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in TypeContent(h, "alpha", lines: 6)) yield return tick;

            Press(h, Key.C.WithAlt);
            foreach (bool tick in Search(h, lines: 5)) yield return tick;
            yield return true;
            Assert.True(h.Browser.ContentFind.Toggles[0].On);
            Assert.Contains("5 lines in 4 files", Row(h, 0));
            Assert.DoesNotContain("top.txt", Names(h.List));

            Press(h, Key.C.WithAlt);
            foreach (bool tick in Search(h, lines: 6)) yield return tick;
            Press(h, Key.W.WithAlt);
            foreach (bool tick in Search(h, lines: 5)) yield return tick;
            yield return true;
            Assert.True(h.Browser.ContentFind.Toggles[1].On);
            Assert.Contains("5 lines in 4 files", Row(h, 0));
            Assert.DoesNotContain("alphabet.txt", Names(h.List));

            Press(h, Key.W.WithAlt);
            foreach (bool tick in Search(h, lines: 6)) yield return tick;
            Press(h, Key.R.WithAlt);
            foreach (bool tick in Search(h, lines: 6)) yield return tick;
            for (int i = 0; i < 5; i++) Press(h, Key.Backspace);
            Type(h, "^alpha\\s");
            foreach (bool tick in Search(h, lines: 4)) yield return tick;
            yield return true;
            Assert.True(h.Browser.ContentFind.Toggles[2].On);
            Assert.Contains("4 lines in 3 files", Row(h, 0));
            Assert.DoesNotContain("alphabet.txt", Names(h.List));
        }
    }

    [Fact]
    public void The_include_and_exclude_globs_narrow_the_files_together()
    {
        Scenario(ContentTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in TypeContent(h, "alpha", lines: 6)) yield return tick;

            Press(h, Key.Tab);
            yield return true;
            Assert.True(h.Browser.ContentFind.IncludeField.HasFocus);
            Type(h, "*.txt");
            foreach (bool tick in Search(h, lines: 4)) yield return tick;
            yield return true;
            Assert.Contains("4 lines in 3 files", Row(h, 0));
            Assert.DoesNotContain("b.log", Names(h.List));
            Assert.DoesNotContain("c.cs", Names(h.List));

            Press(h, Key.Tab);
            yield return true;
            Assert.True(h.Browser.ContentFind.ExcludeField.HasFocus);
            Type(h, "docs");
            foreach (bool tick in Search(h, lines: 2)) yield return tick;
            yield return true;
            Assert.Contains("2 lines in 2 files", Row(h, 0));
            Assert.Contains("top.txt", Names(h.List));
            Assert.Contains("alphabet.txt", Names(h.List));
            Assert.DoesNotContain("a.txt", Names(h.List));
        }
    }

    [Fact]
    public void The_ignored_toggle_includes_the_files_that_git_ignores_and_Alt_I_flips_it()
    {
        Scenario(
            root =>
            {
                Directory.CreateDirectory(Path.Combine(root, ".git"));
                File.WriteAllText(Path.Combine(root, ".gitignore"), "*.log\n");
                File.WriteAllText(Path.Combine(root, "a.txt"), "alpha\nalpha\n");
                File.WriteAllText(Path.Combine(root, "b.log"), "alpha\n");
            },
            Body,
            width: 100,
            height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in TypeContent(h, "alpha", lines: 2)) yield return tick;
            Assert.Contains("2 lines in 1 file", Row(h, 0));
            Assert.DoesNotContain("b.log", Names(h.List));

            Press(h, Key.I.WithAlt);
            foreach (bool tick in Search(h, lines: 3)) yield return tick;
            yield return true;
            Assert.True(h.Browser.ContentFind.Toggles[3].On);
            Assert.Contains("3 lines in 2 files", Row(h, 0));
            Assert.Contains("b.log", Names(h.List));
        }
    }

    [Fact]
    public void An_invalid_regex_shows_its_error_in_the_status_and_no_rows()
    {
        Scenario(ContentTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F.WithAlt);
            Press(h, Key.R.WithAlt);
            Type(h, "(");
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => h.List.Error == "invalid pattern", "The error")) yield return tick;
            yield return true;
            Assert.Contains("invalid pattern", Row(h, 0));
            Assert.Empty(h.List.Entries);
        }
    }

    [Fact]
    public void Esc_closes_the_content_find_and_ends_the_search_and_keeps_its_globs_for_the_next_time()
    {
        Scenario(ContentTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            int last = h.App.Screen.Height - 1;
            Press(h, Key.F.WithAlt);
            Type(h, "alpha");
            Press(h, Key.Tab);
            Type(h, "*.txt");
            foreach (bool tick in Search(h, lines: 4)) yield return tick;

            Press(h, Key.Esc);
            yield return true;
            Assert.False(h.Browser.ContentFind.Visible);
            Assert.Equal(string.Empty, h.Browser.ContentFind.SearchText);
            Assert.False(h.List.IsSearching);
            Assert.Equal(h.Root, h.List.Folder);
            Assert.Equal(last, h.List.FrameToScreen().Bottom);
            Assert.True(h.List.HasFocus);

            Press(h, Key.F.WithAlt);
            yield return true;
            Assert.True(h.Browser.ContentFind.Visible);
            Assert.Equal("*.txt", h.Browser.ContentFind.IncludeField.Text);
        }
    }

    [Fact]
    public void Ctrl_F_gives_way_to_the_name_find_and_Alt_F_brings_the_content_find_back_each_with_its_own_text()
    {
        Scenario(ContentTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in TypeContent(h, "alpha", lines: 6)) yield return tick;

            Press(h, Key.F.WithCtrl);
            yield return true;
            Assert.False(h.Browser.ContentFind.Visible);
            Assert.True(h.Browser.FindRow.Visible);
            Assert.True(h.Find.HasFocus);
            Assert.Equal(string.Empty, h.Find.Text);

            // The name find is open with no words, which is an empty find: it lists the owner's rows and no results.
            Assert.True(h.List.IsSearching);
            Assert.Equal(string.Empty, h.List.SearchTerms);

            Type(h, "beta");
            foreach (bool tick in WaitFor(() => h.List.SearchMode == FindMode.Name && h.List.SearchTerms == "beta" && !h.List.IsSearchRunning, "The name search")) yield return tick;

            Press(h, Key.F.WithAlt);
            foreach (bool tick in WaitForLines(h, lines: 6)) yield return tick;
            yield return true;
            Assert.False(h.Browser.FindRow.Visible);
            Assert.True(h.Browser.ContentFind.Visible);
            Assert.Equal("alpha", h.Browser.ContentFind.SearchText);
            Assert.Equal("beta", h.Find.Text);

            Press(h, Key.F.WithCtrl);
            yield return true;
            Assert.Equal("beta", h.Find.Text);
            Assert.Equal("alpha", h.Browser.ContentFind.SearchText);
        }
    }

    [Fact]
    public void Tab_cycles_the_three_fields_and_Shift_Tab_goes_back()
    {
        Scenario(ContentTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F.WithAlt);
            yield return true;
            Assert.True(h.Browser.ContentFind.TextField.HasFocus);

            Press(h, Key.Tab);
            yield return true;
            Assert.True(h.Browser.ContentFind.IncludeField.HasFocus);

            Press(h, Key.Tab);
            yield return true;
            Assert.True(h.Browser.ContentFind.ExcludeField.HasFocus);

            Press(h, Key.Tab);
            yield return true;
            Assert.True(h.Browser.ContentFind.TextField.HasFocus);

            Press(h, Key.Tab.WithShift);
            yield return true;
            Assert.True(h.Browser.ContentFind.ExcludeField.HasFocus);
        }
    }

    [Fact]
    public void Enter_keeps_the_focus_in_the_field_and_Down_in_a_field_moves_the_focus_to_the_list_which_shows_the_results()
    {
        Scenario(ContentTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in TypeContent(h, "alpha", lines: 6)) yield return tick;
            Assert.True(h.Browser.ContentFind.TextField.HasFocus);
            Assert.True(h.Browser.ContentFind.Visible);

            // Down in the text field goes to the list, which shows the results. From the list, Tab goes to the text field of the find, and Tab
            // again to the include field, where Down goes to the list once more.
            Press(h, Key.CursorDown);
            yield return true;
            Assert.True(h.List.HasFocus);
            Press(h, Key.Tab);
            yield return true;
            Assert.True(h.Browser.ContentFind.TextField.HasFocus);
            Press(h, Key.Tab);
            yield return true;
            Assert.True(h.Browser.ContentFind.IncludeField.HasFocus);
            Press(h, Key.CursorDown);
            yield return true;
            Assert.True(h.List.HasFocus);
        }
    }

    [Fact]
    public void Clicking_a_toggle_flips_it_and_the_search_follows()
    {
        Scenario(ContentTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in TypeContent(h, "alpha", lines: 6)) yield return tick;
            System.Drawing.Point chip = h.Browser.ContentFind.Toggles[0].FrameToScreen().Location;
            h.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonPressed, ScreenPosition = new System.Drawing.Point(chip.X + 1, chip.Y) });
            foreach (bool tick in Search(h, lines: 5)) yield return tick;
            yield return true;
            Assert.True(h.Browser.ContentFind.Toggles[0].On);
            Assert.Contains("5 lines in 4 files", Row(h, 0));
        }
    }

    [Fact]
    public void The_palette_lists_find_in_files_and_runs_it()
    {
        Scenario(ContentTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            IReadOnlyList<PaletteCommand> commands = PaletteOf(h);
            Assert.Contains(commands, command => command.Name == "Find in files" && command.KeyText == "Alt+F");
            RunCommand(h, "Find in files");
            yield return true;
            Assert.True(h.Browser.ContentFind.Visible);
            Assert.True(h.Browser.ContentFind.TextField.HasFocus);
        }
    }

    [Fact]
    public void A_split_pane_has_its_own_content_find()
    {
        Scenario(ContentTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F6);
            yield return true;
            BrowserPane other = h.Browser.Other ?? throw new InvalidOperationException("The browser is not split.");
            foreach (bool tick in WaitFor(() => !other.List.IsLoading && other.List.Folder.Length > 0, "The other folder")) yield return tick;

            foreach (bool tick in TypeContent(h, "alpha", lines: 6)) yield return tick;
            Assert.True(h.Browser.ContentFind.Visible);
            Assert.False(other.ContentFind.Visible);
            Assert.False(other.List.IsSearching);
            Assert.Contains("6 lines in 5 files", Row(h, 0));
        }
    }

    [Fact]
    public void An_empty_text_on_Enter_ends_the_content_search_and_the_area_stays_with_its_focus()
    {
        Scenario(ContentTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in TypeContent(h, "alpha", lines: 6)) yield return tick;
            for (int i = 0; i < 5; i++) Press(h, Key.Backspace);
            yield return true;
            Assert.Equal(6, h.List.MatchCount);

            Press(h, Key.Enter);
            yield return true;
            Assert.False(h.List.IsSearching);
            Assert.Equal(h.Root, h.List.Folder);
            Assert.True(h.Browser.ContentFind.Visible);
            Assert.True(h.Browser.ContentFind.TextField.HasFocus);
        }
    }

    [Fact]
    public void Up_on_the_first_row_returns_to_the_field_that_had_the_focus_last_with_its_text_and_no_selection()
    {
        Scenario(ContentTree, Body, width: 120, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in TypeContent(h, "alpha", lines: 6)) yield return tick;
            Press(h, Key.Tab);
            Press(h, Key.Tab);
            Type(h, "docs");
            Press(h, Key.CursorUp);
            yield return true;
            Assert.True(h.Browser.ContentFind.ExcludeField.HasFocus);
            var current = h.List.Current?.FullPath;
            Press(h, Key.CursorDown);
            yield return true;
            Assert.True(h.List.HasFocus);
            Assert.Equal(current, h.List.Current?.FullPath);

            Press(h, Key.Home);
            Press(h, Key.CursorUp);
            yield return true;
            Assert.True(h.Browser.ContentFind.ExcludeField.HasFocus);
            Assert.Equal("docs", h.Browser.ContentFind.ExcludeField.Text);

            Type(h, "/");
            yield return true;
            Assert.Equal("docs/", h.Browser.ContentFind.ExcludeField.Text);
        }
    }

    [Fact]
    public void Up_on_the_first_row_returns_to_the_text_field_when_no_other_field_had_the_focus()
    {
        Scenario(ContentTree, Body, width: 120, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in TypeContent(h, "alpha", lines: 6)) yield return tick;
            Press(h, Key.CursorDown);
            Press(h, Key.Home);
            Press(h, Key.CursorUp);
            yield return true;

            Assert.True(h.Browser.ContentFind.TextField.HasFocus);
            Type(h, "s");
            yield return true;
            Assert.Equal("alphas", h.Browser.ContentFind.SearchText);
        }
    }

    [Fact]
    public void Ctrl_F_with_the_caret_in_the_middle_of_the_text_gives_way_to_the_name_find()
    {
        Scenario(ContentTree, Body, width: 120, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F.WithAlt);
            Type(h, "alpha");
            Press(h, Key.CursorLeft);
            Press(h, Key.CursorLeft);
            Press(h, Key.F.WithCtrl);
            yield return true;

            Assert.True(h.Browser.FindRow.Visible);
            Assert.False(h.Browser.ContentFind.Visible);
        }
    }

    [Fact]
    public void Ctrl_F_in_the_path_with_the_caret_in_the_middle_of_the_path_shows_the_name_find()
    {
        Scenario(ContentTree, Body, width: 120, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            yield return true;
            Press(h, Key.L.WithCtrl);
            Press(h, Key.End);
            for (int i = 0; i < 3; i++) Press(h, Key.CursorLeft);
            Press(h, Key.F.WithCtrl);
            yield return true;

            Assert.True(h.Browser.FindRow.Visible);
        }
    }

    [Fact]
    public void The_hints_of_the_content_find_name_its_fields_and_its_list_and_the_list_hint_gives_the_fold()
    {
        Scenario(ContentTree, Body, width: 120, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            int last = h.App.Screen.Height - 1;
            Press(h, Key.F.WithAlt);
            yield return true;
            Assert.StartsWith("Alt+C Case  Alt+W Word  Alt+R Regex  Alt+I Ignored   ", Row(h, last), StringComparison.Ordinal);

            foreach (bool tick in TypeContent(h, "alpha", lines: 6)) yield return tick;
            Press(h, Key.CursorDown);
            yield return true;
            Assert.True(h.List.HasFocus);
            Assert.StartsWith("^D Hide  Alt+← → Scope  Alt+0 Fold   ", Row(h, last), StringComparison.Ordinal);

            Press(h, Key.Home);
            Press(h, Key.CursorUp);
            yield return true;
            Assert.True(h.Browser.ContentFind.TextField.HasFocus);
            Assert.StartsWith("Alt+C Case  Alt+W Word  Alt+R Regex  Alt+I Ignored   ", Row(h, last), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void At_80_columns_the_content_field_hint_shows_all_four_toggles()
    {
        Scenario(ContentTree, Body, width: 80, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F.WithAlt);
            yield return true;
            // The toggles belong to the field, so ⇧F10 Folder is dropped before them.
            string row = Row(h, h.App.Screen.Height - 1);
            Assert.Contains("Alt+C Case  Alt+W Word  Alt+R Regex  Alt+I Ignored", row);
            Assert.Matches("F10 Item  \\^P Commands$", row.TrimEnd());
        }
    }

    [Fact]
    public void Open_of_the_item_menu_and_the_palette_opens_a_matching_line_as_Enter_does()
    {
        Scenario(ContentTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in TypeContent(h, "alpha", lines: 6)) yield return tick;
            h.List.SetFocus();

            // The second matching line of docs/a.txt, so that opening the file alone would not do.
            for (int i = 0; i < 20 && !(h.List.Current?.Name == "a.txt" && h.Host.OpenedAt is [.., { Line: 3 }]); i++)
            {
                Press(h, Key.CursorDown);
                if (h.List.Current?.Name == "a.txt") Press(h, Key.Enter);
                yield return true;
            }

            var entered = h.Host.OpenedAt[^1];
            Assert.Equal(3, entered.Line);
            h.Host.OpenedAt.Clear();
            h.Host.Opened.Clear();

            IReadOnlyList<PaletteCommand> menu = [];
            h.Browser.ShowMenu = (_, groups) => menu = [.. groups.SelectMany(group => group)];
            Press(h, Key.F10);
            menu.Single(command => command.Name == "Open").Execute!();
            PaletteOf(h).Single(command => command.Name == "Open").Execute!();

            Assert.Equal([(entered.Path, entered.Line, entered.Column), (entered.Path, entered.Line, entered.Column)],
                h.Host.OpenedAt.Select(opened => (opened.Path, opened.Line, opened.Column)));
            Assert.Empty(h.Host.Opened);
        }
    }

    [Fact]
    public void Alt_0_folds_the_files_and_lines_of_a_content_search_and_unfolds_them()
    {
        Scenario(ContentTree, Body, width: 120, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in TypeContent(h, "alpha", lines: 6)) yield return tick;
            int rows = h.List.Entries.Count;

            Press(h, Key.D0.WithAlt);
            yield return true;
            Assert.True(h.List.IsAnyCollapsed);
            Assert.True(h.List.Entries.Count < rows);
            Assert.Equal("Expand all", PaletteOf(h).Single(command => command.KeyText == "Alt+0").Name);

            Press(h, Key.D0.WithAlt);
            yield return true;
            Assert.False(h.List.IsAnyCollapsed);
            Assert.Equal(rows, h.List.Entries.Count);
        }
    }

    [Fact]
    public void A_content_search_that_ends_while_a_preview_shows_is_closed_so_the_text_does_not_come_back_with_the_listing()
    {
        Scenario(ContentTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in TypeContent(h, "alpha", lines: 6)) yield return tick;
            // Right expands a file row of the results, so the preview is shown from its line row.
            CursorTo(h, "top.txt");
            Press(h, Key.CursorDown);
            Press(h, Key.CursorRight);
            foreach (bool tick in WaitFor(() => !h.List.Visible, "The preview")) yield return tick;
            Assert.False(h.Browser.ContentFind.Visible);

            // The search ends while the preview shows, as a Reveal of the active file does. Blank words would be an empty name find now, so the search is ended.
            h.List.EndFind();
            yield return true;
            Assert.Equal(string.Empty, h.Browser.ContentFind.SearchText);

            Press(h, Key.Esc);
            yield return true;

            // The first Esc closes the find bar that a line preview opens with the query; the second closes the preview.
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => h.List.Visible, "The list")) yield return tick;
            yield return true;
            Assert.False(h.Browser.ContentFind.Visible);
            Assert.Equal(string.Empty, h.Browser.ContentFind.SearchText);
            Assert.False(h.Browser.FindRow.Visible);
            Assert.False(h.List.IsSearching);
            Assert.DoesNotContain("Text: ", ScreenText(h));
            Assert.Equal(2, h.List.FrameToScreen().Y);
        }
    }
}
