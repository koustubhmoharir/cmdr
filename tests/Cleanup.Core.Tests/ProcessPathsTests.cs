using Cleanup.Core;
using Shared.Core;

namespace Cleanup.Core.Tests;

/// <summary>The process table, read from a fake proc folder: the links a process has, its maps, and the answers about a path.</summary>
public class ProcessPathsTests
{
    [Fact]
    public void A_folder_that_a_process_uses_or_anything_below_it_is_in_use()
    {
        using var world = new CleanupWorld();
        string cwd = world.Make("tmp/cwdDir");
        string fds = Path.Combine(world.ProcessFolder(100), "fd");
        Directory.CreateDirectory(fds);
        File.CreateSymbolicLink(Path.Combine(world.ProcessFolder(100), "cwd"), cwd);

        var processes = new ProcessPaths(world.Proc);

        Assert.Equal(InUseAnswer.Yes, processes.Check(cwd));
        // The folder a process runs in is in use. A path below that folder is not, since the process does not use it.
        Assert.Equal(InUseAnswer.No, processes.Check(Path.Combine(cwd, "child", "file")));
        // A folder that holds the process's folder is in use: deleting it would remove the folder the process runs in.
        Assert.Equal(InUseAnswer.Yes, processes.Check(Path.GetDirectoryName(cwd)!));
        Assert.Equal(0, processes.UnreadableCount);
    }

    [Fact]
    public void A_deleted_program_or_open_file_is_matched_without_its_deleted_suffix()
    {
        using var world = new CleanupWorld();
        string program = Path.Combine(world.Root, "tmp", "old-tool", "tool.bin");
        string process = world.ProcessFolder(101);
        Directory.CreateDirectory(Path.Combine(process, "fd"));
        File.CreateSymbolicLink(Path.Combine(process, "exe"), program + " (deleted)");
        File.CreateSymbolicLink(Path.Combine(process, "fd", "3"), Path.Combine(world.Root, "tmp", "log.txt") + " (deleted)");
        File.CreateSymbolicLink(Path.Combine(process, "fd", "4"), "socket:[12345]");

        var processes = new ProcessPaths(world.Proc);

        Assert.Equal(InUseAnswer.Yes, processes.Check(program));
        Assert.Equal(InUseAnswer.Yes, processes.Check(Path.Combine(world.Root, "tmp", "log.txt")));
        Assert.Equal(InUseAnswer.No, processes.Check(Path.Combine(world.Root, "tmp", "log.txt.bak")));
    }

    [Fact]
    public void A_mapped_file_whose_path_holds_spaces_is_read_whole()
    {
        using var world = new CleanupWorld();
        string library = Path.Combine(world.Root, "tmp", "with space", "lib.so");
        string process = world.ProcessFolder(102);
        File.WriteAllText(Path.Combine(process, "maps"),
            "7f00-7f01 r-xp 00000000 08:01 42                       " + library + " (deleted)\n" +
            "7f02-7f03 rw-p 00000000 00:00 0                        [heap]\n");

        var processes = new ProcessPaths(world.Proc);

        Assert.Equal(InUseAnswer.Yes, processes.Check(library));
        // The folder that holds a used file is in use; a sibling with a name that starts the same is not.
        Assert.Equal(InUseAnswer.Yes, processes.Check(Path.Combine(world.Root, "tmp", "with space")));
        Assert.Equal(InUseAnswer.No, processes.Check(Path.Combine(world.Root, "tmp", "with space-other")));
    }

    [Fact]
    public void A_missing_process_table_makes_every_answer_unknown()
    {
        using var world = new CleanupWorld();
        string box = world.Make("tmp/box");

        var processes = new ProcessPaths(Path.Combine(world.Root, "no-such-proc"));

        Assert.Equal(InUseAnswer.Unknown, processes.Check(box));
        Assert.Equal(1, processes.UnreadableCount);
    }

    [Fact]
    public void A_process_whose_links_cannot_be_read_is_counted_and_makes_the_answers_unknown()
    {
        Skip.If(TreeUsage.CurrentOwner == "0", "Permissions are not enforced for root.");
        using var world = new CleanupWorld();
        string box = world.Make("tmp/box");
        string process = world.ProcessFolder(103);
        File.SetUnixFileMode(process, UnixFileMode.None);
        try
        {
            var processes = new ProcessPaths(world.Proc);

            Assert.Equal(InUseAnswer.Unknown, processes.Check(Path.Combine(world.Root, "tmp", "other")));
            Assert.Equal(1, processes.UnreadableCount);
            Assert.Equal(InUseAnswer.Unknown, processes.Check(box));
        }
        finally
        {
            File.SetUnixFileMode(process, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void An_unreadable_process_of_another_user_is_counted_and_does_not_block_everything()
    {
        Skip.If(TreeUsage.CurrentOwner == "0", "Permissions are not enforced for root.");
        using var world = new CleanupWorld();
        string process = world.ProcessFolder(104);
        File.SetUnixFileMode(process, UnixFileMode.None);

        var processes = new ProcessPaths(world.Proc, ownerOf: _ => "0");

        Assert.Equal(InUseAnswer.No, processes.Check(Path.Combine(world.Root, "tmp")));
        Assert.Equal(1, processes.OtherUsersCount);
        Assert.Equal(0, processes.UnreadableCount);
    }

    [Fact]
    public void A_process_is_running_when_its_folder_is_in_the_proc_root()
    {
        using var world = new CleanupWorld();
        world.ProcessFolder(4242);
        ICleanupPlatform platform = world.Platform;

        Assert.True(platform.IsProcessRunning(4242));
        Assert.False(platform.IsProcessRunning(4243));
        Assert.False(new LinuxCleanupPlatform(world.Home, world.Temp, Path.Combine(world.Root, "no-proc")).IsProcessRunning(4242));
    }
}
