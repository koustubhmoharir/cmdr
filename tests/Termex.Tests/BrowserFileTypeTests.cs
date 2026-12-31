using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.Input;

namespace Termex.Tests;

/// <summary>The File types menu of the browser: its rows and counts, the choices, its key, the click on the status and the session.</summary>
public sealed partial class BrowserViewTests
{
    private sealed record FileTypeMenu(System.Drawing.Rectangle Anchor, IReadOnlyList<PaletteCommand>[] Groups)
    {
        public IEnumerable<PaletteCommand> All => Groups.SelectMany(group => group);

        // The rows of a group as "name|count", with the dot or the blank of the choice.
        public string[] Rows(int group) => [.. Groups[group].Select(command => command.KeyText.Length > 0 ? $"{command.Name}|{command.KeyText}" : command.Name)];

        public void Choose(string name) => All.Single(command => command.Name[2..] == name).Execute!();
    }

    // Catches the menus the browser shows.
    private static List<FileTypeMenu> CatchFileTypes(Harness h)
    {
        var menus = new List<FileTypeMenu>();
        h.Browser.ShowMenu = (anchor, groups) => menus.Add(new(anchor, groups));
        return menus;
    }

    private static FileTypeMenu OpenFileTypes(Harness h)
    {
        List<FileTypeMenu> menus = CatchFileTypes(h);
        Press(h, Key.E.WithAlt);
        return Assert.Single(menus);
    }

    // Answers Other… with the text, and returns the text the field started with.
    private static string TypeExtensions(Harness h, string? answer)
    {
        string? initial = null;
        h.Browser.AskName = (_, text, done) =>
        {
            initial = text;
            done(answer);
        };
        OpenFileTypes(h).Choose("Other…");
        return initial ?? throw new InvalidOperationException("Nothing was asked.");
    }

    private static void SeedTypes(string root)
    {
        foreach (string name in new[] { "a.cs", "b.CS", "c.cs", "d.md", "e.md", "f.txt", "Makefile", ".gitignore" }) Touch(System.IO.Path.Combine(root, name));
        Directory.CreateDirectory(System.IO.Path.Combine(root, "sub.zip"));
        Touch(System.IO.Path.Combine(root, "sub.zip", "x.txt"));
    }

