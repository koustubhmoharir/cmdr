using System.IO.Compression;
using System.Text;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Attribute = Terminal.Gui.Drawing.Attribute;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Termex;

namespace Termex.Tests;

// Claude - Haiku 5.5. The Extract dialog and command: the rows, the layouts, the keys, the reading, the job, and the menus.
public sealed partial class BrowserViewTests
{
    [Fact]
    public void Extract_draws_the_three_layouts_of_an_archive_with_one_top_level_directory()
    {
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "foo-1.2.zip"), ("foo-1.2/", null), ("foo-1.2/a.txt", "a"), ("foo-1.2/b.txt", "b")),
            Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "foo-1.2.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("( ) target/")), "The layouts")) yield return tick;
            AssertInOrder(Screen(h),
                "foo-1.2.zip contains directory: foo-1.2 with 2 items",
                "Target location: [",
                "[ ] Create intermediate directories (Alt+I)",
                "Choose layout",
                "(•) target/foo-1.2/<2 items>",
                "( ) target/<2 items>",
                "( ) target/[foo-1.2    ]/<2 items>");
            Assert.Empty(h.Host.Jobs);
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => DialogScope.Of(h.Browser)!.TopDialog == null, "Extract closed")) yield return tick;
        }
    }

    [Fact]
    public void Extract_without_a_top_level_directory_defaults_to_a_new_folder_and_extracts_into_it()
    {
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "loose.zip"), ("a.txt", "a"), ("b/c.txt", "c")),
            Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "loose.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("( ) target/<2 items>")), "The layouts")) yield return tick;
            AssertInOrder(Screen(h),
                "loose.zip contains 2 items without a top-level directory",
                "(•) target/[loose    ]/<2 items>",
                "( ) target/<2 items>");
            Press(h, Key.Tab);
            Press(h, Key.Tab);
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => h.Host.Jobs.Count == 1, "The extract job")) yield return tick;
            FileJobRequest request = h.Host.Jobs[0];
            Assert.Equal(FileJobKind.Extract, request.Kind);
            Assert.Equal(h.Root, request.Destination);
            Assert.Equal(new ExtractOptions(ArchiveLayout.NewFolder, "loose"), request.Extract);
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "loose", "a.txt")));
        }
    }

    [Fact]
    public void Extract_of_one_file_defaults_to_the_target_without_a_folder()
    {
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "one.zip"), ("one.txt", "x")), Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "one.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("(•) target/<1 item>")), "The layouts")) yield return tick;
            AssertInOrder(Screen(h),
                "one.zip contains 1 item without a top-level directory",
                "( ) target/[one    ]/<1 item>",
                "(•) target/<1 item>");
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => DialogScope.Of(h.Browser)!.TopDialog == null, "Extract closed")) yield return tick;
        }
    }

    [Fact]
    public void Extract_says_how_many_entries_are_left_out_and_leaves_them_out()
    {
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "risky.zip"), ("../evil.txt", "x"), ("ok.txt", "y")), Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "risky.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("target/<1 item>")), "The layouts")) yield return tick;
            AssertInOrder(Screen(h),
                "risky.zip contains 1 item without a top-level directory",
                "Target location: [",
                "(•) target/<1 item>",
                "1 entry will be left out because it is unsafe or not supported");
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => DialogScope.Of(h.Browser)!.TopDialog == null, "Extract closed")) yield return tick;
        }
    }

    [Fact]
    public void Extract_of_an_empty_archive_says_so_offers_no_layout_and_does_nothing()
    {
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "empty.zip")), Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "empty.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("empty.zip contains no items")), "The empty line")) yield return tick;
            Assert.DoesNotContain(Screen(h), line => line.Contains("Choose layout"));
            Press(h, Key.Enter);
            yield return true;
            Assert.Empty(h.Host.Jobs);
            Assert.NotNull(DialogScope.Of(h.Browser)!.TopDialog);
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => DialogScope.Of(h.Browser)!.TopDialog == null, "Extract closed")) yield return tick;
        }
    }

    [Fact]
    public void Extract_layout_chosen_with_the_arrows_is_the_request()
    {
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "foo-1.2.zip"), ("foo-1.2/", null), ("foo-1.2/a.txt", "a")), Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "foo-1.2.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("( ) target/<1 item>")), "The layouts")) yield return tick;
            Press(h, Key.Tab);
            Press(h, Key.Tab);
            Press(h, Key.CursorDown);
            Assert.True(Screen(h).Any(line => line.Contains("(•) target/<1 item>")));
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => h.Host.Jobs.Count == 1, "The extract job")) yield return tick;
            Assert.Equal(ArchiveLayout.Contents, h.Host.Jobs[0].Extract!.Layout);
            Assert.Null(h.Host.Jobs[0].Extract!.NewName);
            Assert.Equal(h.Root, h.Host.Jobs[0].Destination);
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "a.txt")));
        }
    }

    [Fact]
    public void Extract_typing_on_the_new_folder_layout_goes_into_its_name()
    {
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "foo-1.2.zip"), ("foo-1.2/", null), ("foo-1.2/a.txt", "a")), Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "foo-1.2.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("( ) target/[foo-1.2")), "The layouts")) yield return tick;
            Press(h, Key.Tab);
            Press(h, Key.Tab);
            Press(h, Key.CursorDown);
            Press(h, Key.CursorDown);
            Type(h, "Z");
            TextField name = Assert.IsAssignableFrom<TextField>(ExtractOf(h).SubViews.OfType<TextField>().ElementAt(1));
            Assert.True(name.HasFocus);
            Assert.Contains("Z", name.Text, StringComparison.Ordinal);
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => h.Host.Jobs.Count == 1, "The extract job")) yield return tick;
            Assert.Equal(new ExtractOptions(ArchiveLayout.NewFolder, name.Text), h.Host.Jobs[0].Extract);
        }
    }

    [Fact]
    public void Extract_clicks_choose_a_layout_and_the_arrows_leave_the_name_field()
    {
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "foo.zip"), ("foo/a.txt", "a")), Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "foo.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("( ) target/<1 item>")), "The layouts")) yield return tick;

            ClickOn(h, "target/<1 item>");
            yield return true;
            Assert.Contains(Screen(h), line => line.Contains("(•) target/<1 item>"));

            ClickOn(h, "foo    ]/");
            yield return true;
            Assert.Contains(Screen(h), line => line.Contains("(•) target/[foo"));
            Press(h, Key.End);
            Press(h, Key.Z);
            Assert.Contains(Screen(h), line => line.Contains("(•) target/[fooz"));

            Press(h, Key.CursorUp);
            Assert.Contains(Screen(h), line => line.Contains("(•) target/<1 item>"));
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => h.Host.Jobs.Count == 1, "The extract job")) yield return tick;
            Assert.Equal(new ExtractOptions(ArchiveLayout.Contents, null), h.Host.Jobs[0].Extract);
        }

        static void ClickOn(Harness h, string text)
        {
            string[] lines = Screen(h);
            int row = Array.FindIndex(lines, line => line.Contains(text));
            Assert.True(row >= 0, text);
            var point = new System.Drawing.Point(lines[row].IndexOf(text, StringComparison.Ordinal) + 1, row);
            h.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = point });
        }
    }

    [Fact]
    public void Extract_tab_order_skips_the_name_unless_its_layout_is_chosen()
    {
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "foo-1.2.zip"), ("foo-1.2/", null), ("foo-1.2/a.txt", "a"), ("foo-1.2/b.txt", "b")), Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "foo-1.2.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("( ) target/<2 items>")), "The layouts")) yield return tick;
            Assert.Equal("target", FocusName(ExtractOf(h)));
            Press(h, Key.Tab);
            Assert.Equal("toggle", FocusName(ExtractOf(h)));
            Press(h, Key.Tab);
            Assert.Equal("layouts", FocusName(ExtractOf(h)));
            Press(h, Key.Tab);
            Assert.Equal("Extract", FocusName(ExtractOf(h)));
            Press(h, Key.Tab.WithShift);
            Assert.Equal("layouts", FocusName(ExtractOf(h)));
            Press(h, Key.CursorDown);
            Press(h, Key.CursorDown);
            Press(h, Key.Tab);
            Assert.Equal("name", FocusName(ExtractOf(h)));
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => DialogScope.Of(h.Browser)!.TopDialog == null, "Extract closed")) yield return tick;
        }
    }

    [Fact]
    public void Extract_alt_i_toggles_the_intermediate_directories_option_and_esc_closes_without_a_job()
    {
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "foo-1.2.zip"), ("foo-1.2/", null), ("foo-1.2/a.txt", "a"), ("foo-1.2/b.txt", "b")), Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "foo-1.2.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("( ) target/<2 items>")), "The layouts")) yield return tick;
            ParentToggle toggle = ExtractOf(h).SubViews.OfType<ParentToggle>().Single();
            Press(h, Key.I.WithAlt);
            yield return true;
            Assert.True(toggle.Checked);
            Press(h, Key.I.WithAlt);
            yield return true;
            Assert.False(toggle.Checked);
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => DialogScope.Of(h.Browser)!.TopDialog == null, "Extract closed")) yield return tick;
            Assert.Empty(h.Host.Jobs);
        }
    }

    [Fact]
    public void Extract_bad_target_keeps_the_dialog_with_its_text_and_a_problem_line()
    {
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "foo-1.2.zip"), ("foo-1.2/", null), ("foo-1.2/a.txt", "a"), ("foo-1.2/b.txt", "b")), Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "foo-1.2.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("( ) target/<2 items>")), "The layouts")) yield return tick;
            Type(h, "nope");
            Press(h, Key.Enter);
            yield return true;
            ExtractDialog dialog = ExtractOf(h);
            Assert.True(Screen(h).Any(line => line.Contains("'nope' is not an existing folder.")));
            Assert.Equal("nope", dialog.SubViews.OfType<TextField>().First().Text);
            Assert.Empty(h.Host.Jobs);
            Assert.Same(dialog, DialogScope.Of(h.Browser)!.TopDialog);
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => DialogScope.Of(h.Browser)!.TopDialog == null, "Extract closed")) yield return tick;
        }
    }

    [Fact]
    public void Extract_bad_new_name_keeps_the_dialog_and_focuses_the_name()
    {
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "foo-1.2.zip"), ("foo-1.2/", null), ("foo-1.2/a.txt", "a"), ("foo-1.2/b.txt", "b")), Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "foo-1.2.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("( ) target/<2 items>")), "The layouts")) yield return tick;
            Press(h, Key.Tab);
            Press(h, Key.Tab);
            Press(h, Key.CursorDown);
            Press(h, Key.CursorDown);
            Type(h, "/x");
            Press(h, Key.Enter);
            yield return true;
            Assert.True(Screen(h).Any(line => line.Contains("cannot contain a folder separator")));
            Assert.Equal("name", FocusName(ExtractOf(h)));
            Assert.Empty(h.Host.Jobs);
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => DialogScope.Of(h.Browser)!.TopDialog == null, "Extract closed")) yield return tick;
        }
    }

    [Fact]
    public void Extract_while_reading_shows_the_name_and_keeps_the_typed_target_when_the_result_arrives()
    {
        var gate = new ManualResetEventSlim();
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "foo-1.2.zip"), ("foo-1.2/", null), ("foo-1.2/a.txt", "a"), ("foo-1.2/b.txt", "b")), Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.ReadArchive = (path, token) =>
            {
                gate.Wait(token);
                return ArchiveContents.Read(path, CancellationToken.None);
            };
            CursorTo(h, "foo-1.2.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("Reading foo-1.2.zip…")), "The reading line")) yield return tick;
            Assert.DoesNotContain(Screen(h), line => line.Contains("Choose layout"));
            Press(h, Key.Enter);
            yield return true;
            Assert.Empty(h.Host.Jobs);
            Type(h, "typed");
            gate.Set();
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("( ) target/<2 items>")), "The layouts")) yield return tick;
            TextField target = ExtractOf(h).SubViews.OfType<TextField>().First();
            Assert.EndsWith("typed", target.Text, StringComparison.Ordinal);
            Assert.True(target.HasFocus);
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => DialogScope.Of(h.Browser)!.TopDialog == null, "Extract closed")) yield return tick;
        }
    }

    [Fact]
    public void Extract_closed_while_reading_cancels_the_read()
    {
        var cancelled = new ManualResetEventSlim();
        var never = new ManualResetEventSlim();
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "foo-1.2.zip"), ("foo-1.2/", null), ("foo-1.2/a.txt", "a")), Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.ReadArchive = (_, token) =>
            {
                try
                {
                    never.Wait(token);
                }
                catch (OperationCanceledException)
                {
                    cancelled.Set();
                    throw;
                }

                return null!;
            };
            CursorTo(h, "foo-1.2.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("Reading ")), "The reading line")) yield return tick;
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => DialogScope.Of(h.Browser)!.TopDialog == null, "Extract closed")) yield return tick;
            foreach (bool tick in WaitFor(() => cancelled.IsSet, "The read cancelled")) yield return tick;
            Assert.Empty(h.Host.Jobs);
        }
    }

    [Fact]
    public void Extract_a_read_that_comes_after_closing_is_dropped()
    {
        var gate = new ManualResetEventSlim();
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "foo-1.2.zip"), ("foo-1.2/", null), ("foo-1.2/a.txt", "a")), Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.ReadArchive = (path, _) =>
            {
                gate.Wait();
                return ArchiveContents.Read(path, CancellationToken.None);
            };
            CursorTo(h, "foo-1.2.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("Reading ")), "The reading line")) yield return tick;
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => DialogScope.Of(h.Browser)!.TopDialog == null, "Extract closed")) yield return tick;
            gate.Set();
            for (int i = 0; i < 5; i++) yield return true;
            Assert.Empty(h.Host.Jobs);
            Assert.Empty(h.Host.Errors);
        }
    }

    [Fact]
    public void Extract_of_a_damaged_archive_closes_and_shows_the_error_and_places_nothing()
    {
        Scenario(root => File.WriteAllText(System.IO.Path.Combine(root, "bad.zip"), "this is not a zip file"), Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "bad.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => h.Host.Errors.Count == 1, "The read error")) yield return tick;
            Assert.False(string.IsNullOrWhiteSpace(h.Host.Errors[0]));
            Assert.Null(DialogScope.Of(h.Browser)!.TopDialog);
            Assert.Empty(h.Host.Jobs);
        }
    }

    [Fact]
    public void Extract_in_a_narrow_terminal_keeps_the_count_and_the_layouts_in_view()
    {
        string name = "a-very-long-archive-name-that-goes-on-and-on-and-on.zip";
        string folder = "a-very-long-folder-name-that-is-longer-than-the-terminal";
        Scenario(root => MakeZip(System.IO.Path.Combine(root, name), ($"{folder}/", null), ($"{folder}/a.txt", "a"), ($"{folder}/b.txt", "b")),
            Body, width: 40, height: 20, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, name);
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("( ) target/<2 items>")), "The layouts")) yield return tick;
            string[] lines = Screen(h);
            Assert.True(lines.Any(line => line.Contains("<2 items>") && line.Contains("…")));
            Assert.True(lines.Any(line => line.Contains("Target location: [")));
            Assert.True(lines.Any(line => line.Contains("(•) target/") && line.Contains("<2 items>")));
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => DialogScope.Of(h.Browser)!.TopDialog == null, "Extract closed")) yield return tick;
        }
    }

    [Fact]
    public void Extract_draws_wide_names_within_the_row()
    {
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "名前.zip"), ("名前/", null), ("名前/a.txt", "a"), ("名前/b.txt", "b")), Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "名前.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("( ) target/<2 items>")), "The layouts")) yield return tick;
            // The screen puts a blank after each wide character, so the spaces are taken out of both sides.
            AssertInOrder(Screen(h).Select(line => line.Replace(" ", string.Empty)).ToArray(),
                "名前.zipcontainsdirectory:名前with2items",
                "(•)target/名前/<2items>");
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => DialogScope.Of(h.Browser)!.TopDialog == null, "Extract closed")) yield return tick;
        }
    }

    [Fact]
    public void Extract_colours_the_name_the_folder_the_count_the_label_and_the_slashes()
    {
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "foo-1.2.zip"), ("foo-1.2/", null), ("foo-1.2/a.txt", "a"), ("foo-1.2/b.txt", "b")),
            Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "foo-1.2.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("( ) target/<2 items>")), "The layouts")) yield return tick;
            Color background = ExtractOf(h).GetAttributeForRole(VisualRole.Normal).Background;
            Attribute? defaults = h.App.Driver!.DefaultAttribute;
            Assert.Equal(PickerColors.Name(background, defaults), ForegroundAt(h, "foo-1.2.zip contains", 0));
            Assert.Equal(PickerColors.FolderName(background, defaults), ForegroundAt(h, "directory: foo-1.2", 11));
            Assert.Equal(PickerColors.Count(background, defaults), ForegroundAt(h, "with 2 items", 5));
            Assert.Equal(PickerColors.Section, ForegroundAt(h, "Choose layout", 0));
            Assert.Equal(PickerColors.Directory, ForegroundAt(h, "( ) target/<2 items>", 10));
            Assert.Equal(PickerColors.Count(background, defaults), ForegroundAt(h, "( ) target/<2 items>", 12));
            Assert.True(BoldAt(h, "(•) target/foo-1.2/<2 items>", 1));
            Assert.False(BoldAt(h, "( ) target/<2 items>", 12));
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => DialogScope.Of(h.Browser)!.TopDialog == null, "Extract closed")) yield return tick;
        }
    }

    [Fact]
    public void Extract_by_key_on_a_folder_says_it_needs_an_archive()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "sub")), Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "sub");
            Press(h, Key.X.WithAlt);
            yield return true;
            Assert.Equal(new[] { "Extract needs an archive file." }, h.Host.Info);
            Assert.Null(DialogScope.Of(h.Browser)!.TopDialog);
        }
    }

    [Fact]
    public void Extract_by_key_works_on_any_file_whose_content_is_an_archive()
    {
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "data.txt"), ("x.txt", "x")), Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "data.txt");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("data.txt contains")), "The dialog")) yield return tick;
            Assert.IsType<ExtractDialog>(DialogScope.Of(h.Browser)!.TopDialog);
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => DialogScope.Of(h.Browser)!.TopDialog == null, "Extract closed")) yield return tick;
        }
    }

    [Fact]
    public void Extract_menus_offer_it_for_an_archive_under_the_cursor_only()
    {
        Scenario(root =>
        {
            MakeZip(System.IO.Path.Combine(root, "foo-1.2.zip"), ("foo-1.2/", null));
            Touch(System.IO.Path.Combine(root, "note.txt"));
        }, Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "foo-1.2.zip");
            PaletteCommand extract = PaletteOf(h).Single(command => command.Name == "Extract…");
            Assert.Equal("Alt+X", extract.KeyText);
            Assert.Contains("Extract…", MenuNames(h));
            CursorTo(h, "note.txt");
            Assert.DoesNotContain(PaletteOf(h), command => command.Name == "Extract…");
            Assert.DoesNotContain("Extract…", MenuNames(h));
            yield return true;
        }
    }

    [Fact]
    public void Extract_from_the_menu_leaves_the_marks_and_takes_only_the_archive()
    {
        Scenario(root =>
        {
            MakeZip(System.IO.Path.Combine(root, "foo-1.2.zip"), ("foo-1.2/", null), ("foo-1.2/a.txt", "a"));
            Touch(System.IO.Path.Combine(root, "other.txt"));
        }, Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "other.txt");
            Press(h, Key.Space);
            Press(h, Key.Home);
            CursorTo(h, "foo-1.2.zip");
            Assert.Equal(1, h.List.MarkedCount);
            RunCommand(h, "Extract…");
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("(•) target/foo-1.2/<1 item>")), "The layouts")) yield return tick;
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => h.Host.Jobs.Count == 1, "The extract job")) yield return tick;
            Assert.Equal(new[] { System.IO.Path.Combine(h.Root, "foo-1.2.zip") }, h.Host.Jobs[0].Sources);
            Assert.Equal(1, h.List.MarkedCount);
        }
    }

    [Fact]
    public void Extract_of_a_zip_places_its_files_in_the_target()
    {
        Scenario(root => MakeZip(System.IO.Path.Combine(root, "foo-1.2.zip"), ("foo-1.2/", null), ("foo-1.2/a.txt", "alpha")), Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "foo-1.2.zip");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("( ) target/<1 item>")), "The layouts")) yield return tick;
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => h.Host.Jobs.Count == 1 && File.Exists(System.IO.Path.Combine(h.Root, "foo-1.2", "a.txt")), "The extracted file")) yield return tick;
            Assert.Equal("alpha", File.ReadAllText(System.IO.Path.Combine(h.Root, "foo-1.2", "a.txt")));
            Assert.Empty(h.Host.Errors);
        }
    }

    [Fact]
    public void Extract_of_a_7z_offers_the_layouts_and_places_its_files_in_the_target()
    {
        Scenario(root => File.WriteAllBytes(System.IO.Path.Combine(root, "links.7z"), Convert.FromBase64String(LinksSevenZip)),
            Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "links.7z");
            Press(h, Key.X.WithAlt);
            foreach (bool tick in WaitFor(() => Screen(h).Any(line => line.Contains("( ) target/<5 items>")), "The layouts")) yield return tick;
            AssertInOrder(Screen(h),
                "links.7z contains directory: top with 5 items",
                "(•) target/top/<5 items>",
                "( ) target/<5 items>");
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => h.Host.Jobs.Count == 1 && File.Exists(System.IO.Path.Combine(h.Root, "top", "run.sh")), "The extracted file")) yield return tick;
            Assert.Equal("hello\n", File.ReadAllText(System.IO.Path.Combine(h.Root, "top", "run.sh")));
            Assert.Equal("run.sh", new FileInfo(System.IO.Path.Combine(h.Root, "top", "link")).LinkTarget);
        }
    }

    [Fact]
    public void Extract_conflict_dialogs_are_titled_for_extract()
    {
        Assert.Equal("Extract: already exists", ConflictTitle<SingleQuestion>(app => SingleQuestion.Ask(app, null!, ConflictBatchOf(FileJobKind.Extract), ConflictItem, null, _ => { }), d => d.Title));
        Assert.Equal("Extract conflicts", ConflictTitle<ConflictRuleDialog>(app => ConflictRuleDialog.Ask(app, null!, ConflictBatchOf(FileJobKind.Extract), _ => { }), d => d.Title));
        Assert.Equal("Copy conflicts", ConflictTitle<ConflictRuleDialog>(app => ConflictRuleDialog.Ask(app, null!, ConflictBatchOf(FileJobKind.Copy), _ => { }), d => d.Title));
    }

    private static readonly FileConflict ConflictItem = new("/source/a", "/dest/a", false, true, null, null, null, null);

    private static ConflictBatch ConflictBatchOf(FileJobKind kind) => new(kind, "dest", [ConflictItem], 1, false, []);

    // The title of the first dialog of the type that the action opens, read on the UI loop and then dismissed with Esc.
    private static string? ConflictTitle<TDialog>(Action<IApplication> open, Func<TDialog, string> titleOf) where TDialog : View
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        string? title = null;
        int ticks = 0;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (++ticks > 300) { throw new TimeoutException("The conflict dialog was not shown."); }
            if (app.TopRunnableView is not TDialog dialog) { return true; }

            title = titleOf(dialog);
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            return false;
        });
        open(app);
        return title;
    }

    private static ExtractDialog ExtractOf(Harness h) => Assert.IsType<ExtractDialog>(DialogScope.Of(h.Browser)!.TopDialog);

    private static string[] Screen(Harness h) => Enumerable.Range(0, h.App.Screen.Height).Select(row => Row(h, row)).ToArray();

    // Each text is on a line of its own, and the lines come in this order.
    private static void AssertInOrder(string[] lines, params string[] texts)
    {
        int at = -1;
        foreach (string text in texts)
        {
            int found = -1;
            for (int index = at + 1; index < lines.Length && found < 0; index++)
            {
                if (lines[index].Contains(text, StringComparison.Ordinal)) { found = index; }
            }

            Assert.True(found >= 0, $"'{text}' is on a line after line {at}. Screen:\n{string.Join('\n', lines)}");
            at = found;
        }
    }

    // The name of the focused control: a target, a toggle, the layouts, the name, or a button.
    private static string FocusName(ExtractDialog dialog)
    {
        if (dialog.Buttons[0].HasFocus) { return "Extract"; }

        if (dialog.Buttons[1].HasFocus) { return "Cancel"; }

        TextField[] fields = dialog.SubViews.OfType<TextField>().ToArray();
        if (fields[0].HasFocus) { return "target"; }

        if (fields.Length > 1 && fields[1].HasFocus) { return "name"; }

        return dialog.SubViews.OfType<ParentToggle>().Single().HasFocus ? "toggle" : "layouts";
    }

    // The screen cell at a column offset of the first line that contains the text.
    private static Cell CellAt(Harness h, string text, int offset)
    {
        string[] lines = Screen(h);
        int row = Array.FindIndex(lines, line => line.Contains(text, StringComparison.Ordinal));
        Assert.True(row >= 0, $"The text '{text}' is on the screen.");
        int column = lines[row].IndexOf(text, StringComparison.Ordinal) + offset;
        return h.App.Driver!.Contents![row, column];
    }

    private static Color ForegroundAt(Harness h, string text, int offset) => CellAt(h, text, offset).Attribute!.Value.Foreground;

    private static bool BoldAt(Harness h, string text, int offset) => CellAt(h, text, offset).Attribute!.Value.Style.HasFlag(TextStyle.Bold);

    // A zip with the entries given. A name that ends with a slash is a folder, and a null content has no file.
    // links.7z of the Shared.Core.Tests fixtures (278 bytes): a folder with a file, a link to it and a link to an absolute path.
    private const string LinksSevenZip =
        "N3q8ryccAARQYq/11AAAAAAAAAAiAAAAAAAAAIhxOR8BABsvZXRjL3Bhc3N3ZHJ1bi5zaGhlbGxvCmRlZXAKAAAAgTMHrg/QDrA8nz9HQQuzhjUvF/0mGgo4524ehZ9v/aVDGQavzCKbJwh942vCVAT9ITDqxZ31oysvDh4HqfQNB8W6RmX5r205+kQ0XJsNjtHI9L43dtwl6rOMvG97wepOK2tQdKeWEJwuOuOJVq77YVyjhPsrs+Ua8bU5dLfgZvOsuYsgDjBVJPJ1QugMa1BOL2PJaLvnD3nnJFqeAv3STHH6ixXJTR5+/OnaoCqo7sAAABcGIAEJgLQABwsBAAEjAwEBBV0AEAAADIFWCgHUJrcZAAA=";

    private static void MakeZip(string path, params (string Name, string? Content)[] entries)
    {
        using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach ((string name, string? content) in entries)
        {
            ZipArchiveEntry entry = zip.CreateEntry(name);
            if (content is null) { continue; }

            using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            writer.Write(content);
        }
    }
}
