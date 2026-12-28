using Shared.Core;

namespace Shared.Core.Tests.Files;

/// <summary>
/// Copies: content, modes, times, links, trees and names, and the copies that are refused, stopped, or left in a safe state. Each test
/// checks both sides on disk.
/// </summary>
[Collection("dev-shm")] // One test fills /dev/shm, so the classes that use it do not run at the same time.
public class FileJobCopyTests
{
    [Fact]
    public void CopyFile_WritesTheContent_AndKeepsTheSource()
    {
        using var work = new Work();
        string source = work.At("src/a.txt");
        Files.Write(source, "hello");
        string target = work.At("dst");
        Directory.CreateDirectory(target);

        var host = new ScriptedHost();
        FileJobResult result = Job.Copy([source], target, host);

        Assert.Equal(1, result.Done);
        Assert.Equal(0, result.Skipped);
        Assert.Empty(result.Errors);
        Assert.False(result.Cancelled);
        Assert.Equal(new[] { work.At("dst/a.txt") }, result.Created);
        Assert.Equal("hello", Files.Read(work.At("dst/a.txt")));
        Assert.Equal("hello", Files.Read(source));
        Assert.Empty(host.Conflicts);
        Assert.False(Files.HasTempFiles(target));
    }

    [Fact]
    public void CopyFile_KeepsTheModifiedTime_AndDropsSetuid()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        string source = work.At("src/tool");
        Files.Write(source, "#!/bin/sh\n");
        File.SetUnixFileMode(source, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.SetUser | UnixFileMode.GroupRead);
        var when = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(source, when);
        Directory.CreateDirectory(work.At("dst"));

        FileJobResult result = Job.Copy([source], work.At("dst"));

