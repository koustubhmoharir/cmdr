using System.Text.RegularExpressions;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.Input;

namespace Termex.Tests;

/// <summary>The item menu, the folder menu, the palette's headings and the hints row of the browser, by the state it is in.</summary>
public sealed partial class BrowserViewTests
{
    // The names of a menu's commands, one entry per group, joined by " | ".
    private static List<string[]> CaptureMenus(Harness h)
    {
        var menus = new List<string[]>();
        h.Browser.ShowMenu = (_, groups) => menus.Add([.. groups.Select(group => string.Join(" | ", group.Select(command => command.Name)))]);
        return menus;
    }

    private static string[] Menu(Harness h, Key key)
    {
        List<string[]> menus = CaptureMenus(h);
        Press(h, key);
        return Assert.Single(menus);
    }

    private const string PlainNew = "New file… | New folder… | New scratchpad…";
    private const string PlainGo = "Go to folder… | Find by name | Find in files";
    private const string PinGo = "Go to folder… | Pin this folder | Find by name | Find in files";
    private const string PlainView = "Sort by… | File types… | Column formats… | Refresh";
    private const string SearchView = "File types… | Column formats… | Refresh";
    private const string Shell = "Open shell here | Run command…";

    [Fact]
    public void In_a_split_the_item_menu_copies_to_the_other_side_and_the_folder_menu_has_the_side_commands()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.zip")), Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F6);
            foreach (bool tick in WaitFor(() => h.Browser.Other is not null && !h.List.IsLoading && h.List.Current is not null, "The split")) yield return tick;
            Assert.Equal(["Open | Open with… | Preview", "Copy to other side | Move to other side | Rename… | Extract… | Delete", "Copy a.zip"], Menu(h, Key.F10));
            Assert.Equal([PlainNew, PlainGo, PlainView, "Close this side | New browser tab | Other side to this folder", Shell], Menu(h, Key.F10.WithShift));
        }
    }

    [Fact]
    public void The_temporary_browser_has_its_own_item_and_folder_menus()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body, width: 100, height: 24, prepare: h =>
        {
            h.Browser.IsTemporary = true;
            h.Browser.CopyTarget = new BrowserCopyTarget("src.zip", _ => true);
        });

        IEnumerable<bool> Body(Harness h)
        {
            yield return true;
            Assert.Equal(["Open | Open with… | Preview", "Copy into src.zip", "Copy a.txt"], Menu(h, Key.F10));
            Assert.Equal(["New file… | New scratchpad…", PlainGo, PlainView, "Move to tab", Shell], Menu(h, Key.F10.WithShift));
        }
    }

    [Fact]
    public void A_name_find_adds_its_item_commands_to_the_item_menu_and_folding_and_scopes_to_the_folder_menu()
    {
        Scenario(FindTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            GiveStore(h, NewStore());
            foreach (bool tick in FindX(h, rows: 10)) yield return tick;
            CursorTo(h, "docs");
            yield return true;
            Assert.Equal(["Open", "Copy… | Move… | Rename… | Delete", "Copy docs", "Pin | Show folder | Hide folder from the search"], Menu(h, Key.F10));
            string[] folder = Menu(h, Key.F10.WithShift);
            // In a find the folding is with the find commands, and the view, the split and the shell commands are one group.
            Assert.Equal([PlainNew, PinGo + " | Expand all | Collapse all", SearchView + " | Split | New browser tab | " + Shell], folder);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_longest_folder_menu_of_a_find_has_the_scopes_it_can_go_to(bool content)
    {
        Scenario(root =>
        {
            FindTree(root);

            // Files in src itself, so that it has a row of its own above Lib.
            foreach (string name in new[] { "x9.txt", "xa.txt", "xb.txt" }) Touch(System.IO.Path.Combine(root, "src", name));
            foreach (string file in Directory.GetFiles(root, "*.txt", SearchOption.AllDirectories)) File.WriteAllText(file, "x\n");
        }, Body, width: 80, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            // With a recent list the menu has its pin command too.
            GiveStore(h, NewStore());
            Press(h, Key.F6);
            foreach (bool tick in WaitFor(() => h.Browser.Other is not null && !h.List.IsLoading && h.List.Entries.Count > 0, "The split")) yield return tick;
            Press(h, content ? Key.F.WithAlt : Key.F.WithCtrl);
            Type(h, "x");
            if (content) Press(h, Key.Enter);
            foreach (bool tick in Settled(h)) yield return tick;
            Press(h, content ? Key.CursorDown : Key.Enter);
            yield return true;

            AssertFits(h, Key.F10.WithShift);
            foreach (string name in new[] { "src", "Lib" })
            {
                CursorTo(h, name);
                Press(h, Key.Enter);
                foreach (bool tick in WaitFor(() => System.IO.Path.GetFileName(h.List.SearchScope) == name, name)) yield return tick;
                foreach (bool tick in Settled(h)) yield return tick;
            }

            Press(h, Key.CursorLeft.WithAlt);
            foreach (bool tick in WaitFor(() => System.IO.Path.GetFileName(h.List.SearchScope) == "src", "Back")) yield return tick;
            foreach (bool tick in Settled(h)) yield return tick;

            // The longest case, with both scopes to go to and the other side's command: it still fits.
            AssertFits(h, Key.F10.WithShift);
            string[] folder = Menu(h, Key.F10.WithShift);
            Assert.Equal([PlainNew, PinGo + " | Expand all | Collapse all | Search the previous folder | Search the next folder",
                SearchView + " | Close this side | New browser tab | Other side to this folder | " + Shell], folder);

            // In a search Alt+Left and Alt+Right are the scopes, so the palette has no Back, Forward or Parent folder.
            string[] palette = [.. PaletteOf(h).Select(command => command.Name)];
            Assert.Contains("Search the previous folder", palette);
            Assert.DoesNotContain("Back", palette);
            Assert.DoesNotContain("Forward", palette);
            Assert.DoesNotContain("Parent folder", palette);
        }
    }

    private static IEnumerable<bool> Settled(Harness h) => WaitFor(() => h.List.IsSearching && !h.List.IsSearchRunning, "The search");

    [Fact]
    public void A_right_click_on_blank_space_opens_the_folder_menu_and_changes_no_cursor_or_mark()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.Space);
            Press(h, Key.CursorDown);
            yield return true;
            List<string[]> menus = CaptureMenus(h);
            System.Drawing.Rectangle list = h.List.FrameToScreen();
            h.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = new(list.X + 4, list.Y + 8) });
            yield return true;
            Assert.Equal(PlainNew, Assert.Single(menus)[0]);
            Assert.Equal("b.txt", h.List.Current?.Name);
            Assert.Equal(1, h.List.MarkedCount);

            // On a row it is the item menu, and the cursor goes there.
            menus.Clear();
            h.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = new(list.X + 4, list.Y + 1) });
            yield return true;
            Assert.StartsWith("Open", Assert.Single(menus)[0], StringComparison.Ordinal);
            Assert.Equal("a.txt", h.List.Current?.Name);
        }
    }

    [Theory]
    [InlineData("list")]
    [InlineData("location")]
    [InlineData("find")]
    [InlineData("content")]
    public void Shift_F10_opens_the_folder_menu_wherever_the_focus_is(string where)
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            if (where == "location") Press(h, Key.L.WithCtrl);
            if (where == "find") Press(h, Key.F.WithCtrl);
            if (where == "content") Press(h, Key.F.WithAlt);
            yield return true;
            Assert.Equal(PlainNew, Menu(h, Key.F10.WithShift)[0]);
        }
    }

    [Fact]
    public void A_preview_has_its_own_menu_on_F10_no_folder_menu_and_a_palette_with_headings()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.CursorRight);
            foreach (bool tick in WaitFor(() => h.Browser.Active.IsPreviewing, "The preview")) yield return tick;
            List<string[]> menus = CaptureMenus(h);
            Press(h, Key.F10.WithShift);
            Assert.Empty(menus);
            Press(h, Key.F10);
            Assert.Equal(["Open", "Find… | Go to line… | Find next | Find previous | Word wrap | Syntax language… | Show cursor", "Copy a.txt", "Close | Refresh"], Assert.Single(menus));

            IReadOnlyList<PaletteCommand> palette = PaletteOf(h);
            string Section(string section) => string.Join(" | ", palette.Where(command => command.Section == section).Select(command => command.Name));
            Assert.Equal("Open | Copy a.txt", Section("Item"));
            Assert.Equal("Go to folder… | Open shell here | Run command…", Section("Folder"));
            Assert.Equal("Find… | Go to line… | Find next | Find previous | Word wrap | Syntax language… | Show cursor | Close | Refresh | Split | New browser tab | Preview menu", Section("View"));
        }
    }

    [Fact]
    public void Column_formats_opens_a_menu_of_the_formats_that_opens_each_format_menu()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            var menus = new List<IReadOnlyList<PaletteCommand>>();
            h.Browser.ShowMenu = (_, groups) => menus.Add([.. groups.SelectMany(group => group)]);
            Press(h, Key.F10.WithShift);
            menus[^1].Single(command => command.Name == "Column formats…").Execute!();
            string[] formats = OperatingSystem.IsLinux() ? ["Size…", "Date…", "Mode…"] : ["Size…", "Date…"];
            Assert.Equal(formats, menus[^1].Select(command => command.Name));
            menus[^1][0].Execute!();
            Assert.Contains(menus[^1], command => command.Name.EndsWith("Automatic", StringComparison.Ordinal));
            yield return true;
        }
    }

    // The hints row with each gap of three columns or more, which is the one before the right part, shown as " || ".
    private static string Hinted(Harness h) => Regex.Replace(Row(h, h.App.Screen.Height - 1).TrimEnd(), " {3,}", " || ");

    private const string Menus = "F10 Item  ⇧F10 Folder  ^P Commands";
    private const string Tabs = Menus + "  Alt+T Tabs";

    public static TheoryData<int, bool, string[]> HintRows() => new()
    {
        {
            80, false, [
                "Alt+C Copy  Alt+M Move  ^R Rename  ^F Find || " + Menus,
                "Space Cursor  ^F Find  ^G Go to line || F10 Menu  ^P Commands  Alt+T Tabs",
                "Space Hide cursor  ^F Find  ^G Go to line || F10 Menu  ^P Commands  Alt+T Tabs",
                "^B Pin  Alt+0 Fold || " + Tabs,
                "Space Mark  ^B Pin  ^X Unlist  Alt+0 Fold || " + Menus,
                "Alt+C Case  Alt+W Word  Alt+R Regex  Alt+I Ignored || F10 Item  ^P Commands",
                "^D Hide  Alt+← → Scope  Alt+0 Fold || " + Menus,
            ]
        },
        {
            110, false, [
                "Alt+C Copy  Alt+M Move  ^R Rename  ^F Find  ^N New  Space Mark  " + Tabs,
                "Space Cursor  ^F Find  ^G Go to line  Alt+W Wrap || F10 Menu  ^P Commands  Alt+T Tabs",
                "Space Hide cursor  ^F Find  ^G Go to line  Alt+W Wrap  ^C Copy || F10 Menu  ^P Commands  Alt+T Tabs",
                "^B Pin  Alt+0 Fold || " + Tabs,
                "Space Mark  ^B Pin  ^X Unlist  Alt+0 Fold || " + Tabs,
                "Alt+C Case  Alt+W Word  Alt+R Regex  Alt+I Ignored || " + Tabs,
                "^D Hide  Alt+← → Scope  Alt+0 Fold || " + Tabs,
            ]
        },
        {
            80, true, [
                "F6 Editor  ^T Move to tab  ^F Find || " + Menus,
                "F6 Editor  ^T Move to tab  Space Cursor  ^F Find || F10 Menu  ^P Commands",
                "F6 Editor  ^T Move to tab  Space Hide cursor  ^F Find || F10 Menu  ^P Commands",
                "F6 Editor  ^T Move to tab  ^B Pin || " + Menus,
                "F6 Editor  ^T Move to tab  Space Mark || " + Menus,
                "F6 Editor  ^T Move to tab  Alt+C Case  Alt+W Word || F10 Item  ^P Commands",
                "F6 Editor  ^T Move to tab  ^D Hide || " + Menus,
            ]
        },
        {
            110, true, [
                "F6 Editor  ^T Move to tab  ^F Find  ^N New  Space Mark || " + Tabs,
                "F6 Editor  ^T Move to tab  Space Cursor  ^F Find  ^G Go to line  Alt+W Wrap  F10 Menu  ^P Commands  Alt+T Tabs",
                "F6 Editor  ^T Move to tab  Space Hide cursor  ^F Find  ^G Go to line || F10 Menu  ^P Commands  Alt+T Tabs",
                "F6 Editor  ^T Move to tab  ^B Pin  Alt+0 Fold || " + Tabs,
                "F6 Editor  ^T Move to tab  Space Mark  ^B Pin  ^X Unlist  Alt+0 Fold || " + Menus,
                "F6 Editor  ^T Move to tab  Alt+C Case  Alt+W Word  Alt+R Regex  Alt+I Ignored || F10 Item  ^P Commands",
                "F6 Editor  ^T Move to tab  ^D Hide  Alt+← → Scope  Alt+0 Fold || " + Tabs,
            ]
        },
    };

    // The listing, its preview without and with the cursor, the name find's field and list, and the content find's field and results.
    [Theory]
    [MemberData(nameof(HintRows))]
    public void The_hints_of_each_state_drop_by_priority(int width, bool temporary, string[] expected)
    {
        var rows = new List<string>();
        Scenario(root => File.WriteAllText(System.IO.Path.Combine(root, "a.txt"), "alpha\n"), Body, width: width,
            prepare: h => h.Browser.IsTemporary = temporary);
        Assert.Equal(expected, rows);

        IEnumerable<bool> Body(Harness h)
        {
            yield return true;
            rows.Add(Hinted(h));
            Press(h, Key.CursorRight);
            foreach (bool tick in WaitFor(() => h.Browser.Active.IsPreviewing, "The preview")) yield return tick;
            rows.Add(Hinted(h));
            Press(h, Key.Space);
            yield return true;
            rows.Add(Hinted(h));
            Press(h, Key.Esc);
            yield return true;
            Press(h, Key.Esc);
            yield return true;
            Press(h, Key.F.WithCtrl);
            yield return true;
            rows.Add(Hinted(h));
            Press(h, Key.CursorDown);
            yield return true;
            rows.Add(Hinted(h));
            Press(h, Key.Esc);
            yield return true;
            Press(h, Key.F.WithAlt);
            yield return true;
            rows.Add(Hinted(h));
            Type(h, "alpha");
            Press(h, Key.Enter);
            foreach (bool tick in Settled(h)) yield return tick;
            Press(h, Key.CursorDown);
            yield return true;
            rows.Add(Hinted(h));
        }
    }

    [Theory]
    [InlineData(80, "Alt+C Copy  Alt+M Move  ^R Rename  ^⇧L Servers (2) || F10 Item  ^P Commands")]
    [InlineData(110, "Alt+C Copy  Alt+M Move  ^R Rename  ^⇧L Servers (2)  ^F Find  F10 Item  ⇧F10 Folder  ^P Commands  Alt+T Tabs")]
    public void The_hint_of_running_servers_shows_on_a_narrow_row_too_and_goes_when_they_stop(int width, string expected)
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body, width: width);

        IEnumerable<bool> Body(Harness h)
        {
            yield return true;
            string before = Hinted(h);
            h.Browser.ShowServerCount(2);
            yield return true;
            Assert.Equal(expected, Regex.Replace(Hinted(h), "(?<=Find) \\|\\| ", "  "));
            h.Browser.ShowServerCount(0);
            yield return true;
            Assert.Equal(before, Hinted(h));
        }
    }

    [Fact]
    public void Clicks_on_the_menu_hints_open_the_menus_and_the_palette()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body, width: 120);

        IEnumerable<bool> Body(Harness h)
        {
            yield return true;
            List<string[]> menus = CaptureMenus(h);
            int palettes = 0;
            h.Browser.ShowPalette = _ => palettes++;
            int asked = 0;
            h.Browser.AskPath = (_, _, _, _, _) => asked++;
            void Click(string hint)
            {
                int row = h.App.Screen.Height - 1;
                int column = Row(h, row).IndexOf(hint, StringComparison.Ordinal);
                Assert.True(column >= 0, hint);
                h.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new(column + 1, row) });
            }

            Click("F10 Item");
            yield return true;
            Assert.StartsWith("Open", Assert.Single(menus)[0], StringComparison.Ordinal);
            menus.Clear();
            Click("⇧F10 Folder");
            yield return true;
            Assert.Equal(PlainNew, Assert.Single(menus)[0]);
            Click("^P Commands");
            yield return true;
            Assert.Equal(1, palettes);
            Click("^N New");
            yield return true;
            Assert.Equal(1, asked);
            Click("Space Mark");
            yield return true;
            Assert.Equal(1, h.List.MarkedCount);
        }
    }

    // Every menu fits a screen of 80 by 24: the dialog shows all its rows without scrolling.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_item_and_folder_menus_fit_in_80_by_24(bool split)
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.zip")), Body, width: 80, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            GiveStore(h, NewStore());
            if (split)
            {
                Press(h, Key.F6);
                foreach (bool tick in WaitFor(() => h.Browser.Other is not null && !h.List.IsLoading && h.List.Current is not null, "The split")) yield return tick;
            }

            yield return true;
            foreach (Key key in new[] { Key.F10, Key.F10.WithShift })
            {
                AssertFits(h, key);
                yield return true;
            }
        }
    }

    // The longest preview menu: with the cursor, of a link to a file that can be formatted.
    [Fact]
    public void The_preview_menu_fits_in_80_by_24()
    {
        Scenario(root =>
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(root, "a.json"), "[1]");
            System.IO.File.CreateSymbolicLink(System.IO.Path.Combine(root, "alias.json"), "a.json");
        }, Body, width: 80, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            for (int i = 0; i < 20 && h.List.Current?.Name != "alias.json"; i++) Press(h, Key.CursorDown);
            Assert.Equal("alias.json", h.List.Current?.Name);
            Press(h, Key.CursorRight);
            foreach (bool tick in WaitFor(() => h.Browser.Active.IsPreviewing, "The preview")) yield return tick;
            Press(h, Key.Space);
            yield return true;
            Assert.Equal("Formatted", h.Browser.Active.Preview.FormatCommandName);
            AssertFits(h, Key.F10);
        }
    }

    // Opens what the key shows, checks that every row of the menu is in view, and closes it.
    private static void AssertFits(Harness h, Key key)
    {
        bool checkedMenu = false;
        h.App.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (h.App.TopRunnableView is not CommandPaletteDialog dialog) return true;
            h.App.LayoutAndDraw();
            var list = dialog.SubViews.OfType<Terminal.Gui.Views.ListView>().Single();
            int rows = list.Source!.Count, shown = list.Viewport.Height;
            checkedMenu = true;
            h.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            Assert.True(rows <= shown, $"{key}: {rows} rows in {shown}");
            return false;
        });
        Press(h, key);
        Assert.True(checkedMenu, $"{key} showed no menu");
    }

    // Go to link target.

    private const string GoToTarget = "Go to link target";

    // docs with target.txt and a.txt, a link to the file, a link to docs, a broken link, a loop and a plain file.
    private static void SeedLinks(string root)
    {
        string docs = System.IO.Path.Combine(root, "docs");
        Directory.CreateDirectory(docs);
        Touch(System.IO.Path.Combine(docs, "a.txt"));
        Touch(System.IO.Path.Combine(docs, "target.txt"));
        Touch(System.IO.Path.Combine(root, "plain.txt"));
        File.CreateSymbolicLink(System.IO.Path.Combine(root, "alias.txt"), "docs/target.txt");
        Directory.CreateSymbolicLink(System.IO.Path.Combine(root, "shortcut"), "docs");
        File.CreateSymbolicLink(System.IO.Path.Combine(root, "broken.txt"), "docs/gone/away.txt");
        File.CreateSymbolicLink(System.IO.Path.Combine(root, "loop"), "loop");
    }

    private static void CursorOn(Harness h, string name)
    {
        Press(h, Key.Home);
        for (int i = 0; i < 100 && h.List.Current?.Name != name; i++) Press(h, Key.CursorDown);
        Assert.Equal(name, h.List.Current?.Name);
    }

    // The command of the item menu or the preview menu that F10 shows.
    private static PaletteCommand MenuCommand(Harness h, string name)
    {
        var commands = new List<PaletteCommand>();
        h.Browser.ShowMenu = (_, groups) => commands.AddRange(groups.SelectMany(group => group));
        Press(h, Key.F10);
        return commands.Single(command => command.Name == name);
    }

    private static string Physical(string path) => PhysicalPath.Resolve(path);

    private static IEnumerable<bool> Shows(Harness h, string folder, string cursor) =>
        WaitFor(() => !h.List.IsLoading && h.List.Folder == folder && h.List.Current?.Name == cursor, $"{cursor} in {folder}");

    [Fact]
    public void The_item_menu_and_the_palette_go_to_the_target_of_a_link_only()
    {
        if (OperatingSystem.IsWindows()) return;

        Scenario(SeedLinks, Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach ((string name, string open) in new[]
                     {
                         ("alias.txt", $"Open | Open with… | Preview | {GoToTarget}"),
                         ("shortcut", $"Open | {GoToTarget}"),
                         ("broken.txt", $"Open | Open with… | Preview | {GoToTarget}"),
                         ("plain.txt", "Open | Open with… | Preview"),
                         ("docs", "Open"),
                     })
            {
                CursorOn(h, name);
                Assert.Equal(open, Menu(h, Key.F10)[0]);
                Assert.Equal(open.Contains(GoToTarget), PaletteOf(h).Any(command => command.Name == GoToTarget));
            }

            yield return true;
        }
    }

    [Fact]
    public void Ctrl_Enter_gives_the_way_to_the_target_of_a_link_and_does_nothing_on_a_folder()
    {
        if (OperatingSystem.IsWindows()) return;

        Scenario(SeedLinks, Body);

        IEnumerable<bool> Body(Harness h)
        {
            CursorOn(h, "docs");
            Press(h, Key.Enter.WithCtrl);
            Assert.Empty(h.Host.OpenedWith);
            CursorOn(h, "plain.txt");
            Press(h, Key.Enter.WithCtrl);
            Assert.Null(h.Host.GoToTarget);
            CursorOn(h, "broken.txt");
            Press(h, Key.Enter.WithCtrl);
            Assert.NotNull(h.Host.GoToTarget);
            CursorOn(h, "shortcut");
            Press(h, Key.Enter.WithCtrl);
            Assert.Equal(System.IO.Path.Combine(h.Root, "shortcut"), h.Host.OpenedWith[^1].Path);

            h.Host.GoToTarget!();

            foreach (bool tick in Shows(h, Physical(h.Root), "docs")) yield return tick;
        }
    }

    [Fact]
    public void Going_to_the_target_shows_its_folder_with_the_cursor_on_it_and_Back_returns()
    {
        if (OperatingSystem.IsWindows()) return;

        Scenario(SeedLinks, Body);

        IEnumerable<bool> Body(Harness h)
        {
            string root = h.List.Folder;
            CursorOn(h, "alias.txt");

            MenuCommand(h, GoToTarget).Execute!();

            foreach (bool tick in Shows(h, System.IO.Path.Combine(Physical(root), "docs"), "target.txt")) yield return tick;
            Press(h, Key.CursorLeft.WithAlt);
            foreach (bool tick in Shows(h, root, "alias.txt")) yield return tick;
        }
    }

    [Fact]
    public void A_broken_link_goes_to_the_nearest_folder_and_a_loop_stays()
    {
        if (OperatingSystem.IsWindows()) return;

        Scenario(SeedLinks, Body);

        IEnumerable<bool> Body(Harness h)
        {
            string root = h.List.Folder;
            CursorOn(h, "loop");
            MenuCommand(h, GoToTarget).Execute!();
            Assert.Equal("loop is a broken link: its links form a loop.", h.Host.Info[^1]);
            Assert.Equal(root, h.List.Folder);

            CursorOn(h, "broken.txt");
            MenuCommand(h, GoToTarget).Execute!();

            string docs = System.IO.Path.Combine(Physical(root), "docs");
            Assert.Equal($"{System.IO.Path.Combine(docs, "gone", "away.txt")} does not exist.", h.Host.Info[^1]);
            foreach (bool tick in WaitFor(() => !h.List.IsLoading && h.List.Folder == docs, "The nearest folder")) yield return tick;
        }
    }

    [Fact]
    public void The_preview_of_a_link_goes_to_its_target_from_its_menu_and_palette()
    {
        if (OperatingSystem.IsWindows()) return;

        Scenario(SeedLinks, Body);

        IEnumerable<bool> Body(Harness h)
        {
            string root = h.List.Folder;
            CursorOn(h, "plain.txt");
            Press(h, Key.CursorRight);
            foreach (bool tick in WaitFor(() => h.Browser.Active.IsPreviewing, "The preview")) yield return tick;
            Assert.DoesNotContain(PaletteOf(h), command => command.Name == GoToTarget);
            Press(h, Key.Esc);
            CursorOn(h, "broken.txt");
            Press(h, Key.CursorRight);
            foreach (bool tick in WaitFor(() => h.Browser.Active.IsPreviewing, "The message")) yield return tick;
            Assert.Equal(["Open | " + GoToTarget, "Find… | Find next | Find previous | Show cursor", "Copy broken.txt", "Close | Refresh"], Menu(h, Key.F10));
            Press(h, Key.Esc);
            CursorOn(h, "alias.txt");
            Press(h, Key.CursorRight);
            foreach (bool tick in WaitFor(() => h.Browser.Active.IsPreviewing, "The preview")) yield return tick;
            Assert.Equal("Open | " + GoToTarget, Menu(h, Key.F10)[0]);
            PaletteCommand command = PaletteOf(h).Single(command => command.Name == GoToTarget);
            Assert.Equal("Item", command.Section);

            command.Execute!();

            Assert.False(h.Browser.Active.IsPreviewing);
            foreach (bool tick in Shows(h, System.IO.Path.Combine(Physical(root), "docs"), "target.txt")) yield return tick;
        }
    }

    [Fact]
    public void Going_to_the_target_from_a_name_find_ends_the_find()
    {
        if (OperatingSystem.IsWindows()) return;

        Scenario(SeedLinks, Body);

        IEnumerable<bool> Body(Harness h)
        {
            string root = h.List.Folder;
            Press(h, Key.F.WithCtrl);
            Type(h, "alias");
            foreach (bool tick in WaitFor(() => h.List.IsSearching && !h.List.IsSearchRunning && h.List.FoundEntries.Count > 0, "The result")) yield return tick;
            h.List.SetFocus();
            CursorOn(h, "alias.txt");

            MenuCommand(h, GoToTarget).Execute!();

            foreach (bool tick in Shows(h, System.IO.Path.Combine(Physical(root), "docs"), "target.txt")) yield return tick;
            Assert.False(h.List.IsSearching);
            Assert.False(h.Browser.Active.NameFindOpen);
        }
    }

    [Fact]
    public void Going_to_a_target_that_the_file_type_hides_clears_the_type()
    {
        if (OperatingSystem.IsWindows()) return;

        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "data.bin"));
            File.CreateSymbolicLink(System.IO.Path.Combine(root, "notes.md"), "data.bin");
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.Active.SetFileType(new FileTypeFilter("Markdown files", entry => entry.IsFolder || entry.Extension == ".md"));
            CursorOn(h, "notes.md");

            MenuCommand(h, GoToTarget).Execute!();

            foreach (bool tick in WaitFor(() => h.List.Current?.Name == "data.bin", "The target")) yield return tick;
            Assert.Null(h.Browser.Active.FileType);
        }
    }

    [Fact]
    public void A_temporary_browser_goes_to_the_target_of_a_link()
    {
        if (OperatingSystem.IsWindows()) return;

        Scenario(SeedLinks, Body, prepare: h => h.Browser.IsTemporary = true);

        IEnumerable<bool> Body(Harness h)
        {
            string root = h.List.Folder;
            CursorOn(h, "alias.txt");

            MenuCommand(h, GoToTarget).Execute!();

            foreach (bool tick in Shows(h, System.IO.Path.Combine(Physical(root), "docs"), "target.txt")) yield return tick;
        }
    }
}
