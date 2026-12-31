using System.Text.Json.Nodes;
using Cleanup.Core.Config;
using Cleanup.Tui;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Smgr.Tests;

// The configs of the cleanup tab: the menu of Ctrl+O, switching between configs, and the one the tab starts with.
public sealed partial class CleanupTabTests
{
    private const string NotSaved = "The list of configs could not be saved.";

    private static string At(string root, string name) => Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar));

    private static string Write(string root, string name, string? text = null)
    {
        string path = At(root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text ?? Minimal);
        return path;
    }

    // Writes the settings with a list of configs, which are names below the test's folder, and the last one.
    private static void Listed(string root, string? last, params string[] names)
    {
        var cleanup = new JsonObject { ["configs"] = new JsonArray(names.Select(name => (JsonNode?)JsonValue.Create(At(root, name))).ToArray()) };
        if (last != null) cleanup["last"] = At(root, last);
        Write(root, "settings/settings.json", new JsonObject { ["cleanup"] = cleanup }.ToJsonString());
    }

    // The same with the files of the names made.
    private static Action<string> Existing(string? last, params string[] names) => root =>
    {
        foreach (string name in names) Write(root, name);
        Listed(root, last, names);
    };

    private static SmgrSettings Saved(Context c) => SmgrSettings.Load(Path.Combine(c.Settings, "settings.json"));

    // Keeps the menus that are asked for, in place of showing them.
    private static List<IReadOnlyList<PaletteCommand>[]> Menus(Context c)
    {
        var menus = new List<IReadOnlyList<PaletteCommand>[]>();
        c.Window.ShowMenu = (_, groups) => menus.Add(groups);
        return menus;
    }

    private static string[] Names(IReadOnlyList<PaletteCommand>[] menu) => menu.SelectMany(group => group).Select(item => item.Name).ToArray();

    private static void Choose(IReadOnlyList<PaletteCommand>[] menu, string name) =>
        menu.SelectMany(group => group).Single(item => item.Name.TrimStart('●', ' ') == name).Execute!();

    // Ctrl+O, and the item of that name in the menu it opens.
    private static void Pick(Context c, List<IReadOnlyList<PaletteCommand>[]> menus, string name)
    {
        int count = menus.Count;
        c.Press(Key.O.WithCtrl);
        Assert.Equal(count + 1, menus.Count);
        Choose(menus[^1], name);
    }

    [Fact]
    public void The_menu_has_the_default_and_the_listed_configs_with_names_that_differ() =>
        Test(ContentSteps, arrange: root =>
        {
            Write(root, "one/dev/cleanup.json");
            Write(root, "two/dev/cleanup.json");
            Write(root, "other/cleanup.json");
            Listed(root, "two/dev/cleanup.json", "one/dev/cleanup.json", "two/dev/cleanup.json", "other/cleanup.json", "gone/cleanup.json");
        });

    private static IEnumerable<bool> ContentSteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        var menus = Menus(c);
        c.Press(Key.O.WithCtrl);
        var menu = Assert.Single(menus);
        Assert.Equal(3, menu.Length);
        Assert.Equal(["  Default", "  one/dev/cleanup.json", "● two/dev/cleanup.json", "  other/cleanup.json", "  gone/cleanup.json"],
            menu[0].Select(item => item.Name));
        Assert.Equal([false, false, false, false, true], menu[0].Select(item => item.Faint));
        Assert.Equal("Open config file…", Assert.Single(menu[1]).Name);
        Assert.Equal("Remove from list…", Assert.Single(menu[2]).Name);
        Assert.Equal("Clean up disk: two/dev/cleanup.json — smgr", c.Window.Title);

        CleanupSession loaded = c.Cleanup;
        Choose(menu, "gone/cleanup.json");
        Assert.Same(loaded, c.Cleanup);
        Assert.Equal($"{At(c.Root, "gone/cleanup.json")} does not exist.", loaded.Message);
        Assert.Equal(At(c.Root, "two/dev/cleanup.json"), Saved(c).LastCleanupConfig);

        // The loaded one does nothing.
        Choose(menu, "two/dev/cleanup.json");
        Assert.Same(loaded, c.Cleanup);
    }

    [Fact]
    public void Ctrl_O_shows_the_menu_under_the_tab_with_a_dot_and_a_faint_missing_row() =>
        Test(RealMenuSteps, arrange: root => Listed(root, null, "gone/cleanup.json"));

    private static IEnumerable<bool> RealMenuSteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        var rows = new List<string>();
        Terminal.Gui.Drawing.Color? missing = null, present = null;
        c.App.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (c.App.TopRunnableView is not CommandPaletteDialog) return true;
            rows.AddRange(Enumerable.Range(0, c.App.Screen.Height).Select(row => UiScenario.Row(c.App, row)));
            Terminal.Gui.Drawing.Color Foreground(string text)
            {
                int row = rows.FindIndex(1, line => line.Contains(text, StringComparison.Ordinal));
                return c.App.Driver!.Contents![row, rows[row].IndexOf(text, StringComparison.Ordinal)].Attribute!.Value.Foreground;
            }
            missing = Foreground("gone/cleanup.json");
            present = Foreground("Open config file…");
            c.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            return false;
        });
        c.Press(Key.O.WithCtrl);
        foreach (bool tick in UiScenario.Until(() => rows.Count > 0, "the menu")) yield return tick;

        Assert.Contains(rows, row => row.Contains("● Default", StringComparison.Ordinal));
        Assert.Contains(rows, row => row.Contains("Remove from list…", StringComparison.Ordinal));
        Assert.Equal(PickerColors.Directory, missing);
        Assert.NotEqual(PickerColors.Directory, present);
        // Under the tab row and the rule, past the menu's border.
        int top = rows.FindIndex(1, row => row.Contains("● Default", StringComparison.Ordinal));
        Assert.InRange(top, 1, 3);
        Assert.InRange(rows[top].IndexOf("● Default", StringComparison.Ordinal), rows[0].IndexOf("Clean up disk", StringComparison.Ordinal) - 4, rows[0].IndexOf("Clean up disk", StringComparison.Ordinal) + 4);
    }

    [Fact]
    public void Choosing_a_config_switches_to_it_in_the_same_place_and_checks_and_Default_goes_back() =>
        Test(SwitchSteps, arrange: Existing(null, "a/cleanup.json"));

    private static IEnumerable<bool> SwitchSteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        Assert.Equal("Clean up disk — smgr", c.Window.Title);
        CleanupSession first = c.Cleanup;
        var menus = Menus(c);

        Pick(c, menus, "a/cleanup.json");
        CleanupSession second = c.Cleanup;
        Assert.NotSame(first, second);
        Assert.Same(second, c.Window.Active);
        Assert.Same(second, c.Window.Sessions[2]);
        Assert.Equal(At(c.Root, "a/cleanup.json"), second.Path);
        Assert.Equal(At(c.Root, "a/cleanup.json"), Saved(c).LastCleanupConfig);
        Assert.Equal("Clean up disk: a/cleanup.json — smgr", c.Window.Title);
        Assert.Contains("Cleanup: a │", UiScenario.Row(c.App, 0), StringComparison.Ordinal);
        foreach (bool tick in UiScenario.Until(() => c.Checks == 2 && second.State is ReadyState, "the second check")) yield return tick;

        Pick(c, menus, "Default");
        Assert.Equal(c.Config, c.Cleanup.Path);
        Assert.Null(Saved(c).LastCleanupConfig);
        Assert.Equal([At(c.Root, "a/cleanup.json")], Saved(c).CleanupConfigs);
        Assert.Equal("Clean up disk — smgr", c.Window.Title);
        foreach (bool tick in UiScenario.Until(() => c.Checks == 3 && c.Cleanup.State is ReadyState, "the third check")) yield return tick;
    }

    [Fact]
    public void Open_config_file_adds_and_loads_a_good_file_and_a_default_chosen_so_is_not_added() =>
        Test(OpenSteps, config: Minimal, arrange: root => Write(root, "b/my.json"));

    private static IEnumerable<bool> OpenSteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        var menus = Menus(c);
        var folders = new List<string?>();
        string chosen = At(c.Root, "b/my.json");
        c.Window.AskConfigFile = (_, folder, done) =>
        {
            folders.Add(folder);
            done(chosen);
        };

        Pick(c, menus, "Open config file…");
        Assert.Equal(chosen, c.Cleanup.Path);
        Assert.Equal([chosen], Saved(c).CleanupConfigs);
        Assert.Equal(chosen, Saved(c).LastCleanupConfig);
        yield return true;

        chosen = c.Config;
        Pick(c, menus, "Open config file…");
        Assert.Equal(c.Config, c.Cleanup.Path);
        Assert.Null(Saved(c).LastCleanupConfig);
        Assert.Equal([At(c.Root, "b/my.json")], Saved(c).CleanupConfigs);
        Assert.Equal([c.Settings, At(c.Root, "b")], folders);
    }

    [Fact]
    public void Open_config_file_refuses_a_file_that_is_no_cleanup_config() =>
        Test(RefusedSteps, arrange: root => Write(root, "b/other.json", "{ }"));

    private static IEnumerable<bool> RefusedSteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        var menus = Menus(c);
        CleanupSession loaded = c.Cleanup;
        c.Window.AskConfigFile = (_, _, done) => done(At(c.Root, "b/other.json"));

        Pick(c, menus, "Open config file…");
        yield return true;

        Assert.Same(loaded, c.Cleanup);
        Assert.True(DialogScope.Of(loaded.View)!.HasOpenDialog);
        Assert.True(c.Shows("is not a cleanup config."));
        Assert.Empty(Saved(c).CleanupConfigs);
        DialogScope.Of(loaded.View)!.CancelAll();
    }

    [Fact]
    public void Open_config_file_cancelled_changes_nothing() => Test(CancelledOpenSteps);

    private static IEnumerable<bool> CancelledOpenSteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        var menus = Menus(c);
        CleanupSession loaded = c.Cleanup;

        Pick(c, menus, "Open config file…");
        yield return true;
        Assert.True(DialogScope.Of(loaded.View)!.HasOpenDialog);
        Assert.True(c.Shows("Cleanup configs"));
        c.Press(Key.Esc);
        foreach (bool tick in UiScenario.Until(() => !DialogScope.Of(loaded.View)!.HasOpenDialog, "the dialog to close")) yield return tick;

        Assert.Same(loaded, c.Cleanup);
        Assert.False(File.Exists(Path.Combine(c.Settings, "settings.json")));
    }

    [Fact]
    public void A_redraw_of_the_tab_keeps_the_file_picker_on_the_screen() => Test(PickerRedrawSteps, config: Minimal);

    private static IEnumerable<bool> PickerRedrawSteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        var menus = Menus(c);
        CleanupSession loaded = c.Cleanup;

        Pick(c, menus, "Open config file…");
        foreach (bool tick in UiScenario.Until(() => c.Shows("Open file") && c.Shows("Cancel"), "the picker")) yield return tick;

        c.Cleanup.Tab.SetNeedsDraw();
        c.App.LayoutAndDraw();

        var rows = Enumerable.Range(0, c.App.Screen.Height).Select(row => UiScenario.Row(c.App, row)).ToList();
        Assert.True(rows.Any(row => row.Contains("Open file", StringComparison.Ordinal)), string.Join("\n", rows));
        c.Press(Key.Esc);
        foreach (bool tick in UiScenario.Until(() => !DialogScope.Of(loaded.View)!.HasOpenDialog, "the picker to close")) yield return tick;
    }

    [Fact]
    public void Remove_from_list_keeps_the_file_and_the_loaded_config() =>
        Test(RemoveSteps, arrange: Existing("a/cleanup.json", "a/cleanup.json", "b/cleanup.json"));

    private static IEnumerable<bool> RemoveSteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        var menus = Menus(c);
        CleanupSession loaded = c.Cleanup;

        Pick(c, menus, "Remove from list…");
        Assert.Equal(["● a/cleanup.json", "  b/cleanup.json"], Names(menus[^1]));
        Choose(menus[^1], "b/cleanup.json");
        Assert.Equal([At(c.Root, "a/cleanup.json")], Saved(c).CleanupConfigs);
        Assert.Equal(At(c.Root, "a/cleanup.json"), Saved(c).LastCleanupConfig);

        Pick(c, menus, "Remove from list…");
        Choose(menus[^1], "a/cleanup.json");
        Assert.Empty(Saved(c).CleanupConfigs);
        Assert.Null(Saved(c).LastCleanupConfig);
        Assert.Same(loaded, c.Cleanup);
        Assert.Equal("Clean up disk: a/cleanup.json — smgr", c.Window.Title);
        Assert.True(File.Exists(At(c.Root, "a/cleanup.json")));
        Assert.True(File.Exists(At(c.Root, "b/cleanup.json")));

        c.Press(Key.O.WithCtrl);
        Assert.Equal(["  Default", "Open config file…"], Names(menus[^1]));
    }

    // The editor's Ctrl+O, with the choice made while the key is still being handled.
    private static int SwitchFromEditor(Context c, string name)
    {
        int shown = 0;
        c.Window.ShowMenu = (_, groups) =>
        {
            shown++;
            Choose(groups, name);
        };
        c.Press(Key.O.WithCtrl);
        return shown;
    }

    [Fact]
    public void Switching_with_unsaved_changes_and_Cancel_keeps_the_config_and_its_changes() =>
        Test(SwitchCancelSteps, config: Minimal, arrange: Existing(null, "a/cleanup.json"));

    private static IEnumerable<bool> SwitchCancelSteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        Dirty(c);
        CleanupSession loaded = c.Cleanup;
        c.Window.ClosePrompt = _ => 2;

        Assert.Equal(1, SwitchFromEditor(c, "a/cleanup.json"));
        yield return true;

        Assert.Same(loaded, c.Cleanup);
        Assert.Same(loaded, c.Window.Active);
        Assert.True(loaded.IsDirty);
        Assert.Null(Saved(c).LastCleanupConfig);
        Assert.Equal(Minimal, File.ReadAllText(c.Config));
        Assert.False(c.Window.StopRequested);
    }

    [Fact]
    public void Switching_with_unsaved_changes_and_Discard_switches_and_leaves_the_file() =>
        Test(c => SwitchUnsavedSteps(c, decision: 1), config: Minimal, arrange: Existing(null, "a/cleanup.json"));

    [Fact]
    public void Switching_with_unsaved_changes_and_Save_saves_and_switches() =>
        Test(c => SwitchUnsavedSteps(c, decision: 0), config: Minimal, arrange: Existing(null, "a/cleanup.json"));

    private static IEnumerable<bool> SwitchUnsavedSteps(Context c, int decision)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        Dirty(c);
        CleanupSession loaded = c.Cleanup;
        c.Window.ClosePrompt = _ => decision;

        Assert.Equal(1, SwitchFromEditor(c, "a/cleanup.json"));
        foreach (bool tick in UiScenario.Until(() => c.Cleanup != loaded && c.Cleanup.State is ReadyState && c.Checks >= 2, "the switch"))
            yield return tick;

        Assert.Equal(At(c.Root, "a/cleanup.json"), c.Cleanup.Path);
        Assert.Null(c.Cleanup.Editor.Session);
        Assert.Equal(decision == 1, File.ReadAllText(c.Config) == Minimal);
        Assert.Equal(Minimal, File.ReadAllText(At(c.Root, "a/cleanup.json")));
    }

    [Fact]
    public void Ctrl_O_in_the_editor_opens_the_menu_once() => Test(EditorMenuSteps, config: Minimal);

    private static IEnumerable<bool> EditorMenuSteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        var menus = Menus(c);
        c.Cleanup.Tab.HandleKey(Key.F4);
        yield return true;
        Assert.NotNull(c.Cleanup.Editor.Session);

        c.Press(Key.O.WithCtrl);
        yield return true;

        Assert.Equal(["● Default", "Open config file…"], Names(Assert.Single(menus)));
    }

    [Fact]
    public void The_editor_palette_names_the_configs_and_copies_the_path_of_the_config() => Test(CopySteps, config: Minimal);

    private static IEnumerable<bool> CopySteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        // Tall enough for every command of the palette.
        c.App.Driver!.SetScreenSize(108, 60);
        var menus = Menus(c);
        var written = new List<string>();
        c.Window.WriteRaw = written.Add;
        c.Cleanup.Tab.HandleKey(Key.F4);
        yield return true;

        var rows = new List<string>();
        c.App.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (c.App.TopRunnableView is not CommandPaletteDialog) return true;
            rows.AddRange(Enumerable.Range(0, c.App.Screen.Height).Select(row => UiScenario.Row(c.App, row)));
            foreach (char letter in "Copy file path") c.App.Keyboard.RaiseKeyDownEvent(new Key(letter));
            c.App.Keyboard.RaiseKeyDownEvent(Key.Enter);
            return false;
        });
        c.Press(Key.P.WithCtrl);
        foreach (bool tick in UiScenario.Until(() => menus.Count > 0, "the file path menu")) yield return tick;

        Assert.Contains(rows, row => row.Contains("Cleanup configs…", StringComparison.Ordinal));
        Assert.DoesNotContain(rows, row => row.Contains("Browse files", StringComparison.Ordinal));
        Choose(menus[0], "Copy full path");
        yield return true;
        Assert.Equal(Osc52.Build(c.Config), Assert.Single(written));
        Assert.True(c.Shows($"Copied {c.Config}"));
        c.Press(Key.CursorDown);
        yield return true;
        Assert.False(c.Shows($"Copied {c.Config}"));
    }

    [Fact]
    public void Switching_while_a_deletion_runs_asks_and_Cancel_keeps_it_and_Stop_switches() =>
        Test(SwitchDeletionSteps, arrange: Existing(null, "a/cleanup.json"));

    private static IEnumerable<bool> SwitchDeletionSteps(Context c)
    {
        Folder(c, "go-build1");
        foreach (bool tick in Checked(c)) yield return tick;
        CleanupSession loaded = c.Cleanup;
        loaded.Ask = (owner, title, message, choices, chosen) => chosen(0);
        loaded.Tab.HandleKey(Key.Delete);
        Assert.True(loaded.IsDeleting);
        var menus = Menus(c);
        var asked = new List<string[]>();
        loaded.AskNow = (title, message, choices) =>
        {
            asked.Add(choices);
            return 1;
        };

        Pick(c, menus, "a/cleanup.json");
        Assert.Same(loaded, c.Cleanup);
        Assert.Equal(["_Stop and switch", "_Cancel"], Assert.Single(asked));

        // The deletion has not been seen to end, as nothing has run since.
        loaded.AskNow = (title, message, choices) => 0;
        Pick(c, menus, "a/cleanup.json");
        Assert.NotSame(loaded, c.Cleanup);
        Assert.False(loaded.IsDeleting);
        Assert.False(c.Window.StopRequested);
    }

    [Fact]
    public void The_tab_starts_with_the_last_config() => Test(LastSteps, arrange: Existing("a/cleanup.json", "a/cleanup.json"));

    private static IEnumerable<bool> LastSteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        Assert.Equal(At(c.Root, "a/cleanup.json"), c.Cleanup.Path);
        Assert.Null(c.Cleanup.Message);
    }

    [Fact]
    public void A_missing_last_config_gives_the_default_and_stays_the_last_one() =>
        Test(MissingLastSteps, arrange: root => Listed(root, "gone/cleanup.json", "gone/cleanup.json"));

    private static IEnumerable<bool> MissingLastSteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        Assert.Equal(c.Config, c.Cleanup.Path);
        string message = $"{At(c.Root, "gone/cleanup.json")} does not exist. Using the default config.";
        Assert.Equal(message, c.Cleanup.Message);
        Assert.True(c.Shows("does not exist. Using the default config."));
        Assert.Equal(At(c.Root, "gone/cleanup.json"), Saved(c).LastCleanupConfig);
    }

    [Fact]
    public void A_last_config_that_does_not_load_is_opened() =>
        Test(BrokenLastSteps, arrange: root =>
        {
            Write(root, "a/cleanup.json", "{ ");
            Listed(root, "a/cleanup.json", "a/cleanup.json");
        });

    private static IEnumerable<bool> BrokenLastSteps(Context c)
    {
        c.Window.OpenCleanup();
        foreach (bool tick in UiScenario.Until(() => c.Cleanup.State is MessageState, "the load error")) yield return tick;
        Assert.Equal(At(c.Root, "a/cleanup.json"), c.Cleanup.Path);
    }

    [Fact]
    public void A_config_on_the_command_line_is_listed_and_becomes_the_last() =>
        Test(ArgumentSteps, arrange: Existing("a/cleanup.json", "a/cleanup.json"));

    private static IEnumerable<bool> ArgumentSteps(Context c)
    {
        string named = Write(c.Root, "b/cleanup.json");
        c.Window.Open(FixedTab.Cleanup, named);
        yield return true;
        Assert.Equal(named, c.Cleanup.Path);
        Assert.Equal([At(c.Root, "a/cleanup.json"), named], Saved(c).CleanupConfigs);
        Assert.Equal(named, Saved(c).LastCleanupConfig);
    }

    [Fact]
    public void The_default_config_on_the_command_line_is_not_listed_and_is_the_last() =>
        Test(DefaultArgumentSteps, config: Minimal, arrange: Existing("a/cleanup.json", "a/cleanup.json"));

    private static IEnumerable<bool> DefaultArgumentSteps(Context c)
    {
        c.Window.Open(FixedTab.Cleanup, c.Config);
        yield return true;
        Assert.Equal(c.Config, c.Cleanup.Path);
        Assert.Equal([At(c.Root, "a/cleanup.json")], Saved(c).CleanupConfigs);
        Assert.Null(Saved(c).LastCleanupConfig);
    }

    [Fact]
    public void A_config_is_switched_to_and_listed_for_the_session_when_the_settings_cannot_be_written() =>
        Test(UnwritableSteps, arrange: root =>
        {
            Write(root, "settings/settings.json", "[1]");
            Write(root, "a/cleanup.json");
        });

    private static IEnumerable<bool> UnwritableSteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        var menus = Menus(c);
        c.Window.AskConfigFile = (_, _, done) => done(At(c.Root, "a/cleanup.json"));

        Pick(c, menus, "Open config file…");
        Assert.Equal(At(c.Root, "a/cleanup.json"), c.Cleanup.Path);
        Assert.Equal(NotSaved, c.Cleanup.Message);
        Assert.True(c.Shows(NotSaved));
        c.Press(Key.O.WithCtrl);
        Assert.Contains("● a/cleanup.json", Names(menus[^1]));
        Assert.Equal("[1]", File.ReadAllText(Path.Combine(c.Settings, "settings.json")));
    }
}
