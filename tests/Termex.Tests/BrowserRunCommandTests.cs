using Terminal.Gui.Input;

namespace Termex.Tests;

// What the browser gives Run command for its field, from its menus, its palette, a preview and Ctrl+Enter.
public sealed partial class BrowserViewTests
{
    // CursorTo only goes down, so it starts from the first row.
    private static void GoTo(Harness h, string name)
    {
        Press(h, Key.Home);
        CursorTo(h, name);
    }

    [Fact]
    public void Run_command_gets_the_one_file_under_the_cursor_and_open_shell_gets_none()
    {
        Scenario(root =>
        {
            Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            yield return true;
            GoTo(h, "a.txt");
            RunCommand(h, "Run command…");
            RunCommand(h, "Open shell here");

            GoTo(h, "sub");
            RunCommand(h, "Run command…");

            // Several marked entries have no one file, and one marked entry is the target wherever the cursor is.
            GoTo(h, "a.txt");
            Press(h, Key.Space);
            GoTo(h, "b.txt");
            RunCommand(h, "Run command…");
            GoTo(h, "a.txt");
            RunCommand(h, "Run command…");
            GoTo(h, "b.txt");
            Press(h, Key.Space);
            RunCommand(h, "Run command…");

            string a = System.IO.Path.Combine(h.Root, "a.txt");
            Assert.Equal(new[] { a, null, null, a, a, null }, h.Host.Run);
            Assert.All(h.Host.Terminal, started => Assert.Equal(h.Root, started.Directory));
        }
    }

    [Fact]
    public void A_preview_gives_run_command_the_previewed_file()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            yield return true;
            GoTo(h, "a.txt");
            Press(h, Key.CursorRight);
            foreach (bool tick in WaitFor(() => PaletteOf(h).Any(command => command.Name == "Preview menu"), "The preview")) yield return tick;
            RunCommand(h, "Run command…");
            Assert.Equal(System.IO.Path.Combine(h.Root, "a.txt"), h.Host.Run.Single());
        }
    }

    [Fact]
    public void Open_with_can_run_a_file_or_a_link_to_one_but_not_a_folder_or_a_broken_link()
    {
        if (OperatingSystem.IsWindows()) return;
        Scenario(root =>
        {
            Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
            Touch(System.IO.Path.Combine(root, "a.txt"));
            File.CreateSymbolicLink(System.IO.Path.Combine(root, "file-link"), "a.txt");
            Directory.CreateSymbolicLink(System.IO.Path.Combine(root, "folder-link"), "sub");
            File.CreateSymbolicLink(System.IO.Path.Combine(root, "broken-link"), "gone");
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            yield return true;
            foreach ((string name, bool runs) in new[] { ("a.txt", true), ("file-link", true), ("folder-link", false), ("broken-link", false) })
            {
                GoTo(h, name);
                Press(h, Key.Enter.WithCtrl);
                Assert.Equal(runs, h.Host.Runner is not null);
                if (!runs) continue;
                h.Host.Runner!();
                Assert.Equal((TerminalAction.RunCommand, h.Root), h.Host.Terminal[^1]);
                Assert.Equal(System.IO.Path.Combine(h.Root, name), h.Host.Run[^1]);
            }
        }
    }

    [Fact]
    public void A_temporary_browser_can_run_a_file_from_open_with()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body, prepare: h => h.Browser.IsTemporary = true);

        IEnumerable<bool> Body(Harness h)
        {
            yield return true;
            GoTo(h, "a.txt");
            Press(h, Key.Enter.WithCtrl);
            h.Host.Runner!();
            Assert.Equal(System.IO.Path.Combine(h.Root, "a.txt"), h.Host.Run.Single());
        }
    }
}