        Assert.Equal(1, result.Done);
        string target = work.At("dst/tool");
        Assert.Equal(when, File.GetLastWriteTimeUtc(target));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead, File.GetUnixFileMode(target));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.SetUser | UnixFileMode.GroupRead, File.GetUnixFileMode(source));
    }

    [Fact]
    public void CopyFile_WhenItChangesWhileItIsRead_IsAnError_AndLeavesNoTarget()
    {
        using var work = new Work();
        string source = work.At("src/a.bin");
        Files.WriteBytes(source, Files.Pattern(200_000));
        Directory.CreateDirectory(work.At("dst"));
        var progress = new FileJobProgress();
        bool changed = false;
        progress.OnBytes = _ =>
        {
            if (!changed)
            {
                changed = true;
                using FileStream append = new(source, FileMode.Append, FileAccess.Write);
                append.WriteByte(1);
            }
        };

        FileJobResult result = Job.Copy([source], work.At("dst"), progress: progress);

        Assert.Equal(0, result.Done);
        Assert.Single(result.Errors);

        // On Windows the copy holds the source open with CopyFileEx, so the append above fails first and the message differs.
        if (!OperatingSystem.IsWindows())
        {
            Assert.Contains("changed while it was being copied", result.Errors[0].Message);
        }

        Assert.False(File.Exists(work.At("dst/a.bin")));
        Assert.False(Files.HasTempFiles(work.At("dst")));
    }

    [Fact]
    public void CopyFile_CancelledInTheMiddleOfALargeFile_LeavesNoTempFile_NoTarget_AndTheSourceIntact()
    {
        using var work = new Work();
        string source = work.At("src/big.bin");
        byte[] original = Files.Pattern(8 * 1024 * 1024);
        Files.WriteBytes(source, original);
        Directory.CreateDirectory(work.At("dst"));
        using var cancel = new CancellationTokenSource();
        var progress = new FileJobProgress();
        progress.OnBytes = bytes =>
        {
            if (bytes >= 1024 * 1024)
            {
                cancel.Cancel();
            }
        };

        FileJobResult result = Job.Copy([source], work.At("dst"), progress: progress, token: cancel.Token);

        Assert.True(result.Cancelled);
        Assert.Equal(0, result.Done);
        Assert.Empty(result.Errors);
        Assert.False(Files.Exists(work.At("dst/big.bin")));
        Assert.False(Files.HasTempFiles(work.At("dst")));
        Assert.Equal(original, File.ReadAllBytes(source));
    }

    [Fact]
    public void CopyFile_WhenTheNameIsTakenDuringTheCopy_AsksAgain_AndKeepsBoth()
    {
        using var work = new Work();
        string source = work.At("src/a.txt");
        Files.Write(source, "content");
        string target = work.At("dst");
        Directory.CreateDirectory(target);
        var progress = new FileJobProgress();
        progress.OnBytes = _ =>
        {
            if (!File.Exists(work.At("dst/a.txt")))
            {
                Files.Write(work.At("dst/a.txt"), "theirs");
            }
        };
        var host = new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.KeepBoth, false) };

        FileJobResult result = Job.Copy([source], target, host, progress);

        Assert.Equal(1, result.Done);
        Assert.Single(host.Conflicts);
        Assert.True(host.Conflicts[0].CanOverwrite);
        Assert.Equal("theirs", Files.Read(work.At("dst/a.txt")));
        Assert.Equal("content", Files.Read(work.At("dst/a (2).txt")));
        Assert.False(Files.HasTempFiles(target));
    }

    [Fact]
    public void CopyFolder_CopiesTheWholeTree()
    {
        using var work = new Work();
        Files.Write(work.At("src/tree/one.txt"), "1");
        Files.WriteBytes(work.At("src/tree/sub/deep/two.bin"), Files.Pattern(300_000));
        Directory.CreateDirectory(work.At("src/tree/empty"));
        Directory.CreateDirectory(work.At("dst"));

        FileJobResult result = Job.Copy([work.At("src/tree")], work.At("dst"));

        Assert.Equal(1, result.Done);
        Assert.Empty(result.Errors);
        Assert.Equal("1", Files.Read(work.At("dst/tree/one.txt")));
        Assert.Equal(Files.Pattern(300_000), File.ReadAllBytes(work.At("dst/tree/sub/deep/two.bin")));
        Assert.True(Directory.Exists(work.At("dst/tree/empty")));
        Assert.Equal("1", Files.Read(work.At("src/tree/one.txt")));
        Assert.False(Files.HasTempFiles(work.At("dst")));
    }

    [Fact]
    public void CopyFolder_FromAReadOnlyFolder_FillsItAndSetsItsModeAndTimeLast()
    {
        if (!Files.CanTestPermissions)
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("src/ro/inside.txt"), "x");
        string source = work.At("src/ro");
        var when = new DateTime(2019, 6, 7, 8, 9, 10, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(work.At("src/ro/inside.txt"), when);
        File.SetUnixFileMode(source, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        Directory.SetLastWriteTimeUtc(source, when);
        Directory.CreateDirectory(work.At("dst"));

        FileJobResult result = Job.Copy([source], work.At("dst"));

        Assert.Equal(1, result.Done);
        Assert.Empty(result.Errors);
        Assert.Equal("x", Files.Read(work.At("dst/ro/inside.txt")));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserExecute, File.GetUnixFileMode(work.At("dst/ro")));
        Assert.Equal(when, Directory.GetLastWriteTimeUtc(work.At("dst/ro")));
        Assert.Equal(when, File.GetLastWriteTimeUtc(work.At("dst/ro/inside.txt")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CopyFolder_IntoASetgidFolder_KeepsTheInheritedSetgid_ButNotTheSources(bool batch)
    {
        if (!Files.CanTestPermissions)
        {
            return;
        }

        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute;
        using var work = new Work();
        Files.Write(work.At("src/tree/sub/inside.txt"), "x");
        File.SetUnixFileMode(work.At("src/tree/sub"), mode);
        File.SetUnixFileMode(work.At("src/tree"), mode | UnixFileMode.SetGroup);
        Directory.CreateDirectory(work.At("shared"));
        File.SetUnixFileMode(work.At("shared"), mode | UnixFileMode.SetGroup);
        Directory.CreateDirectory(work.At("plain"));

        foreach (string destination in new[] { "shared", "plain" })
        {
            IFileJobHost host = batch ? new BatchHost() : new ScriptedHost();
            FileJobResult result = Job.Copy([work.At("src/tree")], work.At(destination), host);

            Assert.Empty(result.Errors);
            UnixFileMode expected = destination == "shared" ? mode | UnixFileMode.SetGroup : mode;
            Assert.Equal(expected, File.GetUnixFileMode(work.At(destination + "/tree")));
            Assert.Equal(expected, File.GetUnixFileMode(work.At(destination + "/tree/sub")));
        }
    }

    [Fact]
    public void CopyFolder_IntoItsOwnParent_TakesAFreeName_WithoutAsking()
    {
        using var work = new Work();
        Files.Write(work.At("W/A/a.txt"), "a");
        var host = new ScriptedHost();

        FileJobResult result = Job.Copy([work.At("W/A")], work.At("W"), host);

        Assert.Equal(1, result.Done);
        Assert.Empty(host.Conflicts);
        Assert.Equal(new[] { work.At("W/A (2)") }, result.Created);
        Assert.Equal("a", Files.Read(work.At("W/A (2)/a.txt")));
        Assert.Equal("a", Files.Read(work.At("W/A/a.txt")));
    }

    [Fact]
    public void CopyFile_IntoItsOwnFolder_TakesAFreeName_WithoutAsking()
    {
        using var work = new Work();
        Files.Write(work.At("W/a.txt"), "a");
        var host = new ScriptedHost();

        FileJobResult result = Job.Copy([work.At("W/a.txt")], work.At("W"), host);

        Assert.Equal(1, result.Done);
        Assert.Empty(host.Conflicts);
        Assert.Equal("a", Files.Read(work.At("W/a (2).txt")));
        Assert.Equal("a", Files.Read(work.At("W/a.txt")));
    }

    [Fact]
    public void CopyFile_IntoItsOwnFolderThroughALink_TakesAFreeName()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("W/a.txt"), "a");
        File.CreateSymbolicLink(work.At("alias"), work.At("W"));
        var host = new ScriptedHost();

        FileJobResult result = Job.Copy([work.At("W/a.txt")], work.At("alias"), host);

        Assert.Equal(1, result.Done);
        Assert.Empty(host.Conflicts);
        Assert.Equal("a", Files.Read(work.At("W/a (2).txt")));
    }

    [Fact]
    public void CopyFolder_IntoItself_IsRefused()
    {
        using var work = new Work();
        Files.Write(work.At("A/a.txt"), "a");
        Directory.CreateDirectory(work.At("A/sub"));

        FileJobResult result = Job.Copy([work.At("A")], work.At("A/sub"));

        Assert.Equal(0, result.Done);
        Assert.Single(result.Errors);
        Assert.Contains("into itself", result.Errors[0].Message);
        Assert.False(Directory.Exists(work.At("A/sub/A")));
        Assert.Equal("a", Files.Read(work.At("A/a.txt")));
    }

    [Fact]
    public void CopyFolder_IntoItselfThroughALink_IsRefused()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("A/a.txt"), "a");
        Directory.CreateDirectory(work.At("A/sub"));
        File.CreateSymbolicLink(work.At("alias"), work.At("A"));

        FileJobResult result = Job.Copy([work.At("A")], work.At("alias/sub"));

        Assert.Equal(0, result.Done);
        Assert.Single(result.Errors);
        Assert.False(Directory.Exists(work.At("A/sub/A")));
        Assert.Equal("a", Files.Read(work.At("A/a.txt")));
    }

    [Fact]
    public void CopyLink_IsCopiedAsALink_WithTheSameTargetText_AndKeepsItsOwnTime()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("S/real.txt"), "real");
        Directory.CreateDirectory(work.At("S/folder"));
        File.CreateSymbolicLink(work.At("S/rel"), "real.txt");
        File.CreateSymbolicLink(work.At("S/dirlink"), "folder");
        File.CreateSymbolicLink(work.At("S/broken"), "nowhere/at/all");
        var when = new DateTime(2018, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        Files.SetLinkTime(work.At("S/rel"), when);
        Directory.CreateDirectory(work.At("dst"));

        FileJobResult result = Job.Copy([work.At("S/rel"), work.At("S/dirlink"), work.At("S/broken")], work.At("dst"));

        Assert.Equal(3, result.Done);
        Assert.Empty(result.Errors);
        Assert.Equal("real.txt", new FileInfo(work.At("dst/rel")).LinkTarget);
        Assert.Equal("folder", new FileInfo(work.At("dst/dirlink")).LinkTarget);
        Assert.Equal("nowhere/at/all", new FileInfo(work.At("dst/broken")).LinkTarget);
        Assert.Equal(when, new FileInfo(work.At("dst/rel")).LastWriteTimeUtc);
        Assert.Equal("real", Files.Read(work.At("S/real.txt")));
        Assert.Equal("real.txt", new FileInfo(work.At("S/rel")).LinkTarget);
    }

    [Fact]
    public void CopyFolder_ContainingLinks_CopiesThemAsLinks_AndDoesNotFollowThem()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("outside/precious.txt"), "precious");
        Directory.CreateDirectory(work.At("T"));
        File.CreateSymbolicLink(work.At("T/to-outside"), work.At("outside"));
        Directory.CreateDirectory(work.At("dst"));

        FileJobResult result = Job.Copy([work.At("T")], work.At("dst"));

        Assert.Equal(1, result.Done);
        Assert.Empty(result.Errors);
        Assert.Equal(work.At("outside"), new FileInfo(work.At("dst/T/to-outside")).LinkTarget);
        Assert.Equal("precious", Files.Read(work.At("outside/precious.txt")));
    }

    [Fact]
    public async Task CopyFile_FromAFifo_IsRefused_AndTheFifoIsNeverOpened()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        string fifo = work.At("src/pipe");
        Directory.CreateDirectory(work.At("src"));
        TestNative.MakeFifo(fifo);
        Directory.CreateDirectory(work.At("dst"));

        // A blocked open would never return, so the job runs on another thread and the wait has a limit: a hang fails the test.
        Task<FileJobResult> job = Task.Run(() => Job.Copy([fifo], work.At("dst")));
        FileJobResult result = await job.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(0, result.Done);
        Assert.Single(result.Errors);
        Assert.Contains("FIFO", result.Errors[0].Message);
        Assert.False(Files.Exists(work.At("dst/pipe")));
        Assert.True(Files.Exists(fifo));
    }

    [Fact]
    public void CopyFile_Unreadable_IsAnError_AndTheOthersAreCopied()
    {
        if (!Files.CanTestPermissions)
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("src/locked.txt"), "secret");
        File.SetUnixFileMode(work.At("src/locked.txt"), UnixFileMode.None);
        Files.Write(work.At("src/open.txt"), "open");
        Directory.CreateDirectory(work.At("dst"));

        FileJobResult result = Job.Copy([work.At("src/locked.txt"), work.At("src/open.txt")], work.At("dst"));

        Assert.Equal(1, result.Done);
        Assert.Single(result.Errors);
        Assert.Equal(work.At("src/locked.txt"), result.Errors[0].Path);
        Assert.False(Files.Exists(work.At("dst/locked.txt")));
        Assert.Equal("open", Files.Read(work.At("dst/open.txt")));
        Assert.False(Files.HasTempFiles(work.At("dst")));
    }

    [Fact]
    public void CopyFolder_WithAnUnreadableFolderInside_RecordsItAndCopiesTheRest()
    {
        if (!Files.CanTestPermissions)
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("T/ok.txt"), "ok");
        Files.Write(work.At("T/locked/x.txt"), "x");
        File.SetUnixFileMode(work.At("T/locked"), UnixFileMode.None);
        Directory.CreateDirectory(work.At("dst"));

        FileJobResult result = Job.Copy([work.At("T")], work.At("dst"));

        Assert.Equal(0, result.Done);
        Assert.Equal(0, result.Skipped);
        Assert.Contains(result.Errors, e => e.Path == work.At("T/locked"));
        Assert.Equal("ok", Files.Read(work.At("dst/T/ok.txt")));
        Assert.False(Files.Exists(work.At("dst/T/locked/x.txt")));
    }

    [Fact]
    public void MissingSource_IsAnError_AndTheRestGoOn()
    {
        using var work = new Work();
        Files.Write(work.At("src/here.txt"), "here");
        Directory.CreateDirectory(work.At("dst"));

        FileJobResult result = Job.Copy([work.At("src/gone.txt"), work.At("src/here.txt")], work.At("dst"));

        Assert.Equal(1, result.Done);
        Assert.Single(result.Errors);
        Assert.Equal(work.At("src/gone.txt"), result.Errors[0].Path);
        Assert.Contains("does not exist", result.Errors[0].Message);
        Assert.Equal("here", Files.Read(work.At("dst/here.txt")));
    }

    [Fact]
    public void RootIsRefused_AndNothingIsCopied()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("dst"));
        string root = Path.GetPathRoot(work.Root)!;

        FileJobResult result = Job.Copy([root], work.At("dst"));

        Assert.Equal(0, result.Done);
        Assert.Single(result.Errors);
        Assert.Contains("root", result.Errors[0].Message);
        Assert.Empty(Files.Names(work.At("dst")));
    }

    [Fact]
    public void DestinationThatIsNotAFolder_IsAnError_AndNothingIsCopied()
    {
        using var work = new Work();
        Files.Write(work.At("src/a.txt"), "a");
        Files.Write(work.At("notes.txt"), "not a folder");

        FileJobResult result = Job.Copy([work.At("src/a.txt")], work.At("notes.txt"));

        Assert.Equal(0, result.Done);
        Assert.Single(result.Errors);
        Assert.Equal("not a folder", Files.Read(work.At("notes.txt")));
    }

    [Fact]
    public void SourcesInsideAnotherFolderSource_AreDropped_AndRepeatedSourcesAreCopiedOnce()
    {
        using var work = new Work();
        Files.Write(work.At("A/sub/f.txt"), "f");
        Files.Write(work.At("A/g.txt"), "g");
        Files.Write(work.At("loose.txt"), "l");
        Directory.CreateDirectory(work.At("dst"));

        FileJobResult result = Job.Copy([work.At("A"), work.At("A/sub/f.txt"), work.At("loose.txt"), work.At("loose.txt")], work.At("dst"));

        Assert.Equal(2, result.Done);
        Assert.Empty(result.Errors);
        Assert.Equal(2, result.Created.Count);
        Assert.Equal("f", Files.Read(work.At("dst/A/sub/f.txt")));
        Assert.Equal(new[] { "A", "loose.txt" }, Files.Names(work.At("dst")));
        Assert.Equal(new[] { "g.txt", "sub" }, Files.Names(work.At("dst/A")));
    }

    [Fact]
    public void NamesWithNewlinesAndUnicode_AreCopiedUnchanged()
    {
        if (OperatingSystem.IsWindows())
        {
            // Windows does not allow a newline or a tab in a file or folder name.
            return;
        }

        using var work = new Work();
        string fileName = "line\nbreak ünï 日本.txt";
        string folderName = "dir\twith tab é";
        Files.Write(work.At("src/" + fileName), "text");
        Files.Write(work.At("src/" + folderName + "/inner.txt"), "inner");
        Directory.CreateDirectory(work.At("dst"));

        FileJobResult result = Job.Copy([work.At("src/" + fileName), work.At("src/" + folderName)], work.At("dst"));

        Assert.Equal(2, result.Done);
        Assert.Empty(result.Errors);
        Assert.Equal("text", Files.Read(work.At("dst/" + fileName)));
        Assert.Equal("inner", Files.Read(work.At("dst/" + folderName + "/inner.txt")));
    }

    [Fact]
    public void DeepTree_IsCopied_WithoutRecursion()
    {
        using var work = new Work();
        const int depth = 1500;
        string deepest = work.At("src/top");
        for (int i = 0; i < depth; i++)
        {
            deepest = Path.Combine(deepest, "d");
        }

        Files.Write(Path.Combine(deepest, "leaf.txt"), "leaf");
        Directory.CreateDirectory(work.At("dst"));

        FileJobResult result = Job.Copy([work.At("src/top")], work.At("dst"));

        Assert.Equal(1, result.Done);
        Assert.Empty(result.Errors);
        string copied = work.At("dst/top");
        for (int i = 0; i < depth; i++)
        {
            copied = Path.Combine(copied, "d");
        }

        Assert.Equal("leaf", Files.Read(Path.Combine(copied, "leaf.txt")));
    }

    [Fact]
    public void Copy_WithDiskFull_StopsTheJob_AndLeavesNoTempFile()
    {
        using var shm = OtherDevice.Create();
        if (shm is null)
        {
            return;
        }

        long free = new DriveInfo("/dev/shm").AvailableFreeSpace;
        using var work = new Work();
        string big = work.At("src/big.bin");
        Files.WriteBytes(big, new byte[free + 4 * 1024 * 1024]);
        Files.Write(work.At("src/after.txt"), "after");
        string destination = shm.At("dst");
        Directory.CreateDirectory(destination);

        FileJobResult result = Job.Copy([big, work.At("src/after.txt")], destination);

        Assert.Equal(0, result.Done);
        Assert.False(result.Cancelled);
        Assert.Contains(result.Errors, e => e.Path == big && e.Message.Contains("disk is full"));
        Assert.DoesNotContain(result.Errors, e => e.Path == work.At("src/after.txt"));
        Assert.False(Files.Exists(Path.Combine(destination, "after.txt")));
        Assert.False(Files.Exists(Path.Combine(destination, "big.bin")));
        Assert.False(Files.HasTempFiles(destination));
    }

    [Fact]
    public void CopyOverwrite_RefusedByTheGuard_KeepsTheOldTarget_AndTheSource()
    {
        using var work = new Work();
        Files.Write(work.At("src/a.txt"), "new");
        Files.Write(work.At("dst/a.txt"), "old");
        var host = new ScriptedHost
        {
            Answer = _ => new ConflictAnswer(ConflictChoice.Overwrite, false),
            Refuse = (operation, _) => operation == "overwrite" ? "Locked by the user" : null,
        };

        FileJobResult result = Job.Copy([work.At("src/a.txt")], work.At("dst"), host);

        Assert.Equal(0, result.Done);
        Assert.Equal("Locked by the user", result.Errors[0].Message);
        Assert.Equal(new[] { $"overwrite:{work.At("dst/a.txt")}" }, host.Guards);
        Assert.Equal("old", Files.Read(work.At("dst/a.txt")));
        Assert.Equal("new", Files.Read(work.At("src/a.txt")));
        Assert.False(Files.HasTempFiles(work.At("dst")));
    }
}
