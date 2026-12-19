using System.Runtime.InteropServices;
using Shared.Core;

namespace Shared.Core.Tests.Files;

/// <summary>The walk behind the cleanup scan: what deleting a tree gives back, its times, and what it refuses to enter. Linux only.</summary>
public class TreeUsageTests
{
    // DllImport rather than LibraryImport: the test project does not allow unsafe code.
    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEffectiveUserId();

    [DllImport("libc", EntryPoint = "link", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern int Link(string existing, string added);

    [SkippableFact]
    public void A_missing_path_is_missing_with_nothing_counted()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "The walk is Linux only.");
        using var work = new Work();

        TreeUsageReport report = TreeUsage.Measure(work.At("none"), null, CancellationToken.None);

        Assert.Equal(TreeKind.Missing, report.Kind);
        Assert.Equal(0, report.EntryCount);
        Assert.Null(report.Identity);
        Assert.False(report.Unreadable);
    }

    [SkippableFact]
    public void The_size_of_a_tree_is_the_sum_of_its_entries_and_the_root_is_counted()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "The walk is Linux only.");
        using var work = new Work();
        Directory.CreateDirectory(work.At("tree/sub"));
        File.WriteAllBytes(work.At("tree/sub/a.bin"), new byte[100_000]);
        File.WriteAllBytes(work.At("tree/b.bin"), new byte[5]);

        // The folder's own blocks are counted once, and a folder measured alone includes everything below it.
        Directory.CreateDirectory(work.At("empty"));
        long ownBlocks = Measure(work.At("empty"));
        TreeUsageReport tree = TreeUsage.Measure(work.At("tree"), null, CancellationToken.None);
        long sum = ownBlocks + Measure(work.At("tree/sub")) + Measure(work.At("tree/b.bin"));

        Assert.Equal(TreeKind.Folder, tree.Kind);
        Assert.Equal(sum, tree.AllocatedBytes);
        Assert.Equal(4, tree.EntryCount);
        Assert.True(tree.AllocatedBytes >= 100_000);
        Assert.False(tree.Unreadable);
        Assert.False(tree.OtherDeviceInside);
    }

    [SkippableFact]
    public void A_link_is_counted_as_one_entry_and_its_target_is_not_entered()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "The walk is Linux only.");
        using var work = new Work();
        Directory.CreateDirectory(work.At("outside"));
        File.WriteAllBytes(work.At("outside/big.bin"), new byte[1_000_000]);
        Directory.CreateDirectory(work.At("tree"));
        File.CreateSymbolicLink(work.At("tree/link"), work.At("outside"));

        TreeUsageReport tree = TreeUsage.Measure(work.At("tree"), null, CancellationToken.None);

        Assert.Equal(2, tree.EntryCount);
        Assert.True(tree.AllocatedBytes < 1_000_000);
    }

    [SkippableFact]
    public void A_file_with_a_link_outside_the_tree_gives_back_nothing_and_one_with_every_link_inside_gives_back_once()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "The walk is Linux only.");
        using var work = new Work();
        Directory.CreateDirectory(work.At("tree"));
        Directory.CreateDirectory(work.At("elsewhere"));
        File.WriteAllBytes(work.At("tree/shared.bin"), new byte[200_000]);
        Assert.Equal(0, Link(work.At("tree/shared.bin"), work.At("elsewhere/other.bin")));
        File.WriteAllBytes(work.At("tree/pair-a.bin"), new byte[200_000]);
        Assert.Equal(0, Link(work.At("tree/pair-a.bin"), work.At("tree/pair-b.bin")));

        // The file with a link outside gives back nothing; once that link is gone it gives back its blocks.
        long withOutsideLink = TreeUsage.Measure(work.At("tree"), null, CancellationToken.None).AllocatedBytes;
        File.Delete(work.At("elsewhere/other.bin"));
        TreeUsageReport withoutOutsideLink = TreeUsage.Measure(work.At("tree"), null, CancellationToken.None);
        Assert.Equal(withoutOutsideLink.AllocatedBytes, withOutsideLink + Measure(work.At("tree/shared.bin")));

        // A pair whose links are both in the tree gives back its blocks once, and only when one of them is left does it count.
        long pairCounted = withoutOutsideLink.AllocatedBytes;
        Assert.Equal(4, withoutOutsideLink.EntryCount);
        File.Delete(work.At("tree/pair-b.bin"));
        TreeUsageReport lastLink = TreeUsage.Measure(work.At("tree"), null, CancellationToken.None);
        Assert.Equal(pairCounted, lastLink.AllocatedBytes);
        Assert.Equal(3, lastLink.EntryCount);
    }

    [SkippableFact]
    public void The_times_are_the_newest_over_the_entries_and_over_the_files_only()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "The walk is Linux only.");
        using var work = new Work();
        Directory.CreateDirectory(work.At("tree/folder"));
        File.WriteAllText(work.At("tree/old.txt"), "old");
        File.WriteAllText(work.At("tree/folder/new.txt"), "new");
        var old = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var newer = new DateTime(2021, 6, 7, 8, 9, 10, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(work.At("tree/old.txt"), old);
        File.SetLastWriteTimeUtc(work.At("tree/folder/new.txt"), newer);
        // Folders are set too: a folder's own write time counts, and creating its entries just now would make it the newest.
        var folderTime = new DateTime(2019, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Directory.SetLastWriteTimeUtc(work.At("tree/folder"), folderTime);
        Directory.SetLastWriteTimeUtc(work.At("tree"), folderTime);

        TreeUsageReport tree = TreeUsage.Measure(work.At("tree"), null, CancellationToken.None);

        Assert.Equal(newer, tree.NewestWriteUtc);
        Assert.Equal(newer, tree.NewestFileWriteUtc);
        Assert.NotNull(tree.NewestChangeUtc);
        Assert.True(tree.NewestChangeUtc >= newer);
    }

    [SkippableFact]
    public void A_folder_that_is_only_a_directory_has_no_file_write_time()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "The walk is Linux only.");
        using var work = new Work();
        Directory.CreateDirectory(work.At("empty"));

        TreeUsageReport tree = TreeUsage.Measure(work.At("empty"), null, CancellationToken.None);

        Assert.Null(tree.NewestFileWriteUtc);
        Assert.NotNull(tree.NewestWriteUtc);
    }

    [SkippableFact]
    public void The_callback_sees_the_root_first_and_can_stop_the_walk()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "The walk is Linux only.");
        using var work = new Work();
        Directory.CreateDirectory(work.At("tree/one"));
        Directory.CreateDirectory(work.At("tree/two"));
        var seen = new List<string>();

        TreeUsageReport all = TreeUsage.Measure(work.At("tree"), path => { seen.Add(path); return true; }, CancellationToken.None);
        Assert.Equal(work.At("tree"), seen[0]);
        Assert.Equal(3, seen.Count);
        Assert.False(all.Stopped);

        seen.Clear();
        TreeUsageReport stopped = TreeUsage.Measure(work.At("tree"), path => { seen.Add(path); return false; }, CancellationToken.None);
        Assert.True(stopped.Stopped);
        Assert.Single(seen);
    }

    [SkippableFact]
    public void An_entry_that_vanishes_during_the_walk_is_not_an_error()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "The walk is Linux only.");
        using var work = new Work();
        Directory.CreateDirectory(work.At("tree"));
        File.WriteAllText(work.At("tree/a.txt"), "a");
        File.WriteAllText(work.At("tree/b.txt"), "b");
        string removed = work.At("tree/b.txt");

        TreeUsageReport report = TreeUsage.Measure(work.At("tree"), path =>
        {
            if (path.EndsWith("a.txt", StringComparison.Ordinal) && File.Exists(removed))
            {
                File.Delete(removed);
            }

            return true;
        }, CancellationToken.None);

        Assert.False(report.Unreadable);
        Assert.Equal(TreeKind.Folder, report.Kind);
        Assert.True(report.EntryCount >= 2);
    }

    [SkippableFact]
    public void A_folder_that_cannot_be_read_makes_the_tree_unreadable()
    {
        Skip.IfNot(OperatingSystem.IsLinux() && GetEffectiveUserId() != 0, "Permissions are not enforced for root.");
        using var work = new Work();
        Directory.CreateDirectory(work.At("tree/locked/inside"));
        File.SetUnixFileMode(work.At("tree/locked"), UnixFileMode.None);
        try
        {
            TreeUsageReport report = TreeUsage.Measure(work.At("tree"), null, CancellationToken.None);

            Assert.True(report.Unreadable);
        }
        finally
        {
            File.SetUnixFileMode(work.At("tree/locked"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [SkippableFact]
    public void The_identity_and_device_are_the_ones_of_the_file_identity_form()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "The walk is Linux only.");
        using var work = new Work();
        File.WriteAllText(work.At("file.txt"), "x");

        TreeUsageReport report = TreeUsage.Measure(work.At("file.txt"), null, CancellationToken.None);

        Assert.Equal(TreeKind.File, report.Kind);
        Assert.Equal(FileIdentity.TryGet(work.At("file.txt")), report.Identity);
        Assert.Equal(TreeUsage.DeviceOf(work.At("file.txt")), report.Device);
        Assert.Null(TreeUsage.DeviceOf(work.At("absent")));
    }

    [SkippableFact]
    public void A_cancelled_walk_throws()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "The walk is Linux only.");
        using var work = new Work();
        Directory.CreateDirectory(work.At("tree"));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => TreeUsage.Measure(work.At("tree"), null, cancellation.Token));
    }

    private static long Measure(string path) =>
        TreeUsage.Measure(path, null, CancellationToken.None).AllocatedBytes;
}
