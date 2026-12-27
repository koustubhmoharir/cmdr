using Shared.Core;

namespace Shared.Core.Tests.Files;

/// <summary>
/// Moves within one file system (renames) and across file systems (copy, then remove the source). The cross-device tests use /dev/shm and
/// return early where it is not another file system.
/// </summary>
[Collection("dev-shm")] // One test fills /dev/shm, so the classes that use it do not run at the same time.
public class FileJobMoveTests
{
    [Fact]
    public void MoveFile_SameDevice_IsARename_AndKeepsTheSourceFileIdentity()
    {
        using var work = new Work();
        string source = work.At("src/a.txt");
        Files.Write(source, "moved");
        Directory.CreateDirectory(work.At("dst"));
        string? identity = FileIdentity.TryGet(source);

        FileJobResult result = Job.Move([source], work.At("dst"));

        Assert.Equal(1, result.Done);
        Assert.Empty(result.Errors);
        Assert.Equal(new[] { work.At("dst/a.txt") }, result.Created);
        Assert.False(Files.Exists(source));
        Assert.Equal("moved", Files.Read(work.At("dst/a.txt")));
        Assert.Equal(identity, FileIdentity.TryGet(work.At("dst/a.txt")));
    }

    [Fact]
    public void MoveFolder_SameDevice_MovesEverythingInIt()
    {
        using var work = new Work();
        Files.Write(work.At("src/tree/a.txt"), "a");
        Files.Write(work.At("src/tree/sub/b.txt"), "b");
        Directory.CreateDirectory(work.At("dst"));

        FileJobResult result = Job.Move([work.At("src/tree")], work.At("dst"));

        Assert.Equal(1, result.Done);
        Assert.Empty(result.Errors);
        Assert.False(Directory.Exists(work.At("src/tree")));
        Assert.Equal("a", Files.Read(work.At("dst/tree/a.txt")));
        Assert.Equal("b", Files.Read(work.At("dst/tree/sub/b.txt")));
    }

    [Fact]
    public void MoveIntoTheFolderItIsAlreadyIn_IsAnError_AndNothingIsDone()
    {
        using var work = new Work();
        Files.Write(work.At("W/a.txt"), "a");
        var host = new ScriptedHost();

        FileJobResult result = Job.Move([work.At("W/a.txt")], work.At("W"), host);

        Assert.Equal(0, result.Done);
        Assert.Single(result.Errors);
        Assert.Contains("already in", result.Errors[0].Message);
        Assert.Equal("a", Files.Read(work.At("W/a.txt")));
        Assert.Empty(host.Conflicts);
    }

    [Fact]
    public void MoveFolderIntoItself_IsRefused()
    {
        using var work = new Work();
        Files.Write(work.At("A/a.txt"), "a");
        Directory.CreateDirectory(work.At("A/sub"));

        FileJobResult result = Job.Move([work.At("A")], work.At("A/sub"));

        Assert.Equal(0, result.Done);
        Assert.Contains("into itself", result.Errors[0].Message);
        Assert.Equal("a", Files.Read(work.At("A/a.txt")));
        Assert.False(Directory.Exists(work.At("A/sub/A")));
    }

    [Fact]
    public void MoveWhenTheGuardRefuses_NothingIsMoved()
    {
        using var work = new Work();
        Files.Write(work.At("src/a.txt"), "a");
        Directory.CreateDirectory(work.At("dst"));
        var host = new ScriptedHost { Refuse = (_, _) => "Open in an editor" };

        FileJobResult result = Job.Move([work.At("src/a.txt")], work.At("dst"), host);

        Assert.Equal(0, result.Done);
        Assert.Equal("Open in an editor", result.Errors[0].Message);
        Assert.Equal(new[] { $"move:{work.At("src/a.txt")}" }, host.Guards);
        Assert.Equal("a", Files.Read(work.At("src/a.txt")));
        Assert.False(File.Exists(work.At("dst/a.txt")));
    }

