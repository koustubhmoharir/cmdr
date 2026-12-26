using Shared.Core;

namespace Shared.Core.Tests.Files;

public class FileJobBatchTests
{
    private static ConflictResolution Decide(ConflictBatch batch, ConflictAction action) =>
        new(batch.Items.ToDictionary(x => x.Source, _ => new ConflictDecision(action)));

    [Fact]
    public void InitialCancellationChangesNothing()
    {
        using var w = new Work();
        Files.Write(w.At("src/free"), "free"); Files.Write(w.At("src/clash"), "new"); Files.Write(w.At("dst/clash"), "old");
        var host = new BatchHost();
        var result = Job.Copy([w.At("src/free"), w.At("src/clash")], w.At("dst"), host);
        Assert.True(result.Cancelled); Assert.False(File.Exists(w.At("dst/free"))); Assert.Equal("old", Files.Read(w.At("dst/clash")));
        Assert.False(Assert.Single(host.Batches).IsPending);
    }

    [Fact]
    public void MergeCollectsConflictsAndAcceptsPartialAnswers()
    {
        using var w = new Work();
        foreach (string name in new[] { "a", "b" }) { Files.Write(w.At("src/dir/" + name), "new"); Files.Write(w.At("dst/dir/" + name), "old"); }
        Files.Write(w.At("src/dir/free"), "free");
        var host = new BatchHost();
        host.Answer = b =>
        {
            if (!b.IsPending) return Decide(b, ConflictAction.Merge);
            Assert.True(File.Exists(w.At("dst/dir/free")));
            return new(new Dictionary<string, ConflictDecision> { [b.Items[0].Source] = new(ConflictAction.Overwrite) });
        };
        var result = Job.Copy([w.At("src/dir")], w.At("dst"), host);
        Assert.Equal(1, result.Done); Assert.Empty(result.Errors);
        Assert.Equal(new[] { 1, 2, 1 }, host.Batches.Select(x => x.Items.Count));
        Assert.Equal("new", Files.Read(w.At("dst/dir/a"))); Assert.Equal("new", Files.Read(w.At("dst/dir/b")));
    }

    [Fact]
    public void MoveMergeWithSkipKeepsSourcesAndSuccessfulSiblings()
    {
        using var w = new Work();
        Files.Write(w.At("src/dir/sub/conflict"), "new"); Files.Write(w.At("dst/dir/sub/conflict"), "old"); Files.Write(w.At("src/dir/sub/free"), "free");
        var host = new BatchHost { Answer = b => Decide(b, b.IsPending ? ConflictAction.Skip : ConflictAction.Merge) };
        var result = Job.Move([w.At("src/dir")], w.At("dst"), host);
        Assert.Equal(1, result.Skipped); Assert.Empty(result.Errors); Assert.True(File.Exists(w.At("src/dir/sub/conflict")));
        Assert.False(File.Exists(w.At("src/dir/sub/free"))); Assert.Equal("free", Files.Read(w.At("dst/dir/sub/free")));
    }

    [Fact]
    public void MoveMergeRemovesEmptyFoldersAfterDeferredOverwrite()
    {
        using var w = new Work();
        Files.Write(w.At("src/dir/sub/conflict"), "new"); Files.Write(w.At("dst/dir/sub/conflict"), "old");
        var host = new BatchHost { Answer = b => Decide(b, b.IsPending ? ConflictAction.Overwrite : ConflictAction.Merge) };
        var result = Job.Move([w.At("src/dir")], w.At("dst"), host);
        Assert.Equal(1, result.Done); Assert.Empty(result.Errors); Assert.False(Directory.Exists(w.At("src/dir")));
        Assert.Equal("new", Files.Read(w.At("dst/dir/sub/conflict")));
    }

    [Fact]
    public void IncomingDuplicateCanUseReviewedAlternate()
    {
        using var w = new Work();
        Files.Write(w.At("src1/a"), "one"); Files.Write(w.At("src2/a"), "two"); Directory.CreateDirectory(w.At("dst"));
        var host = new BatchHost { Answer = b => new(b.Items.ToDictionary(x => x.Source, _ => new ConflictDecision(ConflictAction.RenameNew, "other"))) };
        var result = Job.Copy([w.At("src1/a"), w.At("src2/a")], w.At("dst"), host);
        Assert.Equal(2, result.Done); Assert.Empty(result.Errors); Assert.True(Assert.Single(host.Batches[0].Items).IncomingCollision);
        Assert.Equal("one", Files.Read(w.At("dst/a"))); Assert.Equal("two", Files.Read(w.At("dst/other")));
    }

