using System.Runtime.InteropServices;
using System.Text;
using Shared.Core;

namespace Shared.Core.Tests.Files;

/// <summary>
/// What a delete by folder handles does beyond <see cref="FileJobDeleteTests"/>: folders swapped for links while it runs, other file systems,
/// very deep trees and the descriptors they take, and that its errors read as those of a delete by path. Linux only.
/// </summary>
public class FileJobDeleteByHandlesTests
{
    private static FileJobResult Delete(string source, FileJobProgress? progress = null, bool byHandles = true,
        CancellationToken token = default) =>
        FileJob.Run(new FileJobRequest(FileJobKind.Delete, [source], null) { ByFolderHandles = byHandles }, new ScriptedHost(),
            progress ?? new FileJobProgress(), token);

    // Moves a folder aside and puts a link to another one in its place, once.
    private static Action<string?> SwapWhen(string at, string folder, string aside, string to)
    {
        bool done = false;
        return path =>
        {
            if (done || path != at) return;
            done = true;
            Directory.Move(folder, aside);
            Directory.CreateSymbolicLink(folder, to);
        };
    }

    // A tree to delete, and one outside it with the same names.
    private static void Trees(Work work)
    {
        Files.Write(work.At("above/T/sub/x"), "x");
        Files.Write(work.At("above/T/x"), "x");
        Files.Write(work.At("outside/sub/x"), "keep");
        Files.Write(work.At("outside/x"), "keep");
        Files.Write(work.At("outside/T/sub/x"), "keep");
        Files.Write(work.At("outside/T/x"), "keep");
    }

    private static void OutsideIsWhole(Work work)
    {
        foreach (string file in new[] { "outside/sub/x", "outside/x", "outside/T/sub/x", "outside/T/x" })
        {
            Assert.Equal("keep", Files.Read(work.At(file)));
        }
    }

    [Theory]
    [InlineData("above/T", "outside", "above/T")] // the item itself
    [InlineData("above/T/sub", "outside/sub", "above/T/sub")] // a folder in it
    [InlineData("above", "outside", "above/T")] // a folder above it
    public void A_folder_swapped_for_a_link_before_it_is_entered_leaves_what_the_link_leads_to(string swapped, string to, string at)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var work = new Work();
        Trees(work);
        var swap = SwapWhen(work.At(at), work.At(swapped), work.At("aside"), work.At(to));
        var progress = new FileJobProgress { OnEntering = path => swap(path) };

        FileJobResult result = Delete(work.At("above/T"), progress);

