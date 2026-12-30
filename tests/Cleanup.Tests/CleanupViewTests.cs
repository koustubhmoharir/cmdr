using Cleanup.Core.Scan;
using Cleanup.Tui;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Cleanup.Tests;

/// <summary>
/// The tab's screen, driven through the ANSI driver with real keys and mouse events. The rows are compared as text at 100, 60 and 40 columns.
/// </summary>
[Collection("Terminal GUI")]
public sealed class CleanupViewTests
{
    private const string Go = "goBuildTemp";
    private const string Vitest = "vitestCaches";
    private const long Megabyte = 1024 * 1024;

    [Fact]
    public void Last_used_colors_dates_by_utc_age_and_times_on_each_row_band()
    {
        DateTime now = new(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
        DateTime[] dates = [now.AddHours(-1), now.AddDays(-3), now.AddDays(-20), now.AddDays(-100), now.AddDays(-400)];
        var category = CleanupFixtures.Category(Go, "Go temp", false) with
        {
            Items = dates.Select((date, i) => new ScanItem($"/work/item{i}", Go, 10 - i, 1, date)).ToArray(),
        };
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([category]));
        model.ExpandAll();
        Screen screen = new Fixture(model, now: now).Run(100, 16);
        int x = CleanupColumns.For(100).LastUsedX;

        foreach (DateTime date in dates)
        {
            string formatted = date.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            int y = screen.RowOf(formatted);
            Assert.Equal(FileListColumns.AgeColor(date, now), screen.Cells[y][x].Attribute.Foreground);
            Assert.Equal(FileListColumns.TimeColor, screen.Cells[y][x + 11].Attribute.Foreground);
            Assert.Equal(screen.Cells[y][0].Attribute.Background, screen.Cells[y][x].Attribute.Background);
            Assert.Equal(screen.Cells[y][0].Attribute.Background, screen.Cells[y][x + 10].Attribute.Background);
            Assert.Equal(screen.Cells[y][0].Attribute.Background, screen.Cells[y][x + 11].Attribute.Background);
        }
        Assert.NotEqual(screen.At(dates[0].ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)).Foreground,
            screen.At(dates[1].ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)).Foreground);
        Assert.NotEqual(screen.Cells[screen.RowOf("item0")][x].Attribute.Background, screen.Cells[screen.RowOf("item1")][x].Attribute.Background);
    }

    [Fact]
    public void Last_used_colors_refused_items_and_leaves_missing_and_narrow_columns_blank()
    {
        DateTime now = CleanupFixtures.CheckedUtc;
        DateTime used = now.AddDays(-40);
        var category = CleanupFixtures.Refusing(Vitest, "Vitest caches", "/work/refused", "/work/missing");
        category = category with { Refused = [category.Refused[0] with { LastUsedUtc = used }, category.Refused[1]] };
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([category]));
        model.ExpandAll();
        Screen screen = new Fixture(model, now: now).Run(100, 16);
        int x = CleanupColumns.For(100).LastUsedX;
        int refused = screen.RowOf("/work/refused");
        int missing = screen.RowOf("/work/missing");
        Assert.Contains("2026-11-09 12:00", screen.Text(refused));
        Assert.Equal(FileListColumns.AgeColor(used, now), screen.Cells[refused][x].Attribute.Foreground);
        Assert.Equal(FileListColumns.TimeColor, screen.Cells[refused][x + 11].Attribute.Foreground);
        Assert.Equal(new string(' ', 16), string.Concat(screen.Cells[missing].Skip(x).Take(16).Select(cell => cell.Grapheme)));

        Screen narrow = new Fixture(model, now: now).Run(40, 16);
        Assert.DoesNotContain("2026-11-09", narrow.Text(narrow.RowOf("/work/refused")));
    }

    [Fact]
    public void The_header_the_titles_and_the_categories_by_size_are_drawn()
    {
        var fixture = new Fixture();

        Screen screen = fixture.Run(100, 14);

        Assert.Contains("Checked at 12:00, 12 minutes ago", screen.Text(0));
        Assert.Contains("Selected 0 B of 30.0 MB", screen.Text(0));
        Assert.Contains("What", screen.Text(1));
        Assert.Equal(PickerColors.Section, screen.At("Safe to delete").Foreground);
        Assert.Contains("Size", screen.Text(1));
        Assert.Contains("Items", screen.Text(1));
        Assert.Contains("Last used", screen.Text(1));
        Assert.Contains("Go temp", screen.Text(3));
        Assert.Contains("30.0 MB", screen.Text(3));
        Assert.Contains("Vitest caches", screen.Text(4));
        Assert.Contains("2.0 KB", screen.Text(4));
    }

    [Fact]
    public void The_explanation_row_explains_the_cursor_and_the_hints_name_the_keys()
    {
        var fixture = new Fixture();

        Screen screen = fixture.Run(100, 14);

        Assert.Contains("It is safe to delete.", screen.Text(11));
        Assert.Contains("It is slower the next time.", screen.Text(12));
        Assert.Contains("Del Delete", screen.Text(13));
        Assert.Contains("F5 Check", screen.Text(13));
        Assert.Contains("^P Commands", screen.Text(13));
    }

    [Fact]
    public void Space_ticks_the_cursor_category_and_the_header_totals_and_the_free_space_follow()
    {
        var fixture = new Fixture();

        Screen screen = fixture.Run(100, 14, app => app.Keyboard.RaiseKeyDownEvent(Key.Space));

        Assert.StartsWith("[x]", screen.Text(3));
        Assert.Contains("Selected 30.0 MB of 30.0 MB · Free 500.0 MB → 530.0 MB", screen.Text(0));
        Assert.Equal(2, fixture.Model.TickedCount);
    }

    [Fact]
    public void Right_expands_the_category_and_its_items_are_drawn_with_their_boxes_under_it()
    {
        var fixture = new Fixture();

        Screen screen = fixture.Run(100, 14, app => app.Keyboard.RaiseKeyDownEvent(Key.CursorRight));

        Assert.Contains("▾", screen.Text(3));
        Assert.Equal(14, screen.ColumnOf("/work/goBuildTemp/a"));
        Assert.StartsWith("[ ]", screen.Text(4));
        Assert.Contains("/work/goBuildTemp/b", screen.Text(4));
        Assert.Contains("/work/goBuildTemp/a", screen.Text(5));
        Assert.Contains("Vitest caches", screen.Text(6));
    }

    [Fact]
    public void Enter_shows_the_folder_of_a_category_and_the_path_of_an_item()
    {
        var fixture = new Fixture();

        fixture.Run(100, 14, app => app.Keyboard.RaiseKeyDownEvent(Key.Enter), app => app.Keyboard.RaiseKeyDownEvent(Key.CursorRight), app => app.Keyboard.RaiseKeyDownEvent(Key.CursorDown), app => app.Keyboard.RaiseKeyDownEvent(Key.Enter));

        Assert.Equal(new[] { "/work/goBuildTemp", "/work/goBuildTemp/b" }, fixture.Events.Shown.ToArray());
    }

    [Fact]
    public void Space_on_the_kept_row_does_nothing_and_the_explanation_says_what_kept_is()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Refusing(Vitest, "Vitest caches", "/work/v/x")]));
        var fixture = new Fixture(model);

        Screen screen = fixture.Run(100, 14, app => app.Keyboard.RaiseKeyDownEvent(Key.CursorDown), app => app.Keyboard.RaiseKeyDownEvent(Key.Space));

        Assert.Equal(0, fixture.Model.TickedCount);
        Assert.Contains("These items failed a check.", screen.Text(11));
    }

    [Fact]
    public void Del_asks_through_the_event_and_F5_F4_and_Ctrl_O_raise_theirs()
    {
        var fixture = new Fixture();

        fixture.Run(100, 14,
            app => app.Keyboard.RaiseKeyDownEvent(Key.Delete),
            app => app.Keyboard.RaiseKeyDownEvent(Key.F5),
            app => app.Keyboard.RaiseKeyDownEvent(Key.F4),
            app => app.Keyboard.RaiseKeyDownEvent(Key.O.WithCtrl));

        Assert.Equal(1, fixture.Events.Deletes);
        Assert.Equal(1, fixture.Events.Checks);
        Assert.Equal(1, fixture.Events.Configs);
        Assert.Equal(1, fixture.Events.ConfigLists);
    }

    [Fact]
    public void While_a_deletion_runs_the_keys_that_change_the_list_say_why_and_do_nothing()
    {
        var fixture = new Fixture();
        fixture.View.SetState(new DeletingState(0, 3));

        Screen screen = fixture.Run(100, 14,
            app => app.Keyboard.RaiseKeyDownEvent(Key.Space),
            app => app.Keyboard.RaiseKeyDownEvent(Key.Delete),
            app => app.Keyboard.RaiseKeyDownEvent(Key.F5),
            app => app.Keyboard.RaiseKeyDownEvent(Key.F4));

        Assert.Contains("Deleting is running. Esc stops it.", screen.Text(12));
        Assert.Contains("Deleting… 0 of 3", screen.Text(0));
        Assert.Equal(0, fixture.Model.TickedCount);
        Assert.Equal(0, fixture.Events.Deletes);
        Assert.Equal(0, fixture.Events.Checks);
        Assert.Equal(0, fixture.Events.Configs);
        Assert.Contains("Esc Stop", screen.Text(13));
    }

    [Fact]
    public void Esc_stops_a_check_or_a_deletion_and_does_nothing_when_the_tab_is_ready()
    {
        var ready = new Fixture();
        ready.Run(100, 14, app => app.Keyboard.RaiseKeyDownEvent(Key.Esc));
        Assert.Equal(0, ready.Events.Stops);

        var checking = new Fixture();
        checking.View.SetState(new CheckingState(1, 3));
        checking.Run(100, 14, app => app.Keyboard.RaiseKeyDownEvent(Key.Esc));
        Assert.Equal(1, checking.Events.Stops);
    }

    [Fact]
    public void While_a_check_runs_the_categories_arrive_in_the_design_order_with_the_count_in_the_header()
    {
        var model = new CleanupModel();
        var fixture = new Fixture(model, ready: false);
        model.BeginCheck();
        model.AddCategory(CleanupFixtures.Category(Vitest, "Vitest caches", false, ("/work/vitest/x", 2048)));
        model.AddCategory(CleanupFixtures.Category(Go, "Go temp", false, ("/work/goBuildTemp/a", 10 * Megabyte)));
        fixture.View.SetState(new CheckingState(2, 14));

        Screen screen = fixture.Run(100, 14);

        Assert.Contains("Checking… 2 of 14", screen.Text(0));
        Assert.Contains("Go temp", screen.Text(3));
        Assert.Contains("Vitest caches", screen.Text(4));
    }

    [Fact]
    public void A_message_fills_the_tab_in_place_of_the_list()
    {
        var fixture = new Fixture();
        fixture.View.SetState(new MessageState("Cleanup is not supported on this system yet (windows)."));

        Screen screen = fixture.Run(100, 14);

        Assert.Contains("Cleanup is not supported on this system yet (windows).", screen.Text(2));
        Assert.DoesNotContain("[ ]", screen.Text(2));
        Assert.DoesNotContain("Go temp", string.Concat(Enumerable.Range(0, screen.Cells.Count).Select(screen.Text)));
    }

    [Fact]
    public void A_long_message_is_wrapped_so_that_its_end_shows()
    {
        var fixture = new Fixture();
        fixture.View.SetState(new MessageState("/srv/a/long/folder/name/for/cleanup.json: allowed[0]: must not be the root of the file system"));

        Screen screen = fixture.Run(40, 14);

        Assert.Contains("file system", string.Concat(Enumerable.Range(2, 6).Select(screen.Text)));
    }

    [Fact]
    public void A_stale_check_is_drawn_in_the_warning_colour()
    {
        var fixture = new Fixture(now: CleanupFixtures.CheckedUtc.AddHours(2));

        Screen screen = fixture.Run(100, 14);

        Assert.Contains("Checked at 12:00, 2 hours ago", screen.Text(0));
        Assert.Equal(CleanupView.Warning, screen.At("Checked at").Foreground);
    }

    [Fact]
    public void A_click_on_a_box_ticks_and_a_click_on_a_mark_expands()
    {
        var fixture = new Fixture();

        Screen screen = fixture.Run(100, 14,
            app => app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new(1, 3) }),
            app => app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new(8, 3) }));

        Assert.Equal(2, fixture.Model.TickedCount);
        Assert.Contains("▾", screen.Text(3));
        Assert.Contains("/work/goBuildTemp/b", screen.Text(4));
    }

    [Fact]
    public void A_double_click_on_a_row_shows_it_and_the_right_button_opens_the_menu()
    {
        var fixture = new Fixture();

        fixture.Run(100, 14,
            app => app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonDoubleClicked, ScreenPosition = new(20, 4) }),
            app => app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = new(20, 2) }));

        Assert.Equal(new[] { "/work/" + Vitest }, fixture.Events.Shown.ToArray());
        Assert.Single(fixture.Events.Menus);
        Assert.Contains("Delete ticked items", fixture.Events.Menus[0]);
    }

    [Fact]
    public void Ctrl_P_opens_the_palette_with_every_command_and_each_names_its_key()
    {
        var fixture = new Fixture();

        fixture.Run(100, 14, app => app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey));

        Assert.Equal(1, fixture.Events.Palettes);
        string[] names = fixture.Events.PaletteNames.ToArray();
        foreach (string expected in new[] { "Open folder", "Tick", "Expand", "Collapse", "Delete ticked items", "Check again", "Edit config", "Cleanup configs…", "Stop" })
        {
            Assert.Contains(expected, names);
        }
    }

    [Fact]
    public void The_wheel_moves_the_rows_and_the_cursor_stays_among_the_rows_shown()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan(Enumerable.Range(0, 30).Select(i => CleanupFixtures.Category($"cat{i:00}", $"Cat {i:00}", false, ($"/work/cat{i:00}/x", 1))).ToList()));
        var fixture = new Fixture(model);

        Screen screen = fixture.Run(100, 10, app => app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.WheeledDown, ScreenPosition = new(5, 5) }));

        Assert.Contains("Cat 02", screen.Text(2));
        Assert.Equal(3, fixture.Model.CursorIndex);
    }

    [Fact]
    public void At_60_columns_the_count_is_dropped_and_at_40_the_last_used_time_too()
    {
        var fixture = new Fixture();
        Screen sixty = fixture.Run(60, 14);
        Assert.DoesNotContain("Items", sixty.Text(1));
        Assert.Contains("Last used", sixty.Text(1));

        var other = new Fixture();
        Screen forty = other.Run(40, 14);
        Assert.DoesNotContain("Last used", forty.Text(1));
        Assert.Contains("Size", forty.Text(1));
        Assert.Contains("30.0 MB", forty.Text(3));
    }

    [Fact]
    public void The_category_row_is_drawn_as_exact_text_at_100_60_and_40_columns()
    {
        const string name = "[ ]     ▸ Go temp";
        Assert.Equal(name.PadRight(44) + "30.0 MB".PadRight(15) + "2", new Fixture().Run(100, 14).Text(3));
        Assert.Equal(name.PadRight(35) + "30.0 MB", new Fixture().Run(60, 14).Text(3));
        Assert.Equal(name.PadRight(33) + "30.0 MB", new Fixture().Run(40, 14).Text(3));
    }

    [Fact]
    public void A_name_with_a_control_character_is_drawn_without_it_and_a_wide_character_keeps_the_row()
    {
        var model = new CleanupModel();
        // The items are listed in the order given, which a scan gives them biggest first.
        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Category(Go, "Go temp", false, ("/work/界/c", 20 * Megabyte), ("/work/a\u0001b", 10 * Megabyte))]));
        var fixture = new Fixture(model);

        Screen screen = fixture.Run(100, 14, app => app.Keyboard.RaiseKeyDownEvent(Key.CursorRight));

        Assert.DoesNotContain('\u0001', string.Concat(Enumerable.Range(0, screen.Cells.Count).Select(screen.Text)));
        Assert.Contains("界", screen.Text(4));
        Assert.Contains("20.0 MB", screen.Text(4));
        Assert.Contains("/work/a b", screen.Text(5));
    }

    [Fact]
    public void A_category_whose_items_cannot_be_rebuilt_says_so_in_the_error_colour()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Unrebuildable("claudeScratch", "Claude scratch", ("/tmp/claude/s/1", 5))]));
        var fixture = new Fixture(model);

        Screen screen = fixture.Run(100, 14);

        Assert.Contains("Claude scratch", screen.Text(3));
        Assert.Contains("cannot be rebuilt", screen.Text(3));
        Assert.Equal(StatusColors.Error, screen.At("cannot be rebuilt").Foreground);
    }

    [Fact]
    public void The_cursor_name_is_on_its_own_colour_and_the_other_names_are_not()
    {
        var fixture = new Fixture();

        Screen screen = fixture.Run(100, 14);

        Attribute selected = screen.At("Go temp");
        Attribute other = screen.At("Vitest caches");
        Assert.Equal(SelectionColors.OnOwnColor(PickerColors.Name(screen.Normal.Background), TextStyle.Bold, dimmed: false).Background, selected.Background);
        Assert.NotEqual(selected.Background, other.Background);
    }

    [Fact]
    public void A_message_on_the_message_line_is_cleared_by_the_next_key()
    {
        var fixture = new Fixture();
        fixture.View.SetState(new DeletingState(0, 1));

        fixture.Run(100, 14,
            app => app.Keyboard.RaiseKeyDownEvent(Key.Delete),
            app => app.Keyboard.RaiseKeyDownEvent(Key.CursorDown));

        // Screens: the first draw, the draw after the focus, then one after each key.
        Assert.Contains("Deleting is running. Esc stops it.", fixture.Screens[2].Text(12));
        Assert.DoesNotContain("Deleting is running. Esc stops it.", fixture.Screens[3].Text(12));
        Assert.Contains("It is slower the next time.", fixture.Screens[3].Text(12));
    }

    [Fact]
    public void Pending_categories_show_disabled_boxes_and_distinct_progress()
    {
        var model = new CleanupModel();
        model.BeginCheck();
        model.SetPending([(Go, "Go temp"), (Vitest, "Vitest caches")]);
        model.SetProgress(Go, 123);
        var fixture = new Fixture(model, ready: false);
        fixture.View.SetState(new CheckingState(0, 2));

        Screen screen = fixture.Run(100, 14, app => app.Keyboard.RaiseKeyDownEvent(Key.Space));

        Assert.Contains("Checking… 123", screen.Text(3));
        Assert.Contains("Waiting…", screen.Text(4));
        Assert.StartsWith("[ ]", screen.Text(3));
        Assert.Equal(TextStyle.Faint, screen.At("[ ]").Style & TextStyle.Faint);
        Assert.Equal(0, model.TickedCount);
    }

    /// <summary>A tab over a model with two categories, and the events it raised.</summary>
    private sealed class Fixture
    {
        public Fixture(CleanupModel? model = null, bool ready = true, DateTime? now = null)
        {
            Model = model ?? DefaultModel();
            Events = new Recorded();
            View = new CleanupView(
                Model,
                () => now ?? CleanupFixtures.CheckedUtc.AddMinutes(12),
                TimeZoneInfo.Utc,
                () => [new DiskSpaceInfo("/", 500 * Megabyte)]);
            View.ShowRequested += path => Events.Shown.Add(path);
            View.DeleteRequested += () => Events.Deletes++;
            View.CheckRequested += () => Events.Checks++;
            View.ConfigRequested += () => Events.Configs++;
            View.ConfigsRequested += () => Events.ConfigLists++;
            View.StopRequested += () => Events.Stops++;
            View.ShowMenu = (anchor, groups) => Events.Menus.Add(string.Join(",", groups.SelectMany(group => group).Select(command => command.Name)));
            View.ShowPalette = commands =>
            {
                Events.Palettes++;
                Events.PaletteNames.AddRange(commands.Select(command => command.Name));
            };
            if (ready)
            {
                View.SetState(new ReadyState());
            }
        }

        public CleanupModel Model { get; }

        public CleanupView View { get; }

        public Recorded Events { get; }

        public List<Screen> Screens { get; private set; } = [];

        /// <summary>Runs the tab in the application, with the steps after the focus is given to it, and returns the last screen.</summary>
        public Screen Run(int width, int height, params Action<IApplication>[] steps)
        {
            Action<IApplication>[] all = [app => View.SetFocus(), .. steps];
            Screens = CleanupHarness.Run(View, width, height, all);
            return Screens[^1];
        }

        private static CleanupModel DefaultModel()
        {
            var model = new CleanupModel(_ => "/");
            model.SetResult(CleanupFixtures.Scan([
                CleanupFixtures.Category(Go, "Go temp", false, ("/work/goBuildTemp/a", 10 * Megabyte), ("/work/goBuildTemp/b", 20 * Megabyte)),
                CleanupFixtures.Category(Vitest, "Vitest caches", false, ("/work/vitest/x", 2048)),
            ]));
            return model;
        }
    }

    /// <summary>The events and the palette and menu entries the tab raised.</summary>
    private sealed class Recorded
    {
        public List<string> Shown { get; } = [];
        public int Deletes { get; set; }
        public int Checks { get; set; }
        public int Configs { get; set; }
        public int ConfigLists { get; set; }
        public int Stops { get; set; }
        public int Palettes { get; set; }
        public List<string> PaletteNames { get; } = [];
        public List<string> Menus { get; } = [];
    }
}