    [Fact]
    public void MoveMerge_WithASkip_LeavesTheSkippedSourceAndItsFolder()
    {
        using var work = new Work();
        Files.Write(work.At("src/dir/a.txt"), "source a");
        Files.Write(work.At("src/dir/b.txt"), "source b");
        Files.Write(work.At("dst/dir/a.txt"), "target a");
        var host = new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.Skip, false) };

        FileJobResult result = Job.Move([work.At("src/dir")], work.At("dst"), host);

        Assert.Equal(0, result.Done);
        Assert.Equal(1, result.Skipped);
        Assert.Empty(result.Errors);
        Assert.Equal("source a", Files.Read(work.At("src/dir/a.txt")));
        Assert.Equal("target a", Files.Read(work.At("dst/dir/a.txt")));
        Assert.Equal("source b", Files.Read(work.At("dst/dir/b.txt")));
        Assert.False(File.Exists(work.At("src/dir/b.txt")));
        Assert.True(Directory.Exists(work.At("src/dir")));
    }

    [Fact]
    public void MoveMerge_WithoutConflicts_RemovesTheEmptySourceFolder()
    {
        using var work = new Work();
        Files.Write(work.At("src/dir/a.txt"), "a");
        Files.Write(work.At("dst/dir/other.txt"), "other");
        Directory.CreateDirectory(work.At("src/dir/empty"));
        var host = new ScriptedHost();

        FileJobResult result = Job.Move([work.At("src/dir")], work.At("dst"), host);

        Assert.Equal(1, result.Done);
        Assert.Empty(host.Conflicts);
        Assert.False(Directory.Exists(work.At("src/dir")));
        Assert.Equal("a", Files.Read(work.At("dst/dir/a.txt")));
        Assert.Equal("other", Files.Read(work.At("dst/dir/other.txt")));
        Assert.True(Directory.Exists(work.At("dst/dir/empty")));
    }

    [Fact]
    public void MoveWithOverwrite_ReplacesTheTarget_AndTheSourceIsGone()
    {
        using var work = new Work();
        Files.Write(work.At("src/a.txt"), "new");
        Files.Write(work.At("dst/a.txt"), "old");
        var host = new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.Overwrite, false) };

        FileJobResult result = Job.Move([work.At("src/a.txt")], work.At("dst"), host);

        Assert.Equal(1, result.Done);
        Assert.False(File.Exists(work.At("src/a.txt")));
        Assert.Equal("new", Files.Read(work.At("dst/a.txt")));
        Assert.Single(host.Conflicts);
    }

    [Fact]
    public void MoveWithOverwriteRefusedByTheGuard_KeepsBothSides()
    {
        using var work = new Work();
        Files.Write(work.At("src/a.txt"), "new");
        Files.Write(work.At("dst/a.txt"), "old");
        var host = new ScriptedHost
        {
            Answer = _ => new ConflictAnswer(ConflictChoice.Overwrite, false),
            Refuse = (operation, _) => operation == "overwrite" ? "The target is open" : null,
        };

        FileJobResult result = Job.Move([work.At("src/a.txt")], work.At("dst"), host);

        Assert.Equal(0, result.Done);
        Assert.Equal("The target is open", result.Errors[0].Message);
        Assert.Equal("new", Files.Read(work.At("src/a.txt")));
        Assert.Equal("old", Files.Read(work.At("dst/a.txt")));
    }

    [Fact]
    public void MoveOfAHardLinkedFile_OntoItsOwnOtherName_CannotOverwrite()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("src/a.txt"), "same");
        Directory.CreateDirectory(work.At("dst"));
        TestNative.HardLink(work.At("src/a.txt"), work.At("dst/a.txt"));
        var host = new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.Overwrite, false) };

        FileJobResult result = Job.Move([work.At("src/a.txt")], work.At("dst"), host);

        Assert.False(host.Conflicts[0].CanOverwrite);
        Assert.Equal(0, result.Done);
        Assert.Equal("same", Files.Read(work.At("src/a.txt")));
        Assert.Equal("same", Files.Read(work.At("dst/a.txt")));
    }

    [Fact]
    public void MoveOfALink_MovesTheLink_AndNotItsTarget()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("outside/target.txt"), "target");
        Directory.CreateDirectory(work.At("src"));
        File.CreateSymbolicLink(work.At("src/link"), work.At("outside/target.txt"));
        Directory.CreateDirectory(work.At("dst"));

        FileJobResult result = Job.Move([work.At("src/link")], work.At("dst"));

        Assert.Equal(1, result.Done);
        Assert.False(Files.Exists(work.At("src/link")));
        Assert.Equal(work.At("outside/target.txt"), new FileInfo(work.At("dst/link")).LinkTarget);
        Assert.Equal("target", Files.Read(work.At("outside/target.txt")));
    }

    [Fact]
    public async Task MoveOfAFifo_SameDevice_IsRenamed_WithoutOpeningIt()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Directory.CreateDirectory(work.At("src"));
        TestNative.MakeFifo(work.At("src/pipe"));
        Directory.CreateDirectory(work.At("dst"));

        Task<FileJobResult> job = Task.Run(() => Job.Move([work.At("src/pipe")], work.At("dst")));
        FileJobResult result = await job.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(1, result.Done);
        Assert.False(Files.Exists(work.At("src/pipe")));
        Assert.True(Files.Exists(work.At("dst/pipe")));
    }

    [Fact]
    public void Move_SameDevice_DoesNotCountTheWork()
    {
        using var work = new Work();
        Files.Write(work.At("src/a.txt"), "a");
        Directory.CreateDirectory(work.At("dst"));
        var progress = new FileJobProgress();

        Job.Move([work.At("src/a.txt")], work.At("dst"), progress: progress);

        Assert.Null(progress.ItemsTotal);
        Assert.Null(progress.BytesTotal);
    }

    [Fact]
    public void MoveAcrossFileSystems_File_IsCopiedThenRemoved()
    {
        using var shm = OtherDevice.Create();
        if (shm is null)
        {
            return;
        }

        using var work = new Work();
        byte[] content = Files.Pattern(200_000);
        Files.WriteBytes(work.At("src/big.bin"), content);
        Directory.CreateDirectory(shm.At("dst"));
        var progress = new FileJobProgress();

        FileJobResult result = Job.Move([work.At("src/big.bin")], shm.At("dst"), progress: progress);

        Assert.Equal(1, result.Done);
        Assert.Empty(result.Errors);
        Assert.False(File.Exists(work.At("src/big.bin")));
        Assert.Equal(content, File.ReadAllBytes(shm.At("dst/big.bin")));
        Assert.Equal(1, progress.ItemsTotal);
        Assert.Equal(200_000, progress.BytesTotal);
        Assert.Equal(200_000, progress.BytesDone);
        Assert.False(Files.HasTempFiles(shm.At("dst")));
    }

    [Fact]
    public void MoveAcrossFileSystems_CancelledBetweenItems_EveryFileIsCompleteInOneOrBothPlaces()
    {
        using var shm = OtherDevice.Create();
        if (shm is null)
        {
            return;
        }

        using var work = new Work();
        var content = new Dictionary<string, byte[]>();
        for (int i = 1; i <= 5; i++)
        {
            byte[] bytes = Files.Pattern(1000 * i);
            content[$"f{i}.bin"] = bytes;
            Files.WriteBytes(work.At($"src/tree/f{i}.bin"), bytes);
        }

        Directory.CreateDirectory(shm.At("dst"));
        using var cancel = new CancellationTokenSource();
        var progress = new FileJobProgress
        {
            OnCurrent = path =>
            {
                if (path == work.At("src/tree/f3.bin"))
                {
                    cancel.Cancel();
                }
            },
        };

        FileJobResult result = Job.Move([work.At("src/tree")], shm.At("dst"), progress: progress, token: cancel.Token);

        Assert.True(result.Cancelled);
        Assert.Equal(0, result.Done);
        foreach ((string name, byte[] bytes) in content)
        {
            string here = work.At("src/tree/" + name);
            string there = shm.At("dst/tree/" + name);
            bool inSource = File.Exists(here);
            bool inTarget = File.Exists(there);
            Assert.True(inSource || inTarget, $"{name} is in neither place.");
            if (inSource)
            {
                Assert.Equal(bytes, File.ReadAllBytes(here));
            }

            if (inTarget)
            {
                Assert.Equal(bytes, File.ReadAllBytes(there));
            }
        }

        // The first two were moved before the cancel, the rest were not reached.
        Assert.False(File.Exists(work.At("src/tree/f1.bin")));
        Assert.False(File.Exists(work.At("src/tree/f2.bin")));
        Assert.True(File.Exists(work.At("src/tree/f3.bin")));
        Assert.True(File.Exists(work.At("src/tree/f5.bin")));
        Assert.False(Files.HasTempFiles(shm.At("dst")));
    }

    [Fact]
    public void MoveAcrossFileSystems_CancelledInTheMiddleOfAFile_LeavesTheSourceWhole()
    {
        using var shm = OtherDevice.Create();
        if (shm is null)
        {
            return;
        }

        using var work = new Work();
        byte[] content = Files.Pattern(4 * 1024 * 1024);
        Files.WriteBytes(work.At("src/big.bin"), content);
        Directory.CreateDirectory(shm.At("dst"));
        using var cancel = new CancellationTokenSource();
        var progress = new FileJobProgress { OnBytes = bytes => { if (bytes >= 1024 * 1024) cancel.Cancel(); } };

        FileJobResult result = Job.Move([work.At("src/big.bin")], shm.At("dst"), progress: progress, token: cancel.Token);

        Assert.True(result.Cancelled);
        Assert.Equal(content, File.ReadAllBytes(work.At("src/big.bin")));
        Assert.False(File.Exists(shm.At("dst/big.bin")));
        Assert.False(Files.HasTempFiles(shm.At("dst")));
    }

    [Fact]
    public void MoveAcrossFileSystems_FolderWithASkip_KeepsTheSkippedFileAndTheFolder()
    {
        using var shm = OtherDevice.Create();
        if (shm is null)
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("src/tree/f1.txt"), "one");
        Files.Write(work.At("src/tree/f2.txt"), "two");
        Files.Write(work.At("src/tree/f3.txt"), "three");
        Files.Write(shm.At("dst/tree/f2.txt"), "existing");
        var host = new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.Skip, false) };

        FileJobResult result = Job.Move([work.At("src/tree")], shm.At("dst"), host);

        Assert.Equal(0, result.Done);
        Assert.Equal(1, result.Skipped);
        Assert.Empty(result.Errors);
        Assert.Equal("two", Files.Read(work.At("src/tree/f2.txt")));
        Assert.Equal("existing", Files.Read(shm.At("dst/tree/f2.txt")));
        Assert.Equal("one", Files.Read(shm.At("dst/tree/f1.txt")));
        Assert.Equal("three", Files.Read(shm.At("dst/tree/f3.txt")));
        Assert.False(File.Exists(work.At("src/tree/f1.txt")));
        Assert.False(File.Exists(work.At("src/tree/f3.txt")));
        Assert.True(Directory.Exists(work.At("src/tree")));
    }

    [Fact]
    public void MoveAcrossFileSystems_WhenTheSourceCannotBeRemoved_SaysItWasCopiedAndKeepsBoth()
    {
        if (!Files.CanTestPermissions)
        {
            return;
        }

        using var shm = OtherDevice.Create();
        if (shm is null)
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("src/tree/a.txt"), "a");
        File.SetUnixFileMode(work.At("src/tree"), UnixFileMode.UserRead | UnixFileMode.UserExecute);
        Directory.CreateDirectory(shm.At("dst"));

        FileJobResult result = Job.Move([work.At("src/tree")], shm.At("dst"));

        Assert.Equal(0, result.Done);
        Assert.Single(result.Errors);
        Assert.Contains("copied", result.Errors[0].Message);
        Assert.Contains("not removed", result.Errors[0].Message);
        Assert.Equal("a", Files.Read(shm.At("dst/tree/a.txt")));
        Assert.Equal("a", Files.Read(work.At("src/tree/a.txt")));
    }

    [Fact]
    public async Task MoveAcrossFileSystems_Fifo_IsRefused_AndTheFifoStays()
    {
        using var shm = OtherDevice.Create();
        if (shm is null)
        {
            return;
        }

        using var work = new Work();
        Directory.CreateDirectory(work.At("src"));
        TestNative.MakeFifo(work.At("src/pipe"));
        Directory.CreateDirectory(shm.At("dst"));

        Task<FileJobResult> job = Task.Run(() => Job.Move([work.At("src/pipe")], shm.At("dst")));
        FileJobResult result = await job.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(0, result.Done);
        Assert.Single(result.Errors);
        Assert.True(Files.Exists(work.At("src/pipe")));
        Assert.False(Files.Exists(shm.At("dst/pipe")));
    }
}
