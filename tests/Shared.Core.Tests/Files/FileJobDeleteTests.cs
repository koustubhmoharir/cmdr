using Shared.Core;

namespace Shared.Core.Tests.Files;

/// <summary>
/// Deletes: trees, links, undeletable parts, guards, cancellation. Each test checks the disk afterwards, and runs both by path and by folder
/// handles (<see cref="FileJobRequest.ByFolderHandles"/>), which other systems than Linux ignore.
/// </summary>
public class FileJobDeleteTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteFile_RemovesIt_AndCountsIt(bool byHandles)
    {
        using var work = new Work();
        Files.Write(work.At("a.txt"), "a");
        var progress = new FileJobProgress();

        FileJobResult result = Delete(byHandles, [work.At("a.txt")], progress: progress);

        Assert.Equal(1, result.Done);
        Assert.Empty(result.Errors);
        Assert.False(Files.Exists(work.At("a.txt")));
        Assert.Equal(1, progress.ItemsDone);
        Assert.Null(progress.ItemsTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteTree_RemovesEverything_AndCountsEveryEntry(bool byHandles)
    {
        using var work = new Work();
        Files.Write(work.At("T/a.txt"), "a");
        Files.Write(work.At("T/sub/b.txt"), "b");
        Directory.CreateDirectory(work.At("T/sub/empty"));
        var progress = new FileJobProgress();

        FileJobResult result = Delete(byHandles, [work.At("T")], progress: progress);

        Assert.Equal(1, result.Done);
        Assert.Empty(result.Errors);
        Assert.False(Directory.Exists(work.At("T")));
        Assert.Equal(5, progress.ItemsDone); // a.txt, b.txt, sub/empty, sub, and T
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteLinks_RemoveTheLinks_AndNeverTheirTargets(bool byHandles)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("outside/keep.txt"), "keep");
        Directory.CreateDirectory(work.At("outside/keepdir/inside"));
        Files.Write(work.At("outside/keepdir/inside/deep.txt"), "deep");
        Directory.CreateDirectory(work.At("T"));
        File.CreateSymbolicLink(work.At("T/to-file"), work.At("outside/keep.txt"));
        File.CreateSymbolicLink(work.At("T/to-dir"), work.At("outside/keepdir"));
        File.CreateSymbolicLink(work.At("T/broken"), work.At("missing"));

        FileJobResult result = Delete(byHandles, [work.At("T")]);

        Assert.Equal(1, result.Done);
        Assert.Empty(result.Errors);
        Assert.False(Files.Exists(work.At("T")));
        Assert.Equal("keep", Files.Read(work.At("outside/keep.txt")));
        Assert.Equal("deep", Files.Read(work.At("outside/keepdir/inside/deep.txt")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteLinkItself_LeavesTheTargetFolderAlone(bool byHandles)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("real/x.txt"), "x");
        File.CreateSymbolicLink(work.At("alias"), work.At("real"));

        FileJobResult result = Delete(byHandles, [work.At("alias")]);

        Assert.Equal(1, result.Done);
        Assert.False(Files.Exists(work.At("alias")));
        Assert.Equal("x", Files.Read(work.At("real/x.txt")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteFolderWithAnUndeletableSubfolder_LeavesItAndNamesTheItemThatFailed(bool byHandles)
    {
        if (!Files.CanTestPermissions)
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("T/a.txt"), "a");
        Files.Write(work.At("T/b.txt"), "b");
        Files.Write(work.At("T/locked/x.txt"), "x");
        Files.Write(work.At("T/locked/inner/y.txt"), "y");
        File.SetUnixFileMode(work.At("T/locked"), UnixFileMode.UserRead | UnixFileMode.UserExecute);

        FileJobResult result = Delete(byHandles, [work.At("T")]);

        Assert.Equal(0, result.Done);
        Assert.Equal(0, result.Skipped);
        Assert.Equal(2, result.Errors.Count);
        Assert.Contains(result.Errors, e => e.Path == work.At("T/locked/x.txt"));
        Assert.Contains(result.Errors, e => e.Path == work.At("T/locked/inner"));
        Assert.DoesNotContain(result.Errors, e => e.Path == work.At("T") || e.Path == work.At("T/locked"));
        Assert.False(File.Exists(work.At("T/a.txt")));
        Assert.False(File.Exists(work.At("T/b.txt")));
        Assert.False(File.Exists(work.At("T/locked/inner/y.txt")));
        Assert.Equal("x", Files.Read(work.At("T/locked/x.txt")));
        Assert.True(Directory.Exists(work.At("T/locked/inner")));
        Assert.True(Directory.Exists(work.At("T")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteWhenTheGuardRefuses_NothingIsDeleted(bool byHandles)
    {
        using var work = new Work();
        Files.Write(work.At("T/a.txt"), "a");
        var host = new ScriptedHost { Refuse = (operation, _) => operation == "delete" ? "It is the open project" : null };

        FileJobResult result = Delete(byHandles, [work.At("T")], host);

        Assert.Equal(0, result.Done);
        Assert.Equal("It is the open project", result.Errors[0].Message);
        Assert.Equal(new[] { $"delete:{work.At("T")}" }, host.Guards);
        Assert.Equal("a", Files.Read(work.At("T/a.txt")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteMissingSource_IsAnError(bool byHandles)
    {
        using var work = new Work();

        FileJobResult result = Delete(byHandles, [work.At("nothing")]);

        Assert.Equal(0, result.Done);
        Assert.Contains("does not exist", result.Errors[0].Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteFifo_RemovesIt_WithoutOpeningIt(bool byHandles)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        TestNative.MakeFifo(work.At("pipe"));

        Task<FileJobResult> job = Task.Run(() => Delete(byHandles, [work.At("pipe")]));
        FileJobResult result = await job.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(1, result.Done);
        Assert.False(Files.Exists(work.At("pipe")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteCancelledBetweenItems_LeavesTheRestWhole(bool byHandles)
    {
        using var work = new Work();
        for (int i = 1; i <= 5; i++)
        {
            Files.Write(work.At($"T/f{i}.txt"), $"{i}");
        }

        using var cancel = new CancellationTokenSource();
        var progress = new FileJobProgress
        {
            OnCurrent = path =>
            {
                if (path == work.At("T/f3.txt"))
                {
                    cancel.Cancel();
                }
            },
        };

        FileJobResult result = Delete(byHandles, [work.At("T")], progress: progress, token: cancel.Token);

        // The cancel is raised while f3 is being started, so f3 is deleted whole and the job stops before f4.
        Assert.True(result.Cancelled);
        Assert.False(Files.Exists(work.At("T/f1.txt")));
        Assert.False(Files.Exists(work.At("T/f2.txt")));
        Assert.False(Files.Exists(work.At("T/f3.txt")));
        Assert.Equal("4", Files.Read(work.At("T/f4.txt")));
        Assert.Equal("5", Files.Read(work.At("T/f5.txt")));
        Assert.True(Directory.Exists(work.At("T")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteDeepTree_WithoutRecursion(bool byHandles)
    {
        using var work = new Work();
        const int depth = 1500;
        string deepest = work.At("T");
        for (int i = 0; i < depth; i++)
        {
            deepest = Path.Combine(deepest, "d");
        }

        Files.Write(Path.Combine(deepest, "leaf.txt"), "leaf");

        FileJobResult result = Delete(byHandles, [work.At("T")]);

        Assert.Equal(1, result.Done);
        Assert.Empty(result.Errors);
        Assert.False(Directory.Exists(work.At("T")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteNestedSources_AreDropped_SoAnItemIsNotCountedTwice(bool byHandles)
    {
        using var work = new Work();
        Files.Write(work.At("T/a.txt"), "a");
        Files.Write(work.At("loose.txt"), "l");

        FileJobResult result = Delete(byHandles, [work.At("T"), work.At("T/a.txt"), work.At("loose.txt")]);

        Assert.Equal(2, result.Done);
        Assert.Empty(result.Errors);
        Assert.False(Directory.Exists(work.At("T")));
        Assert.False(File.Exists(work.At("loose.txt")));
    }

    [Fact]
    public void ArgumentsThatDoNotMatchTheKind_AreRejected()
    {
        using var work = new Work();
        var host = new ScriptedHost();
        var progress = new FileJobProgress();

        Assert.Throws<ArgumentException>(() => FileJob.Run(new FileJobRequest(FileJobKind.Copy, [work.Root], null), host, progress, default));
        Assert.Throws<ArgumentException>(() => FileJob.Run(new FileJobRequest(FileJobKind.Delete, [work.Root], work.Root), host, progress, default));
    }

    private static FileJobResult Delete(bool byHandles, string[] sources, IFileJobHost? host = null, FileJobProgress? progress = null,
        CancellationToken token = default) =>
        FileJob.Run(new FileJobRequest(FileJobKind.Delete, sources, null) { ByFolderHandles = byHandles }, host ?? new ScriptedHost(),
            progress ?? new FileJobProgress(), token);
}
