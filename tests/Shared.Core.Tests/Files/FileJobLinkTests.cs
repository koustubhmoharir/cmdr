using Shared.Core;
using LinkState = Shared.Core.FileIdentity.LinkState;

namespace Shared.Core.Tests.Files;

/// <summary>Hard links among the files that a move takes to another file system, /dev/shm. Linux only.</summary>
[Collection("dev-shm")] // Another class fills /dev/shm, so the classes that use it do not run at the same time.
public class FileJobLinkTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Move_KeepsHardLinks_AcrossFoldersAndSelectedItems(bool batch)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var shm = OtherDevice.Create();
        if (shm is null) return;

        using var work = new Work();
        Files.Write(work.At("one"), "first");
        Files.Write(work.At("tree/sub/pair"), "second"); // two names, so the second has one link once the first is deleted
        Directory.CreateDirectory(work.At("tree/other"));
        TestNative.HardLink(work.At("one"), work.At("tree/sub/two"));
        TestNative.HardLink(work.At("one"), work.At("tree/three"));
        TestNative.HardLink(work.At("one"), work.At("outside"));
        TestNative.HardLink(work.At("tree/sub/pair"), work.At("tree/other/pair"));
        Directory.CreateDirectory(shm.At("dst"));
        var progress = new FileJobProgress();

        FileJobResult result = Job.Move([work.At("one"), work.At("tree")], shm.At("dst"), batch ? new BatchHost() : null, progress);

        Assert.Empty(result.Errors);
        string one = FileIdentity.TryGet(shm.At("dst/one"))!;
        Assert.Equal(one, FileIdentity.TryGet(shm.At("dst/tree/sub/two")));
        Assert.Equal(one, FileIdentity.TryGet(shm.At("dst/tree/three")));
        string pair = FileIdentity.TryGet(shm.At("dst/tree/sub/pair"))!;
        Assert.Equal(pair, FileIdentity.TryGet(shm.At("dst/tree/other/pair")));
        Assert.NotEqual(one, pair);
        Assert.Equal("first", Files.Read(shm.At("dst/tree/three")));
        Assert.Equal("second", Files.Read(shm.At("dst/tree/other/pair")));
        Assert.Equal("first", Files.Read(work.At("outside")));
        Assert.False(Directory.Exists(work.At("tree")));
        Assert.False(Files.HasTempFiles(shm.At("dst")));
        Assert.Equal(progress.BytesTotal, progress.BytesDone);
    }

    [Fact]
    public void Copy_MakesEachNameAFileOfItsOwn()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var work = new Work();
        Files.Write(work.At("src/a"), "text");
        TestNative.HardLink(work.At("src/a"), work.At("src/b"));
        Directory.CreateDirectory(work.At("dst"));

        Assert.Empty(Job.Copy([work.At("src")], work.At("dst")).Errors);

        Assert.NotEqual(FileIdentity.TryGet(work.At("dst/src/a")), FileIdentity.TryGet(work.At("dst/src/b")));
    }

    [Fact]
    public void Move_WhenTheLinkFails_Copies()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var shm = OtherDevice.Create();
        if (shm is null) return;

        using var work = new Work();
        Files.Write(work.At("src/a"), "text");
        TestNative.HardLink(work.At("src/a"), work.At("src/b"));
        Directory.CreateDirectory(shm.At("dst"));
        int asked = 0;

        FileJobResult result;
        FileJobRun.LinkFailure.Value = () => ++asked;
        try
        {
            result = Job.Move([work.At("src")], shm.At("dst"));
        }
        finally
        {
            FileJobRun.LinkFailure.Value = null;
        }

        Assert.Equal(1, asked);
        Assert.Empty(result.Errors);
        Assert.Equal("text", Files.Read(shm.At("dst/src/b")));
        Assert.NotEqual(FileIdentity.TryGet(shm.At("dst/src/a")), FileIdentity.TryGet(shm.At("dst/src/b")));
        Assert.False(Directory.Exists(work.At("src")));
    }

    [Theory]
    [InlineData(false)] // the copy of the first name is replaced
    [InlineData(true)] // the file changes before its second name is moved
    public void Move_WhenTheCopyOrTheFileIsNoLongerTheSame_Copies(bool sourceChanges)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var shm = OtherDevice.Create();
        if (shm is null) return;

        using var work = new Work();
        Files.Write(work.At("src/a"), "text");
        TestNative.HardLink(work.At("src/a"), work.At("src/b"));
        Directory.CreateDirectory(shm.At("dst"));
        var progress = new FileJobProgress
        {
            OnCurrent = path =>
            {
                if (path == work.At("src/b")) File.WriteAllText(sourceChanges ? path : shm.At("dst/src/a"), "something else");
            },
        };

        Assert.Empty(Job.Move([work.At("src")], shm.At("dst"), progress: progress).Errors);

        Assert.Equal(sourceChanges ? "something else" : "text", Files.Read(shm.At("dst/src/b")));
        Assert.Equal(sourceChanges ? "text" : "something else", Files.Read(shm.At("dst/src/a")));
        Assert.NotEqual(FileIdentity.TryGet(shm.At("dst/src/a")), FileIdentity.TryGet(shm.At("dst/src/b")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Move_OntoAnotherNameOfTheSameCopy_LeavesNoTempFile(bool batch)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var shm = OtherDevice.Create();
        if (shm is null) return;

        using var work = new Work();
        Files.Write(work.At("src/a"), "text");
        TestNative.HardLink(work.At("src/a"), work.At("src/b"));
        Directory.CreateDirectory(shm.At("dst"));
        var progress = new FileJobProgress
        {
            // The second name's target is, by then, a link to the first copy.
            OnCurrent = path =>
            {
                if (path == work.At("src/b") && !Files.Exists(shm.At("dst/b"))) TestNative.HardLink(shm.At("dst/a"), shm.At("dst/b"));
            },
        };
        IFileJobHost host = batch
            ? new BatchHost { Answer = b => new(b.Items.ToDictionary(c => c.Source, c => new ConflictDecision(ConflictAction.Overwrite)), Cancel: false) }
            : new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.Overwrite, false) };

        FileJobResult result = Job.Move([work.At("src/a"), work.At("src/b")], shm.At("dst"), host, progress);

        Assert.Empty(result.Errors);
        Assert.Equal(["a", "b"], Files.Names(shm.At("dst")));
        Assert.Equal(FileIdentity.TryGet(shm.At("dst/a")), FileIdentity.TryGet(shm.At("dst/b")));
        Assert.Empty(Files.Names(work.At("src")));
    }

    [Fact]
    public void MovedLinks_FindsAnyLinkCount_AndForgetsAfterTheLastName()
    {
        var links = new FileJobRun.MovedLinks();
        var key = new FileIdentity.FileKey(1, 2, 3, 0, 0); // no birth time
        var first = new LinkState(key, Length: 5, ModifiedSeconds: 7, ModifiedNanoseconds: 9, Links: 3);
        var copy = new FileJobRun.MovedLinks.Placed("copy", first);

        links.Record(first, copy);

        Assert.Equal(copy, links.Find(first with { Links = 1 }));
        Assert.Null(links.Find(first with { Length = 6 }));
        Assert.Null(links.Find(first with { ModifiedNanoseconds = 10 }));
        Assert.Null(links.Find(first with { Key = key with { BornSeconds = 1 } }));

        links.Record(first with { Links = 2 }, copy);
        Assert.Equal(1, links.Count);
        links.Record(first with { Links = 1 }, copy);
        Assert.Equal(0, links.Count);
        Assert.Null(links.Find(first));
    }
}
