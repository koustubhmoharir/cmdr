using Shared.Core;
using Shared.Core.Tests.Files;

namespace Shared.Core.Tests.Archives;

// Inside this namespace the simple name Files would find the namespace Shared.Core.Tests.Files first, so the helper is named here.
using Files = Shared.Core.Tests.Files.Files;

/// <summary>
/// The questions an extract asks through the move: conflicts named by the archive, the answers mapped back, guards, cancels, and the
/// cleanup after a failure. The host is a batch host, as the user's own host is.
/// </summary>
public class ArchiveExtractConflictTests
{
    /// <summary>Answers every item of the batch the same way, keyed by the sources the batch names.</summary>
    private static ConflictResolution Same(ConflictBatch batch, ConflictDecision decision) =>
        new(batch.Items.ToDictionary(item => item.Source, _ => decision), Cancel: false);

    [Fact]
    public void Overwrite_IsAskedWithTheArchiveAsTheSource_AndReplacesTheFile()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        Files.Write(work.At("out/a.txt"), "old");
        new ZipBuilder().File("a.txt", "new").WriteTo(work.At("in/a.zip"));
        var guards = new List<string>();
        var host = new BatchHost
        {
            Answer = batch => Same(batch, new ConflictDecision(ConflictAction.Overwrite)),
            Refuse = (operation, path) => { guards.Add(operation + ":" + path); return null; },
        };

        FileJobResult result = Extracts.Run(work.At("in/a.zip"), work.At("out"), ArchiveLayout.AsIs, host: host);

        Assert.Empty(result.Errors);
        Assert.Equal("new", Files.Read(work.At("out/a.txt")));
        ConflictBatch batch = Assert.Single(host.Batches);
        Assert.Equal(FileJobKind.Extract, batch.Kind);
        FileConflict conflict = Assert.Single(batch.Items);
        Assert.Equal(Path.Join(work.At("in/a.zip"), "a.txt"), conflict.Source);
        Assert.Equal(work.At("out/a.txt"), conflict.Target);
        Assert.DoesNotContain(guards, guard => guard.Contains(".termex-"));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void Skip_LeavesTheFileAndTheArchiveAlone()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        Files.Write(work.At("out/a.txt"), "old");
        new ZipBuilder().File("a.txt", "new").WriteTo(work.At("in/a.zip"));
        var host = new BatchHost { Answer = batch => Same(batch, new ConflictDecision(ConflictAction.Skip)) };

        FileJobResult result = Extracts.Run(work.At("in/a.zip"), work.At("out"), ArchiveLayout.AsIs, host: host);

