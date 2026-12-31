using System.Text;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Termex;

namespace Termex.Tests;

/// <summary>The file preview: the pure layout, cut and read of a file, and its keys with a fake read.</summary>
public sealed class FilePreviewTests
{
    private static string NewFolder()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-preview-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    [Fact]
    public void Layout_of_short_lines_is_the_text_with_one_display_line_per_file_line()
    {
        PreviewLayout layout = PreviewText.Layout("one\ntwo\n");

        Assert.Equal("one\ntwo\n", layout.Display);
        Assert.Equal(new[] { 1, 2, 3 }, layout.FileLineOfLine);
        Assert.Equal(new[] { 0, 0, 0 }, layout.ColumnBaseOfLine);
        Assert.Equal(3, layout.FileLineCount);
        Assert.Empty(layout.BreakOffsets);
    }

    [Fact]
    public void Layout_cuts_a_line_longer_than_the_piece_length_into_pieces_that_map_back_to_the_file_line()
    {
        string text = new string('a', PreviewText.PieceLength) + new string('b', 1000) + "\nnext";

        PreviewLayout layout = PreviewText.Layout(text);

        Assert.Equal(new[] { 1, 1, 2 }, layout.FileLineOfLine);
        Assert.Equal(new[] { 0, PreviewText.PieceLength, 0 }, layout.ColumnBaseOfLine);
        Assert.Equal(2, layout.FileLineCount);
        Assert.Single(layout.BreakOffsets);
        Assert.Equal(PreviewText.PieceLength, layout.BreakOffsets[0]);
        Assert.Equal(text, PreviewText.Copy(layout.Display, 0, layout.Display.Length, layout.BreakOffsets));
    }

    [Fact]
    public void Piece_never_ends_inside_a_surrogate_pair()
    {
        // The emoji is two UTF-16 units at 3999 and 4000: the limit of 4000 would split it, so the piece ends before it.
        string text = new string('a', PreviewText.PieceLength - 1) + "\U0001F600" + new string('c', 10);

        int end = PreviewText.PieceEnd(text, 0, text.Length, PreviewText.PieceLength);

        Assert.Equal(PreviewText.PieceLength - 1, end);
        Assert.False(char.IsHighSurrogate(text[end - 1]));
    }

    [Fact]
    public void Piece_keeps_a_grapheme_cluster_whole()
    {
        // The letter and its combining mark are one text element: the piece ends after the mark, not between them.
        string text = new string('a', PreviewText.PieceLength - 1) + "é" + new string('c', 10);

        int end = PreviewText.PieceEnd(text, 0, text.Length, PreviewText.PieceLength);

        Assert.Equal(PreviewText.PieceLength - 1, end);
    }

    [Fact]
    public void Copy_leaves_out_the_breaks_that_were_inserted_for_the_display()
    {
        string text = new string('x', PreviewText.PieceLength * 2 + 5) + "\nend";
        PreviewLayout layout = PreviewText.Layout(text);

        // The selection of six display offsets crosses the break after the first piece, which is not copied.
        int start = PreviewText.PieceLength - 2;
        string copied = PreviewText.Copy(layout.Display, start, start + 6, layout.BreakOffsets);

        Assert.Equal("xxxxx", copied);
    }

    [Fact]
    public void Part_of_a_file_that_was_read_whole_is_all_of_it()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("a\nb");