    [Fact]
    public void ProtectedTargetCannotBeOverwritten()
    {
        using var w = new Work();
        Files.Write(w.At("src/a"), "new"); Files.Write(w.At("dst/a"), "old");
        var host = new BatchHost { Refuse = (op, _) => op == "overwrite" ? "protected" : null, Answer = b => Decide(b, ConflictAction.Overwrite) };
        var result = Job.Copy([w.At("src/a")], w.At("dst"), host);
        Assert.False(host.Batches[0].Items[0].CanOverwrite); Assert.False(host.Batches[0].Items[0].CanRenameExisting);
        Assert.Single(result.Errors); Assert.Equal("old", Files.Read(w.At("dst/a")));
    }

    [Fact]
    public void ChangedTargetIsAskedAgainBeforeOverwrite()
    {
        using var w = new Work();
        Files.Write(w.At("src/a"), "new"); Files.Write(w.At("dst/a"), "old");
        var host = new BatchHost();
        host.Answer = b => { if (!b.IsPending) Files.Write(w.At("dst/a"), "changed longer"); return Decide(b, b.IsPending ? ConflictAction.Skip : ConflictAction.Overwrite); };
        var result = Job.Copy([w.At("src/a")], w.At("dst"), host);
        Assert.Equal(1, result.Skipped); Assert.Equal(2, host.Batches.Count); Assert.Equal("changed longer", Files.Read(w.At("dst/a")));
    }

    [Fact]
    public void MergeOverwriteChildrenAvoidsNestedPrompt()
    {
        using var w = new Work();
        Files.Write(w.At("src/dir/sub/a"), "new"); Files.Write(w.At("dst/dir/sub/a"), "old");
        var host = new BatchHost { Answer = b => new(b.Items.ToDictionary(x => x.Source, _ => new ConflictDecision(ConflictAction.Merge, OverwriteChildren: true))) };
        var result = Job.Copy([w.At("src/dir")], w.At("dst"), host);
        Assert.Single(host.Batches); Assert.Equal(1, result.Done); Assert.Equal("new", Files.Read(w.At("dst/dir/sub/a")));
    }
    [Fact]
    public void TakenAlternateIsAskedAgainWithoutChangingEitherTarget()
    {
        using var w = new Work();
        Files.Write(w.At("src/a"), "new"); Files.Write(w.At("dst/a"), "old");
        var host = new BatchHost();
        host.Answer = b =>
        {
            if (!b.IsPending) { Files.Write(w.At("dst/alternate"), "racer"); return new(new Dictionary<string, ConflictDecision> { [b.Items[0].Source] = new(ConflictAction.RenameNew, "alternate") }); }
            Assert.Equal(w.At("dst/a"), b.Items[0].Target);
            return Decide(b, ConflictAction.Skip);
        };
        var result = Job.Copy([w.At("src/a")], w.At("dst"), host);
        Assert.Equal(1, result.Skipped); Assert.Equal("old", Files.Read(w.At("dst/a"))); Assert.Equal("racer", Files.Read(w.At("dst/alternate")));
    }

    [Fact]
    public void MoveGuardIsRecheckedAfterDialog()
    {
        using var w = new Work();
        Files.Write(w.At("src/a"), "new"); Files.Write(w.At("dst/a"), "old");
        bool protectedNow = false;
        var host = new BatchHost { Refuse = (op, _) => op == "move" && protectedNow ? "protected" : null };
        host.Answer = b => { protectedNow = true; return Decide(b, ConflictAction.Overwrite); };
        var result = Job.Move([w.At("src/a")], w.At("dst"), host);
        Assert.Single(result.Errors); Assert.Equal("new", Files.Read(w.At("src/a"))); Assert.Equal("old", Files.Read(w.At("dst/a")));
    }