    private static void Click(Harness h, System.Drawing.Point point) =>
        h.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = point });

    [Fact]
    public void The_file_types_menu_has_every_group_the_extensions_of_the_folder_and_other_with_counts_that_ignore_the_filter()
    {
        Scenario(SeedTypes, Body, width: 80, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            FileTypeMenu menu = OpenFileTypes(h);
            string[] groups =
            [
                "● All files", "  Scripts and programs", "  Source code|3", "  Projects", "  Text|3", "  Office and PDF", "  Data and configuration",
                "  Images, audio and video", "  Archives", "  Logs and build output",
            ];
            Assert.Equal(groups, menu.Rows(0));
            Assert.Equal(["  .cs|3", "  .md|2", "  .txt|1"], menu.Rows(1));
            Assert.Equal(["  Other…"], menu.Rows(2));
            Assert.Equal(h.Browser.StatusLabel.FrameToScreen(), menu.Anchor);

            menu.Choose("Source code");
            yield return true;
            Assert.Equal(["sub.zip", "a.cs", "b.CS", "c.cs"], Names(h.List));
            Assert.Equal("4 items, Source code", h.Browser.StatusLabel.Text);

            menu = OpenFileTypes(h);
            Assert.Equal("● Source code|3", menu.Rows(0)[2]);
            Assert.Equal("  Text|3", menu.Rows(0)[4]);
            Assert.Equal(["  .cs|3", "  .md|2", "  .txt|1"], menu.Rows(1));

            menu.Choose(".md");
            yield return true;
            Assert.Equal(["sub.zip", "d.md", "e.md"], Names(h.List));
            Assert.Equal("3 items, .md", h.Browser.StatusLabel.Text);
            Assert.Equal(["  .cs|3", "● .md|2", "  .txt|1"], OpenFileTypes(h).Rows(1));

            OpenFileTypes(h).Choose("All files");
            yield return true;
            Assert.Null(h.Browser.Active.FileType);
            Assert.Equal(9, h.List.Entries.Count);
        }
    }

    [Fact]
    public void An_extension_filter_stays_in_another_folder_and_is_listed_first_there()
    {
        Scenario(SeedTypes, Body);

        IEnumerable<bool> Body(Harness h)
        {
            OpenFileTypes(h).Choose(".cs");
            h.List.Open(System.IO.Path.Combine(h.Root, "sub.zip"));
            foreach (bool tick in WaitFor(() => !h.List.IsLoading && System.IO.Path.GetFileName(h.List.Folder) == "sub.zip", "The folder")) yield return tick;

            Assert.Empty(h.List.Entries);
            Assert.Equal(["● .cs", "  .txt|1"], OpenFileTypes(h).Rows(1));
        }
    }

    [Fact]
    public void Other_takes_typed_extensions_starting_from_the_current_ones_and_refuses_what_is_none()
    {
        Scenario(SeedTypes, Body);

        IEnumerable<bool> Body(Harness h)
        {
            Assert.Equal(string.Empty, TypeExtensions(h, "*.md, TXT"));
            yield return true;
            Assert.Equal(["sub.zip", "d.md", "e.md", "f.txt"], Names(h.List));
            Assert.Equal("4 items, .md, .txt", h.Browser.StatusLabel.Text);
            Assert.Equal("● .md, .txt|3", OpenFileTypes(h).Rows(1)[0]);

            foreach (string? nothing in new[] { null, "  " }) Assert.Equal(".md, .txt", TypeExtensions(h, nothing));
            Assert.Empty(h.Host.Errors);
            TypeExtensions(h, "cs a/b");
            Assert.Equal("Not a list of extensions: cs a/b", Assert.Single(h.Host.Errors));
            Assert.Equal(".md, .txt", h.Browser.Active.FileType!.Name);

            // A group is no list of extensions, so there is nothing to start from.
            OpenFileTypes(h).Choose("Text");
            Assert.Equal(string.Empty, TypeExtensions(h, null));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Alt_E_opens_the_file_types_from_the_location_and_a_find_which_counts_the_folder(bool content)
    {
        Scenario(SeedTypes, Body, width: 80, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.L.WithCtrl);
            OpenFileTypes(h);
            Press(h, content ? Key.F.WithAlt : Key.F.WithCtrl);
            Type(h, "x");
            if (content) Press(h, Key.Enter);
            foreach (bool tick in Settled(h)) yield return tick;
            yield return true;

            // From the find's field and from its results: the counts are the folder's, not the results'.
            foreach (bool fromList in new[] { false, true })
            {
                if (fromList) h.List.SetFocus();
                FileTypeMenu menu = OpenFileTypes(h);
                Assert.Equal(["  .cs|3", "  .md|2", "  .txt|1"], menu.Rows(1));
                Assert.Equal(h.Browser.Active.StatusBounds, menu.Anchor);
                if (!content) Assert.Equal(h.Browser.Active.PreviewHeaderView.StatusBounds, menu.Anchor);
            }
        }
    }

    [Fact]
    public void A_temporary_browser_has_the_key_too_and_the_menus_name_it()
    {
        Scenario(SeedTypes, Body, prepare: h => h.Browser.IsTemporary = true);

        IEnumerable<bool> Body(Harness h)
        {
            yield return true;
            OpenFileTypes(h);
            Assert.Equal("Alt+E", PaletteOf(h).Single(command => command.Name == "File types…").KeyText);
            List<FileTypeMenu> menus = CatchFileTypes(h);
            Press(h, Key.F10.WithShift);
            Assert.Equal("Alt+E", Assert.Single(menus).All.Single(command => command.Name == "File types…").KeyText);
        }
    }

    [Fact]
    public void A_click_on_the_status_opens_the_file_types_under_it()
    {
        Scenario(SeedTypes, Body, width: 80, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            yield return true;
            List<FileTypeMenu> menus = CatchFileTypes(h);
            System.Drawing.Rectangle status = h.Browser.StatusLabel.FrameToScreen();
            Click(h, status.Location);
            yield return true;
            Assert.Equal(status, Assert.Single(menus).Anchor);

            // In a name find the status is the header's: a click on the path beside it does nothing.
            Press(h, Key.F.WithCtrl);
            Type(h, "cs");
            foreach (bool tick in Settled(h)) yield return tick;
            yield return true;
            menus.Clear();
            status = h.Browser.Active.PreviewHeaderView.StatusBounds;
            Click(h, new System.Drawing.Point(status.Left - 1, status.Top));
            Click(h, new System.Drawing.Point(0, status.Top));
            yield return true;
            Assert.Empty(menus);
            Assert.EndsWith(Row(h, status.Top)[status.Left..status.Right], Row(h, status.Top).TrimEnd());
            Click(h, status.Location);
            yield return true;
            Assert.Equal(status, Assert.Single(menus).Anchor);
        }
    }

    [Fact]
    public void A_click_on_the_status_of_the_other_side_makes_it_active_and_filters_it()
    {
        Scenario(SeedTypes, Body, width: 120, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F6);
            foreach (bool tick in WaitFor(() => h.Browser.Other is not null && !h.List.IsLoading && h.List.Entries.Count > 0, "The split")) yield return tick;
            yield return true;
            BrowserPane other = h.Browser.Other!, first = h.Browser.Active;
            List<FileTypeMenu> menus = CatchFileTypes(h);
            Click(h, other.StatusLabel.FrameToScreen().Location);
            yield return true;

            Assert.Same(other, h.Browser.Active);
            Assert.True(other.List.HasFocus);
            Assert.Single(menus).Choose(".md");
            Assert.Equal(".md", other.FileType!.Name);
            Assert.Null(first.FileType);
        }
    }

    [Fact]
    public void A_preview_has_no_file_types_and_neither_has_a_click_while_it_is_read()
    {
        using var gate = new ManualResetEventSlim(false);
        Scenario(SeedTypes, Body, width: 80, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            var preview = h.Browser.Active.Preview;
            preview.Read = (path, token) =>
            {
                gate.Wait();
                return PreviewText.ReadFile(path, token);
            };
            CursorTo(h, "a.cs");
            Press(h, Key.CursorRight);
            Assert.True(preview.IsPending);
            yield return true;
            List<FileTypeMenu> menus = CatchFileTypes(h);
            Click(h, h.Browser.StatusLabel.FrameToScreen().Location);
            yield return true;
            Assert.Empty(menus);

            gate.Set();
            foreach (bool tick in WaitFor(() => preview.IsShown, "The preview")) yield return tick;
            yield return true;
            Click(h, h.Browser.Active.PreviewHeaderView.StatusBounds.Location);
            Press(h, Key.E.WithAlt);
            yield return true;
            Assert.Empty(menus);
        }
    }

    [Theory]
    [InlineData(24, false)]
    [InlineData(24, true)]
    [InlineData(40, false)]
    public void The_file_types_menu_fits_the_screen_with_many_extensions(int height, bool typed)
    {
        Scenario(root =>
        {
            for (int i = 0; i < 30; i++) Touch(System.IO.Path.Combine(root, $"a.x{i:00}"));
        }, Body, width: 80, height: height);

        IEnumerable<bool> Body(Harness h)
        {
            var show = h.Browser.ShowMenu;
            if (typed) TypeExtensions(h, "zip 7z");
            yield return true;

            // On a screen of 24 rows 7 extension rows fit under the status, and the taller screen has 23.
            Assert.Equal(height == 24 ? 7 : 23, OpenFileTypes(h).Groups[1].Count);
            h.Browser.ShowMenu = show;
            AssertFits(h, Key.E.WithAlt);
        }
    }

    [Theory]
    [InlineData("Source code", "Source code")]
    [InlineData(".cs, .md", ".cs, .md")]
    [InlineData("Markdown files", null)]
    public void The_session_keeps_the_file_type_and_an_unknown_one_shows_all_files(string saved, string? restoredName)
    {
        Scenario(SeedTypes, Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.Active.SetFileType(new FileTypeFilter(saved, _ => true));
            string captured = h.Browser.CaptureSession();
            using var restored = new BrowserView(h.App, h.Host, h.Root);
            Assert.False(restored.RestoreSession(captured, h.Root), "Nothing was missing");
            restored.Activate();
            Assert.Equal(restoredName, restored.Active.FileType?.Name);
            foreach (bool tick in WaitFor(() => !restored.List.IsLoading && restored.List.Folder.Length > 0, "The restored folder")) yield return tick;
        }
    }
}
