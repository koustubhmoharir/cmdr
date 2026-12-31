using System.Formats.Tar;
using System.Text.RegularExpressions;
using Shared.Tui;
using Terminal.Gui.Input;

using static Termex.Tests.ArchiveTabTests;

namespace Termex.Tests;

/// <summary>The menus, the palette's headings and the hints row of the archive tab.</summary>
public sealed class ArchiveMenuTests
{
    [Fact]
    public void The_archive_tab_splits_its_commands_between_the_item_menu_and_the_folder_menu()
    {
        Run(MakeSource, Steps, height: 24, width: 80);

        static IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            var menus = new List<string[]>();
            c.View.ShowMenu = (_, groups) => menus.Add([.. groups.Select(group => string.Join(" | ", group.Select(command => command.Name)))]);
            foreach (bool tick in MoveTo(c.View.List!, "top.txt")) yield return tick;

            Press(c, Key.F10);
            Assert.Equal(["Open read-only | Preview", "Copy out… | Delete"], menus[^1]);
            Press(c, Key.F10.WithShift);
            Assert.Equal(["Extract…", "Find | Sort by… | Column formats… | Refresh", "Left-out entries… (1)"], menus[^1]);

            // A right click on blank space is the folder menu, and leaves the cursor where it is.
            System.Drawing.Rectangle list = c.View.List!.FrameToScreen();
            c.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = new(list.X + 4, list.Bottom - 2) });
            yield return true;
            Assert.Equal("Extract…", menus[^1][0]);
            Assert.Equal("top.txt", c.View.List.Current?.Name);

            IReadOnlyList<PaletteCommand> palette = c.View.PaletteCommands();
            string Section(string section) => string.Join(" | ", palette.Where(command => command.Section == section).Select(command => command.Name));
            Assert.Equal("Open read-only | Preview | Copy out… | Delete | Mark | Item menu", Section("Item"));
            Assert.Equal("Extract… | Parent folder | Back | Mark all | Folder menu", Section("Folder"));
            Assert.Equal(palette.Count, palette.Count(command => command.Section is "Item" or "Folder" or "View"));
            Assert.StartsWith("Find | Sort by… | Size format… | Date format… | Mode format… | Refresh", Section("View"), StringComparison.Ordinal);

            // With a change there is something to undo and to save.
            Press(c, Key.Delete);
            yield return true;
            Press(c, Key.F10.WithShift);
            Assert.Equal("Extract… | Undo | Save", menus[^1][0]);

            // A preview has its own menu, and no folder menu.
            foreach (bool tick in MoveTo(c.View.List, "top.txt")) yield return tick;
            c.View.List.PreviewCurrent();
            foreach (bool tick in UiScenario.Until(() => c.View.IsPreviewing, "The preview")) yield return tick;
            int shown = menus.Count;
            Press(c, Key.F10.WithShift);
            Assert.Equal(shown, menus.Count);
            Press(c, Key.F10);
            Assert.Equal(["Open", "Find… | Go to line… | Find next | Find previous | Word wrap | Syntax language… | Show cursor", "Close | Refresh"], menus[^1]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_right_click_in_the_preview_opens_the_preview_menu_at_the_pointer(bool cursor)
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in MoveTo(c.View.List!, "top.txt")) yield return tick;
            c.View.List!.PreviewCurrent();
            foreach (bool tick in UiScenario.Until(() => c.View.IsPreviewing, "The preview")) yield return tick;
            if (cursor)
            {
                Press(c, Key.Space);
                Press(c, Key.CursorRight.WithShift);
                Assert.Equal("t", c.View.Preview.Area.SelectedText);
            }

            var menus = new List<(System.Drawing.Point Point, string[] Names)>();
            c.View.ShowMenu = (point, groups) => menus.Add((point, [.. groups.SelectMany(group => group).Select(command => command.Name)]));
            c.App.LayoutAndDraw();
            System.Drawing.Rectangle area = c.View.Preview.Area.FrameToScreen();
            var pointer = new System.Drawing.Point(area.X + 2, area.Y);
            foreach (MouseFlags flags in new[] { MouseFlags.RightButtonPressed, MouseFlags.RightButtonReleased, MouseFlags.RightButtonClicked })
            {
                c.App.Mouse.RaiseMouseEvent(new Mouse { Flags = flags, ScreenPosition = pointer });
            }

            yield return true;
            var menu = Assert.Single(menus);
            Assert.Equal(pointer, menu.Point);
            Assert.Equal("Open", menu.Names[0]);
            Assert.Equal(cursor, menu.Names.Contains("Copy"));
            Assert.Null(c.App.Popovers!.GetActivePopover());
            Assert.Equal(cursor, c.View.Preview.Area.HasSelection);
        }
    }

    [Fact]
    public void Open_in_the_archive_tab_does_what_Enter_does_in_a_search_and_on_a_link()
    {
        Run(
            root =>
            {
                MakeSource(root);
                using var tar = new TarWriter(File.Create(Path.Combine(root, "links.tar")));
                tar.WriteEntry(new PaxTarEntry(TarEntryType.SymbolicLink, "link") { LinkName = "gone.txt" });
            },
            Steps);

        static IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in Both(c, Find: "a.txt", row: "a.txt", expected: "open docs/a.txt")) yield return tick;
            foreach (bool tick in Both(c, Find: "deep", row: "deep", expected: "deep]")) yield return tick;

            c.ArchiveName = "links.tar";
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in Both(c, Find: null, row: "link", expected: "link is a link to gone.txt")) yield return tick;
        }

        // Enter on the row and then Open of the item menu, from the same state, open the same file, say the same thing and narrow the same way.
        static IEnumerable<bool> Both(Context c, string? Find, string row, string expected)
        {
            // The tab that an earlier open made may be shown.
            Assert.True(c.Workspace.Open(c.Archive));
            var seen = new List<string>();
            ArchiveView view = c.View;
            var list = view.List!;
            Action<string> opened = entry => seen.Add($"open {entry}");
            Action<string> notice = text => seen.Add(text);
            view.TextRequested += opened;
            view.Notice += notice;
            IReadOnlyList<PaletteCommand> menu = [];
            view.ShowMenu = (_, groups) => menu = [.. groups.SelectMany(group => group)];
            var results = new List<string>();
            foreach (bool enter in new[] { true, false })
            {
                // Only the view's events are recorded, so the tab that the workspace opens does not take the focus from the list.
                Assert.True(c.Workspace.Open(c.Archive));
                list.SetFocus();
                if (Find is not null)
                {
                    view.ShowFind();
                    foreach (char letter in Find) c.App.Keyboard.RaiseKeyDownEvent((Key)letter);
                    foreach (bool tick in UiScenario.Until(() => list.IsSearching && !list.IsSearchRunning, "The search")) yield return tick;
                    list.SetFocus();
                }

                foreach (bool tick in MoveTo(list, row)) yield return tick;
                seen.Clear();
                if (enter) Press(c, Key.Enter);
                else
                {
                    Press(c, Key.F10);
                    menu.Single(command => command.Name.StartsWith("Open", StringComparison.Ordinal)).Execute!();
                }

                yield return true;
                results.Add($"{string.Join(";", seen)} [{list.SearchScope}]");
                if (Find is not null) view.CloseFind(focusList: true);
            }

            view.TextRequested -= opened;
            view.Notice -= notice;
            Assert.Contains(expected, results[0]);
            Assert.Equal(results[0], results[1]);
        }
    }

    // The hints row with each gap of three columns or more, which is the one before the right part, shown as " || ".
    private static string Hinted(Context c) => Regex.Replace(UiScenario.Row(c.App, c.View.Hints.FrameToScreen().Y).TrimEnd(), " {3,}", " || ");

    [Theory]
    [InlineData(80, "Alt+C Copy out  Alt+X Extract  ^F Find || F10 Item  ⇧F10 Folder  ^P Commands",
        "Space Cursor  ^F Find  ^G Go to line || F10 Menu  ^P Commands  Alt+T Tabs")]
    [InlineData(110, "Alt+C Copy out  Alt+X Extract  ^F Find  Alt+S Sort || F10 Item  ⇧F10 Folder  ^P Commands  Alt+T Tabs",
        "Space Cursor  ^F Find  ^G Go to line  Alt+W Wrap || F10 Menu  ^P Commands  Alt+T Tabs")]
    public void The_archive_hints_and_those_of_its_preview_drop_by_priority(int width, string listing, string preview)
    {
        var rows = new List<string>();
        Run(MakeSource, Steps, width: width);
        Assert.Equal([listing, preview], rows);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in MoveTo(c.View.List!, "top.txt")) yield return tick;
            yield return true;
            rows.Add(Hinted(c));
            Press(c, Key.CursorRight);
            foreach (bool tick in UiScenario.Until(() => c.View.IsPreviewing, "The preview")) yield return tick;
            yield return true;
            rows.Add(Hinted(c));
        }
    }

    [Fact]
    public void The_archive_menus_fit_in_80_by_24()
    {
        Run(MakeSource, Steps, width: 80, height: 24);

        static IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in MoveTo(c.View.List!, "top.txt")) yield return tick;
            Press(c, Key.Delete);
            yield return true;
            foreach (Key key in new[] { Key.F10, Key.F10.WithShift })
            {
                bool checkedMenu = false;
                c.App.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
                {
                    if (c.App.TopRunnableView is not CommandPaletteDialog dialog) return true;
                    c.App.LayoutAndDraw();
                    var list = dialog.SubViews.OfType<Terminal.Gui.Views.ListView>().Single();
                    int count = list.Source!.Count, visible = list.Viewport.Height;
                    checkedMenu = true;
                    c.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
                    Assert.True(count <= visible, $"{key}: {count} rows in {visible}");
                    return false;
                });
                Press(c, key);
                Assert.True(checkedMenu, $"{key} showed no menu");
                yield return true;
            }
        }
    }
}