    [Fact]
    public void SameParentRenameMovesToChosenNameAndReportsMapping()
    {
        using var w = new Work();
        Files.Write(w.At("dir/a"), "new"); Files.Write(w.At("dir/b"), "old");
        var host = new BatchHost { Answer = b => Decide(b, ConflictAction.Overwrite) };
        var request = new FileJobRequest(FileJobKind.Move, [w.At("dir/a")], w.At("dir")) { RenameTo = "b" };
        var result = FileJob.Run(request, host, new FileJobProgress(), default);
        Assert.Equal(1, result.Done); Assert.Equal((w.At("dir/a"), w.At("dir/b")), Assert.Single(result.Renamed));
        Assert.False(File.Exists(w.At("dir/a"))); Assert.Equal("new", Files.Read(w.At("dir/b")));
    }

    [Fact]
    public void RenameExistingPreservesBothAndReportsMapping()
    {
        using var w = new Work();
        Files.Write(w.At("src/a"), "new"); Files.Write(w.At("dst/a"), "old");
        var host = new BatchHost { Answer = b => new(b.Items.ToDictionary(x => x.Source, _ => new ConflictDecision(ConflictAction.RenameExisting, "saved"))) };
        var result = Job.Copy([w.At("src/a")], w.At("dst"), host);
        Assert.Equal(1, result.Done); Assert.Equal((w.At("dst/a"), w.At("dst/saved")), Assert.Single(result.Renamed));
        Assert.Equal("old", Files.Read(w.At("dst/saved"))); Assert.Equal("new", Files.Read(w.At("dst/a")));
    }

    [Fact]
    public void RenameNewKeepsChosenNameIfOriginalTargetDisappears()
    {
        using var w = new Work();
        Files.Write(w.At("src/a"), "new"); Files.Write(w.At("dst/a"), "old");
        var host = new BatchHost { Answer = b => { File.Delete(w.At("dst/a")); return new(new Dictionary<string, ConflictDecision> { [b.Items[0].Source] = new(ConflictAction.RenameNew, "alternate") }); } };
        var result = Job.Copy([w.At("src/a")], w.At("dst"), host);
        Assert.Equal(1, result.Done); Assert.False(File.Exists(w.At("dst/a"))); Assert.Equal("new", Files.Read(w.At("dst/alternate")));
    }

    [Fact]
    public void IncomingFolderCollisionCannotMerge()
    {
        using var w = new Work();
        Files.Write(w.At("one/dir/a"), "one"); Files.Write(w.At("two/dir/b"), "two"); Directory.CreateDirectory(w.At("dst"));
        var host = new BatchHost { Answer = b => Decide(b, ConflictAction.Merge) };
        var result = Job.Copy([w.At("one/dir"), w.At("two/dir")], w.At("dst"), host);
        Assert.Single(result.Errors); Assert.Equal("one", Files.Read(w.At("dst/dir/a"))); Assert.False(File.Exists(w.At("dst/dir/b")));
    }

    [Fact]
    public void RepointedDestinationIsNotFollowedAfterReview()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var w = new Work();
        Files.Write(w.At("src/a"), "new"); Files.Write(w.At("dst/a"), "old"); Files.Write(w.At("other/a"), "untouched");
        var host = new BatchHost { Answer = b => { Directory.Move(w.At("dst"), w.At("old-dst")); Directory.CreateSymbolicLink(w.At("dst"), w.At("other")); return Decide(b, ConflictAction.Overwrite); } };
        var result = Job.Copy([w.At("src/a")], w.At("dst"), host);
        Assert.Single(result.Errors); Assert.Equal("untouched", Files.Read(w.At("other/a"))); Assert.Equal("old", Files.Read(w.At("old-dst/a")));
    }

    [Fact]
    public void OverwriteRechecksTargetAfterCopyingTheTemporaryFile()
    {
        using var w = new Work();
        Files.WriteBytes(w.At("src/a"), Files.Pattern(100000)); Files.Write(w.At("dst/a"), "old");
        bool changed = false;
        var progress = new FileJobProgress { OnBytes = _ => { if (!changed) { changed = true; Files.Write(w.At("dst/a"), "changed while copying"); } } };
        var host = new BatchHost { Answer = b => Decide(b, b.IsPending ? ConflictAction.Skip : ConflictAction.Overwrite) };
        var result = Job.Copy([w.At("src/a")], w.At("dst"), host, progress);
        Assert.Equal(1, result.Skipped); Assert.Equal("changed while copying", Files.Read(w.At("dst/a")));
        Assert.Equal(2, host.Batches.Count); Assert.False(Files.HasTempFiles(w.At("dst")));
    }

}
