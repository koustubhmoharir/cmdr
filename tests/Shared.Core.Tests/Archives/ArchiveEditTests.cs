using System.Text;
using Shared.Core;
using Shared.Core.Tests.Files;

namespace Shared.Core.Tests.Archives;

/// <summary>
/// The changes that wait for a save: what a delete and an add do to the tree that the tab shows, which of them are refused, and the undo
/// and redo of whole states. Nothing is written to the archive here.
/// </summary>
public class ArchiveEditTests
{
    [Fact]
    public void DeletedFile_IsListedUntilTheSave()
    {
        using var work = new Work();
        Build(work);
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);

        int count = document.Delete(["top/a.txt"]);

        Assert.Equal(1, count);
        Assert.True(document.IsDirty);
        Assert.True(document.CanUndo);
        Assert.Equal(ArchiveChange.Deleted, document.Listing.Find("top/a.txt")!.Change);
        Assert.Equal(1, document.Listing.FileCount);
        Assert.Equal(4, document.Listing.TotalSize);
    }

    [Fact]
    public void DeletedFolder_MarksEverythingBelowIt_AndCountsOnlyTheGivenPath()
    {
        using var work = new Work();
        Build(work);
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);

        int count = document.Delete(["top/sub"]);

        Assert.Equal(1, count);
        Assert.Equal(ArchiveChange.Deleted, document.Listing.Find("top/sub")!.Change);
        Assert.Equal(ArchiveChange.Deleted, document.Listing.Find("top/sub/b.txt")!.Change);
        Assert.Equal(ArchiveChange.None, document.Listing.Find("top/a.txt")!.Change);
        Assert.Equal(1, document.Listing.FileCount);
    }

    [Fact]
    public void DeleteOfWhatIsNotThere_IsNotCounted_AndMakesNoUndoStep()
    {
        using var work = new Work();
        Build(work);
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);

        Assert.Equal(0, document.Delete(["top/missing"]));
        Assert.False(document.IsDirty);
        Assert.False(document.CanUndo);

        Assert.Equal(1, document.Delete(["top/a.txt"]));
        Assert.Equal(0, document.Delete(["top/a.txt"]));
        document.Undo();
        Assert.False(document.IsDirty);
        Assert.False(document.CanUndo);
    }

    [Fact]
    public void UndoAndRedo_GoBackAndForthBetweenWholeStates()
    {
        using var work = new Work();
        Build(work);
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);
        document.Delete(["top/a.txt"]);
        document.Delete(["top/sub"]);

        document.Undo();
        Assert.Equal(ArchiveChange.None, document.Listing.Find("top/sub/b.txt")!.Change);
        Assert.Equal(ArchiveChange.Deleted, document.Listing.Find("top/a.txt")!.Change);
        Assert.True(document.CanRedo);

        document.Redo();
        Assert.Equal(ArchiveChange.Deleted, document.Listing.Find("top/sub/b.txt")!.Change);
        Assert.False(document.CanRedo);

        document.Undo();
        document.Undo();
        Assert.False(document.IsDirty);
        Assert.False(document.CanUndo);
    }

    [Fact]
    public void AddedTree_MergesFolders_ReplacesFiles_AndAddsTheRest()
    {
        using var work = new Work();
        Build(work);
        Directory.CreateDirectory(work.At("in/incoming/top/sub"));
        File.WriteAllText(work.At("in/incoming/top/a.txt"), "new alpha");
        File.WriteAllText(work.At("in/incoming/top/sub/d.txt"), "delta");
        Directory.CreateDirectory(work.At("in/incoming/top/empty2"));
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);

        ArchiveAddResult result = document.Add(string.Empty, ArchiveAddition.Read([work.At("in/incoming/top")], default));

        Assert.Equal(2, result.Added);
        Assert.Equal(1, result.Replaced);
        Assert.Empty(result.Refused);
        Assert.Equal(ArchiveChange.Replaced, document.Listing.Find("top/a.txt")!.Change);
        Assert.Equal(ArchiveChange.Added, document.Listing.Find("top/sub/d.txt")!.Change);
        Assert.Equal(ArchiveChange.Added, document.Listing.Find("top/empty2")!.Change);
        Assert.Equal(ArchiveNodeKind.Folder, document.Listing.Find("top")!.Kind);
        Assert.Equal(ArchiveChange.None, document.Listing.Find("top")!.Change);
        Assert.Equal(3, document.Listing.FileCount);
        Assert.Equal("new alpha", Trees.Texts(document.Listing)["top/a.txt"]);
        Assert.Equal("delta", Trees.Texts(document.Listing)["top/sub/d.txt"]);
    }

    [Fact]
    public void FileOverFolder_IsRefused()
    {
        using var work = new Work();
        Build(work);
        Directory.CreateDirectory(work.At("in/clash"));
        File.WriteAllText(work.At("in/clash/sub"), "not a folder");
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);

        ArchiveAddResult result = document.Add("top", ArchiveAddition.Read([work.At("in/clash/sub")], default));

        Assert.Equal(0, result.Added);
        Assert.Single(result.Refused);
        Assert.Contains("replace the folder", result.Refused[0].Message);
        Assert.Equal(ArchiveNodeKind.Folder, document.Listing.Find("top/sub")!.Kind);
        Assert.False(document.CanUndo);
    }

    [Fact]
    public void FolderOverFile_IsRefused_WithWhatIsInIt()
    {
        using var work = new Work();
        Build(work);
        Directory.CreateDirectory(work.At("in/clash/a.txt"));
        File.WriteAllText(work.At("in/clash/a.txt/inner.txt"), "inside");
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);

        ArchiveAddResult result = document.Add("top", ArchiveAddition.Read([work.At("in/clash/a.txt")], default));

        Assert.Equal(0, result.Added);
        Assert.Equal(2, result.Refused.Count);
        Assert.Equal(ArchiveNodeKind.File, document.Listing.Find("top/a.txt")!.Kind);
        Assert.Null(document.Listing.Find("top/a.txt/inner.txt"));
    }

    [Fact]
    public void TheArchiveItself_IsRefused()
    {
        using var work = new Work();
        Build(work);
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);

        ArchiveAddResult result = document.Add(string.Empty, ArchiveAddition.Read([work.At("in/top.zip")], default));

        Assert.Equal(0, result.Added);
        Assert.Single(result.Refused);
        Assert.Contains("is the archive itself", result.Refused[0].Message);
    }

    [Fact]
    public void LinkWithAnAbsoluteTarget_IsRefused_AndALinkInsideIsAdded()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Build(work);
        Directory.CreateDirectory(work.At("in/links"));
        File.CreateSymbolicLink(work.At("in/links/abs"), "/etc/passwd");
        File.CreateSymbolicLink(work.At("in/links/near"), "../a.txt");
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);

        ArchiveAddResult result = document.Add("top", ArchiveAddition.Read([work.At("in/links")], default));

        Assert.Equal(2, result.Added);
        Assert.Single(result.Refused);
        Assert.Contains("points to an absolute path", result.Refused[0].Message);
        Assert.Equal(ArchiveNodeKind.Link, document.Listing.Find("top/links/near")!.Kind);
        Assert.Equal("../a.txt", document.Listing.Find("top/links/near")!.LinkTarget);
    }

    [Fact]
    public void AddedFile_ContentIsReadFromDisk()
    {
        using var work = new Work();
        Build(work);
        File.WriteAllText(work.At("in/fresh.txt"), "from disk");
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);
        document.Add("top", ArchiveAddition.Read([work.At("in/fresh.txt")], default));

        Assert.Equal("from disk", Trees.Texts(document.Listing)["top/fresh.txt"]);
    }

    [Fact]
    public void AddedItem_IsDroppedByDelete_AndNotCountedAsDeleted()
    {
        using var work = new Work();
        Build(work);
        File.WriteAllText(work.At("in/fresh.txt"), "from disk");
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);
        document.Add("top", ArchiveAddition.Read([work.At("in/fresh.txt")], default));

        Assert.Equal(1, document.Delete(["top/fresh.txt"]));

        Assert.Null(document.Listing.Find("top/fresh.txt"));
    }

    [Fact]
    public void AddIntoARemovedFolder_ShowsTheFolderWithoutAChange()
    {
        using var work = new Work();
        Build(work);
        File.WriteAllText(work.At("in/x.txt"), "x");
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);
        document.Delete(["top/sub"]);

        document.Add("top/sub", ArchiveAddition.Read([work.At("in/x.txt")], default));

        Assert.Equal(ArchiveNodeKind.Folder, document.Listing.Find("top/sub")!.Kind);
        Assert.Equal(ArchiveChange.None, document.Listing.Find("top/sub")!.Change);
        Assert.Equal(ArchiveChange.Deleted, document.Listing.Find("top/sub/b.txt")!.Change);
        Assert.Equal(ArchiveChange.Added, document.Listing.Find("top/sub/x.txt")!.Change);
    }

    [Fact]
    public void AddOfNothingUsable_MakesNoUndoStep()
    {
        using var work = new Work();
        Build(work);
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);

        ArchiveAddResult result = document.Add("top", ArchiveAddition.Read([work.At("in/top.zip")], default));

        Assert.Equal(0, result.Added);
        Assert.False(document.CanUndo);
    }

    [Fact]
    public void AddToAFileOrAMissingFolder_IsAnError()
    {
        using var work = new Work();
        Build(work);
        File.WriteAllText(work.At("in/x.txt"), "x");
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);
        ArchiveAddition addition = ArchiveAddition.Read([work.At("in/x.txt")], default);

        Assert.Throws<ArgumentException>(() => document.Add("top/a.txt", addition));
        Assert.Throws<ArgumentException>(() => document.Add("nowhere", addition));
    }

    [Fact]
    public void ReadingAMissingPath_IsFileNotFound()
    {
        using var work = new Work();
        Assert.Throws<FileNotFoundException>(() => ArchiveAddition.Read([work.At("in/gone.txt")], default));
    }

    [Fact]
    public void NameThatTheFormatCannotHold_IsLeftOutOfAZip_ButKeptInATar()
    {
        // A backslash is part of a name on Linux, but a zip reader takes it as a separator, so the zip cannot hold this name.
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Build(work);
        new TarBuilder().File("top/a.txt", "alpha").WriteTo(work.At("in/top.tar"), gzip: false);
        Directory.CreateDirectory(work.At("src"));
        File.WriteAllText(work.At("src/we\\ird.txt"), "x");
        ArchiveAddition addition = ArchiveAddition.Read([work.At("src/we\\ird.txt")], default);

        using ArchiveDocument zip = ArchiveDocument.Open(work.At("in/top.zip"), default);
        ArchiveAddResult refused = zip.Add("top", addition);
        Assert.Equal(0, refused.Added);
        Assert.Single(refused.Refused);
        Assert.Contains("cannot hold", refused.Refused[0].Message);

        using ArchiveDocument tar = ArchiveDocument.Open(work.At("in/top.tar"), default);
        ArchiveAddResult accepted = tar.Add("top", addition);
        Assert.Equal(1, accepted.Added);
        Assert.Empty(accepted.Refused);
    }

    [Fact]
    public void DeletingManyPaths_IsOnePassOverThePaths()
    {
        // Each path used to be compared with every other one, so this many paths took far too long. The bound is generous; the cost was minutes.
        using var work = new Work();
        var builder = new ZipBuilder();
        var paths = new List<string>();
        for (int i = 0; i < 70_000; i++)
        {
            string path = $"many/f{i:00000}.txt";
            builder.File(path, "x");
            paths.Add(path);
        }

        builder.WriteTo(work.At("in/top.zip"));
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        int count = document.Delete(paths);

        clock.Stop();
        Assert.Equal(70_000, count);
        Assert.Equal(ArchiveChange.Deleted, document.Listing.Find("many/f00005.txt")!.Change);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"Delete took {clock.Elapsed}.");
    }

    private static void Build(Work work)
    {
        new ZipBuilder()
            .File("top/a.txt", "alpha")
            .File("top/sub/b.txt", "beta")
            .Dir("top/empty/")
            .WriteTo(work.At("in/top.zip"));
    }
}