        Assert.Equal(bytes.Length, PreviewText.PartLength(bytes, truncated: false));
    }

    [Fact]
    public void Part_of_a_cut_utf8_file_ends_after_its_last_line_break_and_its_carriage_return()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("first\r\nsecond\r\npartial");

        int length = PreviewText.PartLength(bytes, truncated: true);

        Assert.Equal("first\r\nsecond".Length, length);
    }

    [Fact]
    public void Part_of_a_cut_file_with_no_line_break_drops_a_character_the_limit_split()
    {
        // The last character is a three byte sequence of which only two bytes were read.
        byte[] whole = Encoding.UTF8.GetBytes("abc€");
        byte[] bytes = whole[..^1];

        int length = PreviewText.PartLength(bytes, truncated: true);

        Assert.Equal(3, length);
    }

    [Fact]
    public void Part_of_a_cut_utf16_file_ends_on_a_line_break_unit()
    {
        byte[] bytes = Encoding.Unicode.GetBytes("one\ntwo\nthree");

        int length = PreviewText.PartLength(bytes, truncated: true);

        Assert.Equal(Encoding.Unicode.GetBytes("one\ntwo").Length, length);
    }

    [Fact]
    public void A_file_over_the_limit_is_shown_up_to_its_last_complete_line_inside_it()
    {
        string root = NewFolder();
        try
        {
            string path = System.IO.Path.Combine(root, "big.txt");
            string line = new string('z', 99) + "\n";
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(false)))
            {
                for (long written = 0; written < PreviewText.LimitBytes + 4096; written += line.Length) writer.Write(line);
            }

            PreviewRead read = PreviewText.ReadFile(path, CancellationToken.None);

            Assert.NotNull(read.File);
            Assert.True(read.File!.Cut);
            Assert.True(read.File.Text.Length <= PreviewText.LimitBytes);
            Assert.EndsWith("zzz", read.File.Text);
            Assert.Equal(read.File.Layout.FileLineCount, read.File.Text.Split('\n').Length);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void A_missing_file_is_refused_with_its_name()
    {
        PreviewRead read = PreviewText.ReadFile(System.IO.Path.Combine(NewFolder(), "gone.txt"), CancellationToken.None);

        Assert.Null(read.File);
        Assert.Equal("gone.txt does not exist.", read.Refusal);
    }

    [Fact]
    public void A_file_with_a_nul_character_is_refused_with_the_text_editors_message()
    {
        string root = NewFolder();
        try
        {
            string path = System.IO.Path.Combine(root, "data.bin");
            File.WriteAllBytes(path, [0x41, 0x00, 0x42]);

            PreviewRead read = PreviewText.ReadFile(path, CancellationToken.None);

            Assert.Null(read.File);
            Assert.Equal("The file contains NUL characters and cannot be opened as text.", read.Refusal);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void An_empty_file_is_shown_as_an_empty_text_with_one_line()
    {
        string root = NewFolder();
        try
        {
            string path = System.IO.Path.Combine(root, "empty.txt");
            File.WriteAllText(path, string.Empty);

            PreviewRead read = PreviewText.ReadFile(path, CancellationToken.None);

            Assert.NotNull(read.File);
            Assert.False(read.File!.Cut);
            Assert.Equal(string.Empty, read.File.Text);
            Assert.Equal(1, read.File.Layout.FileLineCount);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Status_of_a_small_file_has_no_cut_note_and_counts_the_file_lines()
    {
        string root = NewFolder();
        try
        {
            string path = System.IO.Path.Combine(root, "small.txt");
            File.WriteAllText(path, "a\nb\nc\n");
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 20);
            var window = new Window { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), BorderStyle = LineStyle.None };
            var preview = new FilePreview(app) { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };
            window.Add(preview);
            UiScenario.Run(app, window, () => ShowAndCheck(preview, path));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static IEnumerable<bool> ShowAndCheck(FilePreview preview, string path)
    {
        preview.Begin(path);
        foreach (bool tick in UiScenario.Until(() => preview.IsShown, "The preview")) yield return tick;

        string status = preview.StatusText();
        Assert.Equal("preview  All  4 lines", status);
        Assert.DoesNotContain("first 1 MB", status);
    }

    [Fact]
    public void A_link_to_a_file_is_read_by_its_own_path_and_keeps_its_target()
    {
        if (OperatingSystem.IsWindows()) return;

        string root = NewFolder();
        try
        {
            string target = System.IO.Path.Combine(PhysicalPath.Resolve(root), "target.txt");
            string link = System.IO.Path.Combine(root, "link.txt");
            File.WriteAllText(target, "text\n");
            File.CreateSymbolicLink(link, "target.txt");

            PreviewRead read = PreviewText.ReadFile(link, CancellationToken.None);

            Assert.False(read.File!.IsMessage);
            Assert.Equal((link, target, "text\n"), (read.File.FilePath, read.File.LinkTarget, read.File.Text));
            Assert.Equal(PreviewText.DiskState(link), (read.File.Length, read.File.Modified));
            Assert.Equal(PreviewText.DiskState(target), PreviewText.DiskState(link));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void A_link_that_cannot_be_previewed_is_read_as_a_message_that_says_why()
    {
        if (!OperatingSystem.IsLinux()) return;

        string root = NewFolder();
        try
        {
            string At(string name) => System.IO.Path.Combine(root, name);
            string physical = PhysicalPath.Resolve(root);
            using var guard = new FifoGuard(At("pipe"));
            Directory.CreateDirectory(At("folder"));
            File.WriteAllBytes(At("data.bin"), [0x41, 0x00, 0x42]);
            File.CreateSymbolicLink(At("broken"), "gone.txt");
            File.CreateSymbolicLink(At("loop"), "loop");
            File.CreateSymbolicLink(At("to-pipe"), "pipe");
            File.CreateSymbolicLink(At("to-device"), "/dev/null");
            File.CreateSymbolicLink(At("to-folder"), "folder");
            File.CreateSymbolicLink(At("to-binary"), "data.bin");
            string Refusal(string name, string target) => $"{name} is a link to {target}, which is not a regular file, so it cannot be previewed.";
            var expected = new (string Name, string Message)[]
            {
                ("broken", $"broken is a broken link: {System.IO.Path.Combine(physical, "gone.txt")} does not exist."),
                ("loop", "loop is a broken link: its links form a loop."),
                ("to-pipe", Refusal("to-pipe", System.IO.Path.Combine(physical, "pipe"))),
                ("to-device", Refusal("to-device", "/dev/null")),
                ("to-folder", Refusal("to-folder", System.IO.Path.Combine(physical, "folder"))),
                ("to-binary", "The file contains NUL characters and cannot be opened as text."),
            };

            foreach ((string name, string message) in expected)
            {
                PreviewRead read = PreviewText.ReadFile(At(name), CancellationToken.None);

                Assert.Null(read.Refusal);
                Assert.True(read.File!.IsMessage, name);
                Assert.Equal(message, read.File.Text);
                Assert.NotNull(read.File.LinkTarget);
            }

            Assert.False(guard.Fired);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void A_link_to_a_file_that_may_not_be_read_is_read_as_a_message()
    {
        if (!OperatingSystem.IsLinux() || Environment.IsPrivilegedProcess) return;

        string root = NewFolder();
        string locked = System.IO.Path.Combine(root, "locked");
        try
        {
            Directory.CreateDirectory(locked);
            File.WriteAllText(System.IO.Path.Combine(locked, "inside.txt"), "x");
            string link = System.IO.Path.Combine(root, "link");
            File.CreateSymbolicLink(link, "locked/inside.txt");
            File.SetUnixFileMode(locked, UnixFileMode.None);

            PreviewRead read = PreviewText.ReadFile(link, CancellationToken.None);

            Assert.True(read.File!.IsMessage);
            Assert.StartsWith("link cannot be read: ", read.File.Text, StringComparison.Ordinal);
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Directory.Delete(root, true);
        }
    }
}