        Assert.Empty(result.Errors);
        Assert.Equal(1, result.Skipped);
        Assert.Equal(0, result.Done);
        Assert.Equal("old", Files.Read(work.At("out/a.txt")));
        Assert.True(File.Exists(work.At("in/a.zip")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void RenameNew_PlacesTheNewFileUnderTheGivenName()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        Files.Write(work.At("out/a.txt"), "old");
        new ZipBuilder().File("a.txt", "new").WriteTo(work.At("in/a.zip"));
        var host = new BatchHost { Answer = batch => Same(batch, new ConflictDecision(ConflictAction.RenameNew, "a (new).txt")) };

        FileJobResult result = Extracts.Run(work.At("in/a.zip"), work.At("out"), ArchiveLayout.AsIs, host: host);

        Assert.Empty(result.Errors);
        Assert.Equal("old", Files.Read(work.At("out/a.txt")));
        Assert.Equal("new", Files.Read(work.At("out/a (new).txt")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void RenameExisting_MovesTheOldFileAside()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        Files.Write(work.At("out/a.txt"), "old");
        new ZipBuilder().File("a.txt", "new").WriteTo(work.At("in/a.zip"));
        var host = new BatchHost { Answer = batch => Same(batch, new ConflictDecision(ConflictAction.RenameExisting, "old.txt")) };

        FileJobResult result = Extracts.Run(work.At("in/a.zip"), work.At("out"), ArchiveLayout.AsIs, host: host);

        Assert.Empty(result.Errors);
        Assert.Equal("old", Files.Read(work.At("out/old.txt")));
        Assert.Equal("new", Files.Read(work.At("out/a.txt")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void Merge_CombinesTheFoldersAndTheArchiveIsTheSource()
    {
        using var work = new Work();
        Files.Write(work.At("out/foo/x.txt"), "x");
        new ZipBuilder().File("foo/y.txt", "y").WriteTo(work.At("in/foo.zip"));
        var host = new BatchHost { Answer = batch => Same(batch, new ConflictDecision(ConflictAction.Merge)) };

        FileJobResult result = Extracts.Run(work.At("in/foo.zip"), work.At("out"), ArchiveLayout.AsIs, host: host);

        Assert.Empty(result.Errors);
        Assert.Equal("x", Files.Read(work.At("out/foo/x.txt")));
        Assert.Equal("y", Files.Read(work.At("out/foo/y.txt")));
        FileConflict conflict = Assert.Single(Assert.Single(host.Batches).Items);
        Assert.Equal(Path.Join(work.At("in/foo.zip"), "foo"), conflict.Source);
        Extracts.AssertClean(work);
    }

    [Fact]
    public void OverwriteRefusedByTheCaller_LeavesTheFile_AndNamesNoTemporaryFolder()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        Files.Write(work.At("out/a.txt"), "open");
        new ZipBuilder().File("a.txt", "new").WriteTo(work.At("in/a.zip"));
        var host = new BatchHost
        {
            Answer = batch => Same(batch, new ConflictDecision(ConflictAction.Overwrite)),
            Refuse = (operation, path) => operation == "overwrite" ? "It is open in an editor." : null,
        };

        FileJobResult result = Extracts.Run(work.At("in/a.zip"), work.At("out"), ArchiveLayout.AsIs, host: host);

        Assert.Equal("open", Files.Read(work.At("out/a.txt")));
        Assert.Contains(result.Errors, error => error.Message.Contains("cannot be overwritten") || error.Message.Contains("open in an editor"));
        Extracts.AssertNoStagingNames(result);
        Extracts.AssertClean(work);
    }

    [Fact]
    public void CancelAtTheConflict_PlacesNothing_AndRemovesTheTemporaryFolder()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        Files.Write(work.At("out/a.txt"), "old");
        new ZipBuilder().File("a.txt", "new").File("b.txt", "b").WriteTo(work.At("in/cancel.zip"));
        var host = new BatchHost { Answer = _ => new ConflictResolution(new Dictionary<string, ConflictDecision>(), Cancel: true) };

        FileJobResult result = Extracts.Run(work.At("in/cancel.zip"), work.At("out"), ArchiveLayout.AsIs, host: host);

        Assert.True(result.Cancelled);
        Assert.Equal("old", Files.Read(work.At("out/a.txt")));
        Assert.False(File.Exists(work.At("out/b.txt")));
        Assert.Equal(0, result.Done);
        Extracts.AssertClean(work);
    }

    [Fact]
    public void CancelWhileUnpacking_PlacesNothing_AndKeepsTheTarget()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        Files.Write(work.At("out/keep.txt"), "keep");
        new ZipBuilder().Bytes("big.bin", Files.Pattern(1024 * 1024)).WriteTo(work.At("in/big.zip"));
        using var cancel = new CancellationTokenSource();
        var progress = new FileJobProgress { OnBytes = bytes => { if (bytes >= 64 * 1024) cancel.Cancel(); } };

        FileJobResult result = Extracts.Run(work.At("in/big.zip"), work.At("out"), ArchiveLayout.AsIs, progress: progress, token: cancel.Token);

        Assert.True(result.Cancelled);
        Assert.Equal(new[] { "keep.txt" }, Files.Names(work.At("out")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void CancelDuringTheScan_CreatesNothing()
    {
        using var work = new Work();
        new ZipBuilder().File("a/b.txt", "b").WriteTo(work.At("in/scan.zip"));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        FileJobResult result = Extracts.Run(work.At("in/scan.zip"), work.At("out"), ArchiveLayout.AsIs, token: cancel.Token, createDestination: true);

        Assert.True(result.Cancelled);
        Assert.Empty(result.Created);
        Assert.False(Directory.Exists(work.At("out")));
    }

    [Fact]
    public void AFailureAfterTheTargetWasCreated_RemovesTheFoldersThatWereCreated()
    {
        using var work = new Work();
        new ZipBuilder().File("first.txt", "PAYLOAD-ONE").WriteTo(work.At("in/broken.zip"));
        ArchiveBytes.Replace(work.At("in/broken.zip"), "PAYLOAD-ONE", "PAYLOAD-TWO");

        FileJobResult result = Extracts.Run(work.At("in/broken.zip"), work.At("out/new/deeper"), ArchiveLayout.AsIs, createDestination: true);

        Assert.Equal(0, result.Done);
        Assert.NotEmpty(result.Errors);
        Assert.False(Directory.Exists(work.At("out")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void SkippedConflict_LeavesTheArchiveAndNoTemporaryFolder()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        Files.Write(work.At("out/a.txt"), "old");
        new ZipBuilder().File("a.txt", "new").WriteTo(work.At("in/refuse.zip"));
        var host = new BatchHost { Answer = batch => Same(batch, new ConflictDecision(ConflictAction.Skip)) };

        FileJobResult result = Extracts.Run(work.At("in/refuse.zip"), work.At("out"), ArchiveLayout.AsIs, host: host);

        Assert.Equal(1, result.Skipped);
        Assert.Equal("old", Files.Read(work.At("out/a.txt")));
        Extracts.AssertClean(work);
    }
}