        OutsideIsWhole(work);
        // A folder above the item is already held, so the item goes where it went. The others are no longer folders when they are opened.
        if (swapped == "above") Assert.False(Files.Exists(work.At("aside/T")));
        else Assert.NotEmpty(result.Errors);
        Assert.True(swapped == "above" || Files.IsLink(work.At(swapped)));
    }

    [Theory]
    [InlineData("above/T", "outside", "above/T/x")]
    [InlineData("above/T/sub", "outside/sub", "above/T/sub/x")]
    [InlineData("above", "outside", "above/T/sub")]
    public void A_folder_swapped_for_a_link_after_it_was_listed_leaves_what_the_link_leads_to(string swapped, string to, string at)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var work = new Work();
        Trees(work);
        var progress = new FileJobProgress { OnCurrent = SwapWhen(work.At(at), work.At(swapped), work.At("aside"), work.At(to)) };

        Delete(work.At("above/T"), progress);

        OutsideIsWhole(work);
    }

    [Theory]
    [InlineData("above")]
    [InlineData("above/T")]
    public void A_link_that_is_on_the_way_when_the_job_starts_is_not_followed(string link)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var work = new Work();
        Trees(work);
        Directory.Move(work.At(link), work.At("aside"));
        Directory.CreateSymbolicLink(work.At(link), work.At(link == "above" ? "outside" : "outside/T"));

        FileJobResult result = Delete(work.At("above/T/x"));

        Assert.Equal($"Cannot delete '{work.At("above/T/x")}' because '{work.At(link)}' is a link or not a folder.",
            Assert.Single(result.Errors).Message);
        OutsideIsWhole(work);
    }

    [Fact]
    public void A_folder_on_another_device_than_the_parent_of_the_item_is_not_entered()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var work = new Work();
        Files.Write(work.At("T/mount/kept"), "kept");
        Files.Write(work.At("T/own"), "own");
        var progress = new FileJobProgress { DeviceSeen = (path, device) => path == work.At("T/mount") ? device + 1 : device };

        FileJobResult result = Delete(work.At("T"), progress);

        Assert.Equal(work.At("T/mount"), Assert.Single(result.Errors).Path);
        Assert.Contains("another file system", result.Errors[0].Message);
        Assert.Equal("kept", Files.Read(work.At("T/mount/kept")));
        Assert.False(File.Exists(work.At("T/own")));

        // The item itself, when it is where something else is mounted.
        progress = new FileJobProgress { DeviceSeen = (path, device) => path == work.At("T/mount") ? device + 1 : device };
        Assert.Single(Delete(work.At("T/mount"), progress).Errors);
        Assert.Equal("kept", Files.Read(work.At("T/mount/kept")));
    }

    // A chain of folders built from the inside, so that no path that is used is longer than the system takes.
    private static string Deep(Work work, int depth, bool withFiles)
    {
        string top = work.At("T"), next = work.At("next");
        Directory.CreateDirectory(top);
        for (int i = 1; i < depth; i++)
        {
            Directory.CreateDirectory(next);
            if (withFiles) File.WriteAllText(Path.Combine(next, "z"), "z");
            Directory.Move(top, Path.Combine(next, "d"));
            Directory.Move(next, top);
        }

        return top;
    }

    private static int OpenDescriptorsIn(string folder) => Directory.EnumerateFileSystemEntries("/proc/self/fd")
        .Count(fd =>
        {
            try
            {
                return new FileInfo(fd).LinkTarget?.StartsWith(folder, StringComparison.Ordinal) == true;
            }
            catch (IOException)
            {
                return false;
            }
        });

    [Fact]
    public void A_tree_of_thousands_of_levels_is_deleted_with_few_folders_open()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var work = new Work();
        const int depth = 5000;
        string top = Deep(work, depth, withFiles: true);
        int most = 0, entries = 0;
        var progress = new FileJobProgress
        {
            OnCurrent = path =>
            {
                if (path != null && ++entries % 500 == 0) most = Math.Max(most, OpenDescriptorsIn(work.Root));
            },
        };

        FileJobResult result = Delete(top, progress);

        Assert.Empty(result.Errors);
        Assert.False(Directory.Exists(top));
        Assert.Equal((2 * depth) - 1, progress.ItemsDone);
        // The open folders of the walk and the parent of the item.
        Assert.InRange(most, 2, FileJobRun.MaxOpenFolders + 1);
    }

    [Fact]
    public void A_folder_moved_while_its_closed_parent_waits_ends_the_item_and_deletes_nothing_beside_its_new_place()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var work = new Work();
        int depth = FileJobRun.MaxOpenFolders + 8;
        string top = Deep(work, depth, withFiles: true);
        Files.Write(work.At("elsewhere/z"), "keep");
        // The second folder is closed once the walk is at the bottom; the third is then moved away from it.
        string third = Path.Combine(top, "d", "d");
        string deepest = top;
        for (int i = 1; i < depth; i++) deepest = Path.Combine(deepest, "d");
        bool moved = false;
        var progress = new FileJobProgress
        {
            OnEntering = path =>
            {
                if (moved || path != deepest) return;
                moved = true;
                Directory.Move(third, work.At("elsewhere/d"));
            },
        };

        FileJobResult result = Delete(top, progress);

        Assert.Contains("moved", Assert.Single(result.Errors).Message);
        Assert.Equal("keep", Files.Read(work.At("elsewhere/z")));
        Assert.True(Directory.Exists(top));
    }

    [Fact]
    public void Many_entries_are_deleted_and_counted()
    {
        using var work = new Work();
        for (int folder = 0; folder < 20; folder++)
        {
            Directory.CreateDirectory(work.At($"T/{folder}"));
            for (int i = 0; i < 500; i++) File.WriteAllText(work.At($"T/{folder}/{i}"), "");
        }

        var progress = new FileJobProgress();

        Assert.Empty(Delete(work.At("T"), progress).Errors);
        Assert.Equal((20 * 501) + 1, progress.ItemsDone);
        Assert.False(Directory.Exists(work.At("T")));
    }

    // Each case prepares the same tree twice, and gives the errors of both ways with the paths made the same.
    private static void SameErrors(Action<Work> arrange, Action<Work, string?>? during = null, int errors = 1)
    {
        var seen = new List<List<(string, string)>>();
        foreach (bool byHandles in new[] { false, true })
        {
            using var work = new Work();
            arrange(work);
            var progress = new FileJobProgress { OnCurrent = path => during?.Invoke(work, path) };
            FileJobResult result = Delete(work.At("T"), progress, byHandles);
            seen.Add(result.Errors.Select(e => (e.Path.Replace(work.Root, ""), e.Message.Replace(work.Root, ""))).ToList());
        }

        Assert.Equal(errors, seen[0].Count);
        Assert.Equal(seen[0], seen[1]);
    }

    [Theory]
    [InlineData(UnixFileMode.None)] // cannot be listed, although it is empty
    [InlineData(UnixFileMode.UserWrite | UnixFileMode.UserExecute)] // cannot be listed
    public void A_folder_that_cannot_be_listed_fails_in_the_same_words(UnixFileMode mode)
    {
        if (!Files.CanTestPermissions) return;
        SameErrors(work =>
        {
            Directory.CreateDirectory(work.At("T/locked"));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(work.At("T/locked"), mode);
        });
    }

    [Fact]
    public void Entries_that_cannot_be_read_or_removed_fail_in_the_same_words()
    {
        if (!Files.CanTestPermissions) return;
        foreach (UnixFileMode mode in new[] { UnixFileMode.UserRead, UnixFileMode.UserRead | UnixFileMode.UserExecute })
        {
            SameErrors(work =>
            {
                Files.Write(work.At("T/locked/x"), "x");
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(work.At("T/locked"), mode);
            });
        }
    }

    [Fact]
    public void A_folder_that_is_not_empty_in_the_end_fails_in_the_same_words()
    {
        if (!OperatingSystem.IsLinux()) return;
        SameErrors(
            work => Files.Write(work.At("T/a"), "a"),
            during: (work, path) =>
            {
                if (path == work.At("T/a")) File.WriteAllText(work.At("T/late"), "late");
            });
    }

    [Fact]
    public void A_name_that_is_not_UTF_8_is_left_the_same_way()
    {
        if (!OperatingSystem.IsLinux()) return;
        SameErrors(work =>
        {
            Directory.CreateDirectory(work.At("T"));
            byte[] path = [.. Encoding.UTF8.GetBytes(work.At("T/bad")), 0xFF, 0];
            Assert.Equal(0, MakeFolder(path, 0x1C0));
        });
    }

    [Fact]
    public void A_cancel_closes_what_is_open()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var work = new Work();
        Files.Write(work.At("T/a/b/c/x"), "x");
        Files.Write(work.At("T/a/b/c/y"), "y");
        using var cancel = new CancellationTokenSource();
        var progress = new FileJobProgress
        {
            OnCurrent = path =>
            {
                if (path == work.At("T/a/b/c/x")) cancel.Cancel();
            },
        };

        Assert.True(Delete(work.At("T"), progress, token: cancel.Token).Cancelled);
        Assert.Equal(0, OpenDescriptorsIn(work.Root));
    }

    [Fact]
    public void Only_a_delete_goes_by_folder_handles()
    {
        using var work = new Work();
        var request = new FileJobRequest(FileJobKind.Trash, [work.At("x")], null) { ByFolderHandles = true };

        Assert.Throws<ArgumentException>(() => FileJob.Run(request, new ScriptedHost(), new FileJobProgress(), default));
    }

    [DllImport("libc", EntryPoint = "mkdir", SetLastError = true)]
    private static extern int MakeFolder(byte[] path, uint mode);
}
