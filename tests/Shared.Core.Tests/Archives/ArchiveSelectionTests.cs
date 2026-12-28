using Shared.Core;
using Shared.Core.Tests.Files;

namespace Shared.Core.Tests.Archives;

using Files = Shared.Core.Tests.Files.Files;

/// <summary>
/// Copying entries out of an open archive, through the extract job: the names relative to the folder shown, folders with their empty
/// folders, hard links with and without their file, links that stay inside the selection, conflicts and cancels, and the lifetime of the
/// archive's temporary folder.
/// </summary>
public class ArchiveSelectionTests
{
    [Fact]
    public void SingleFile_FromANestedFolder_LandsDirectlyInTheTarget()
    {
        using var work = new Work();
        new ZipBuilder().File("top/sub/a.txt", "alpha").File("top/sub/other.txt", "beta").WriteTo(work.At("in/top.zip"));
        Directory.CreateDirectory(work.At("out"));
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);

        FileJobResult result = Selections.Copy(document, "top/sub", ["top/sub/a.txt"], work.At("out"));

        Assert.Empty(result.Errors);
        Assert.Equal("alpha", Files.Read(work.At("out/a.txt")));
        Assert.False(File.Exists(work.At("out/other.txt")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void Folder_WithItsContentsAndAnEmptyFolder()
    {
        using var work = new Work();
        new ZipBuilder()
            .File("top/dir/x.txt", "x")
            .File("top/dir/sub/y.txt", "y")
            .Dir("top/dir/empty/")
            .File("top/other.txt", "o")
            .WriteTo(work.At("in/top.zip"));
        Directory.CreateDirectory(work.At("out"));
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);

        FileJobResult result = Selections.Copy(document, "top", ["top/dir"], work.At("out"));

        Assert.Empty(result.Errors);
        Assert.Equal("x", Files.Read(work.At("out/dir/x.txt")));
        Assert.Equal("y", Files.Read(work.At("out/dir/sub/y.txt")));
        Assert.True(Directory.Exists(work.At("out/dir/empty")));
        Assert.False(File.Exists(work.At("out/other.txt")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void NestedSelections_AreTakenOnce()
    {
        using var work = new Work();
        new ZipBuilder().File("top/dir/x.txt", "x").File("top/dir/y.txt", "y").WriteTo(work.At("in/top.zip"));
        Directory.CreateDirectory(work.At("out"));
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);

        using (ArchiveSelection selection = document.Listing.Select("top", ["top/dir", "top/dir/x.txt"]))
        {
            Assert.Equal(1, selection.Count);
        }

        FileJobResult result = Selections.Copy(document, "top", ["top/dir", "top/dir/x.txt"], work.At("out"));

        Assert.Empty(result.Errors);
        Assert.Equal("x", Files.Read(work.At("out/dir/x.txt")));
        Assert.Equal("y", Files.Read(work.At("out/dir/y.txt")));
    }

    [Fact]
    public void HardLink_WithItsFile_IsACopyOfIt()
    {
        using var work = new Work();
        new TarBuilder().File("top/a.txt", "alpha").Hard("top/b.txt", "top/a.txt").WriteTo(work.At("in/hard.tar.gz"), gzip: true);
        Directory.CreateDirectory(work.At("out"));
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/hard.tar.gz"), default);

        FileJobResult result = Selections.Copy(document, "top", ["top/a.txt", "top/b.txt"], work.At("out"));

        Assert.Empty(result.Errors);
        Assert.Equal("alpha", Files.Read(work.At("out/b.txt")));
        Assert.False(Files.IsLink(work.At("out/b.txt")));
        // A hard link is a copy of its file, as the design has it, so a change to one does not reach the other.
        File.AppendAllText(work.At("out/a.txt"), "!");
        Assert.Equal("alpha", Files.Read(work.At("out/b.txt")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void HardLink_WithoutItsFile_BecomesAFileWithTheContent()
    {
        using var work = new Work();
        new TarBuilder().File("top/a.txt", "alpha").Hard("top/b.txt", "top/a.txt").WriteTo(work.At("in/hard.tar.gz"), gzip: true);
        Directory.CreateDirectory(work.At("out"));
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/hard.tar.gz"), default);

        FileJobResult result = Selections.Copy(document, "top", ["top/b.txt"], work.At("out"));

        Assert.Empty(result.Errors);
        Assert.Equal("alpha", Files.Read(work.At("out/b.txt")));
        Assert.False(File.Exists(work.At("out/a.txt")));
        Assert.False(Files.IsLink(work.At("out/b.txt")));
    }

    [Fact]
    public void TarGzip_SelectionOfTheWholeTop_EqualsTheWholeExtraction()
    {
        using var work = new Work();
        new TarBuilder().Dir("top/").File("top/a.txt", "alpha").File("top/d/b.txt", "beta").WriteTo(work.At("in/top.tar.gz"), gzip: true);
        Directory.CreateDirectory(work.At("full"));
        Directory.CreateDirectory(work.At("out"));
        Extracts.Run(work.At("in/top.tar.gz"), work.At("full"), ArchiveLayout.AsIs);
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.tar.gz"), default);

        FileJobResult result = Selections.Copy(document, string.Empty, ["top"], work.At("out"));

        Assert.Empty(result.Errors);
        Assert.Equal(SevenZipAndRarArchiveTests.Hashes(work.At("full")), SevenZipAndRarArchiveTests.Hashes(work.At("out")));
    }

    [Fact]
    public void SevenZip_SelectionOfTheWholeTop_EqualsTheWholeExtraction()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("full"));
        Directory.CreateDirectory(work.At("out"));
        Extracts.Run(Fixture.Of("links.7z"), work.At("full"), ArchiveLayout.AsIs);
        using ArchiveDocument document = ArchiveDocument.Open(Fixture.Of("links.7z"), default);

        FileJobResult result = Selections.Copy(document, string.Empty, ["top"], work.At("out"));

        Assert.Empty(result.Errors);
        Assert.Equal(SevenZipAndRarArchiveTests.Hashes(work.At("full")), SevenZipAndRarArchiveTests.Hashes(work.At("out")));
    }

    [Fact]
    public void Conflict_NamesTheArchiveWithTheInnerPath()
    {
        using var work = new Work();
        new ZipBuilder().File("top/x.txt", "alpha").WriteTo(work.At("in/top.zip"));
        Directory.CreateDirectory(work.At("out"));
        Files.Write(work.At("out/x.txt"), "existing");
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);
        var host = new ScriptedHost();

        FileJobResult result = Selections.Copy(document, "top", ["top/x.txt"], work.At("out"), host);

        FileConflict conflict = Assert.Single(host.Conflicts);
        Assert.Equal(Path.Join(work.At("in/top.zip"), "top", "x.txt"), conflict.Source);
        Assert.Equal("existing", Files.Read(work.At("out/x.txt")));
        Assert.Empty(result.Errors);
        Extracts.AssertClean(work);
    }

    [Fact]
    public void Cancel_LeavesNothing()
    {
        using var work = new Work();
        new ZipBuilder().File("top/x.txt", "alpha").File("top/y.txt", "beta").WriteTo(work.At("in/top.zip"));
        Directory.CreateDirectory(work.At("out"));
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        FileJobResult result = Selections.Copy(document, string.Empty, ["top"], work.At("out"), token: cancel.Token);

        Assert.True(result.Cancelled);
        Assert.Empty(Directory.EnumerateFileSystemEntries(work.At("out")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void SelectionIsDisposedByTheRun_AndTheTempFolderGoesWithTheDocument()
    {
        using var work = new Work();
        new TarBuilder().File("top/a.txt", "alpha").WriteTo(work.At("in/top.tar.gz"), gzip: true);
        Directory.CreateDirectory(work.At("out"));
        Directory.CreateDirectory(work.At("spill"));
        ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.tar.gz"), default, work.At("spill"));
        ArchiveSelection selection = document.Listing.Select("top", ["top/a.txt"]);
        var request = new FileJobRequest(FileJobKind.Extract, [document.Path], work.At("out"))
        {
            Extract = new ExtractOptions(ArchiveLayout.AsIs, null) { Selection = selection },
        };

        FileJobResult result = FileJob.Run(request, new ScriptedHost(), new FileJobProgress(), default);

        Assert.Empty(result.Errors);
        Assert.Equal("alpha", Files.Read(work.At("out/a.txt")));
        Assert.Single(Directory.GetDirectories(work.At("spill")));
        document.Dispose();
        Assert.Empty(Directory.EnumerateFileSystemEntries(work.At("spill")));
        Assert.Throws<ObjectDisposedException>(() => selection.Scan(false));
    }

    [Fact]
    public void TempFolderStaysWhileASelectionIsOpen_AfterTheDocumentIsClosed()
    {
        using var work = new Work();
        new TarBuilder().File("top/a.txt", "alpha").WriteTo(work.At("in/top.tar.gz"), gzip: true);
        Directory.CreateDirectory(work.At("spill"));
        ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.tar.gz"), default, work.At("spill"));
        ArchiveSelection selection = document.Listing.Select("top", ["top/a.txt"]);

        document.Dispose();

        Assert.Single(Directory.GetDirectories(work.At("spill")));
        selection.Dispose();
        selection.Dispose();
        Assert.Empty(Directory.EnumerateFileSystemEntries(work.At("spill")));
    }

    [Fact]
    public void SymlinkOutsideTheSelection_IsRefusedAndReported_OneInsideIsKept()
    {
        using var work = new Work();
        new ZipBuilder()
            .File("top/sub/keep.txt", "keep")
            .Link("top/sub/out", "../other.txt")
            .Link("top/sub/in", "keep.txt")
            .File("top/other.txt", "beta")
            .WriteTo(work.At("in/top.zip"));
        Directory.CreateDirectory(work.At("out"));
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);

        FileJobResult result = Selections.Copy(document, "top/sub", ["top/sub/keep.txt", "top/sub/out", "top/sub/in"], work.At("out"));

        Assert.Contains(result.Errors, error => error.Message.Contains("'out'") && error.Message.Contains("points outside the extracted folder"));
        Assert.False(Files.Exists(work.At("out/out")));
        Assert.True(Files.IsLink(work.At("out/in")));
        Assert.Equal("keep", Files.Read(work.At("out/keep.txt")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void SymlinkAlone_IsCopiedWithoutItsTarget()
    {
        using var work = new Work();
        new ZipBuilder().File("lib.so.1", "code").Link("lib.so", "lib.so.1").WriteTo(work.At("in/top.zip"));
        Directory.CreateDirectory(work.At("out"));
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);

        FileJobResult result = Selections.Copy(document, "", ["lib.so"], work.At("out"));

        Assert.Empty(result.Errors);
        Assert.Equal("lib.so.1", new FileInfo(work.At("out/lib.so")).LinkTarget);
        Assert.False(File.Exists(work.At("out/lib.so.1")));
    }

    [Fact]
    public void Scan_CountsWhatTheRunWrites()
    {
        using var work = new Work();
        new ZipBuilder().File("top/dir/x.txt", "xx").File("top/dir/sub/y.txt", "yyy").Dir("top/dir/empty/").WriteTo(work.At("in/top.zip"));
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);

        using ArchiveSelection selection = document.Listing.Select("top", ["top/dir"]);
        ArchiveContents counts = selection.Scan(false);

        Assert.Equal(2, counts.FileCount);
        Assert.Equal(5, counts.TotalSize);
        Assert.Equal(2, counts.ItemCount);
        Assert.Empty(counts.Refused);
    }

    [Fact]
    public void PathsOutsideTheBaseFolder_AreRefused_AndTheDocumentStillWorks()
    {
        using var work = new Work();
        new ZipBuilder().File("top/sub/a.txt", "alpha").File("top/b.txt", "beta").WriteTo(work.At("in/top.zip"));
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);

        Assert.Throws<ArgumentException>(() => document.Listing.Select("top/sub", ["top/b.txt"]));
        Assert.Throws<ArgumentException>(() => document.Listing.Select("top", ["top/missing.txt"]));
        Assert.Equal("alpha", ReadFirst(document, "top/sub/a.txt"));
    }

    [Fact]
    public void AddedFile_IsCopiedOutWithTheFolderThatHoldsIt()
    {
        using var work = new Work();
        new ZipBuilder().File("top/a.txt", "alpha").WriteTo(work.At("in/top.zip"));
        Directory.CreateDirectory(work.At("src"));
        File.WriteAllText(work.At("src/new.txt"), "fresh");
        Directory.CreateDirectory(work.At("out"));
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);
        document.Add("top", ArchiveAddition.Read([work.At("src/new.txt")], default));

        FileJobResult result = Selections.Copy(document, "top", ["top/new.txt"], work.At("out"));

        Assert.Empty(result.Errors);
        Assert.Equal("fresh", Files.Read(work.At("out/new.txt")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void OnlyAddedFiles_AreReadWithoutAPassOverTheArchive()
    {
        using var work = new Work();
        new ZipBuilder().File("top/a.txt", "alpha").WriteTo(work.At("in/top.zip"));
        Directory.CreateDirectory(work.At("src"));
        File.WriteAllText(work.At("src/new.txt"), "fresh");
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);
        document.Add("top", ArchiveAddition.Read([work.At("src/new.txt")], default));
        using ArchiveSelection selection = document.Listing.Select("top", ["top/new.txt"]);
        File.WriteAllText(work.At("in/top.zip"), "not an archive any more");

        using IArchiveReader reader = selection.OpenReader(default);
        ArchiveEntry? entry = reader.Next();

        Assert.Equal("new.txt", entry!.RawName);
        using var copy = new MemoryStream();
        reader.Content.CopyTo(copy);
        Assert.Equal("fresh", System.Text.Encoding.UTF8.GetString(copy.ToArray()));
        Assert.Null(reader.Next());
    }

    [Fact]
    public void AddedFile_ChangedSizeSinceItWasSelected_FailsNamingIt()
    {
        using var work = new Work();
        new ZipBuilder().File("top/a.txt", "alpha").WriteTo(work.At("in/top.zip"));
        Directory.CreateDirectory(work.At("src"));
        File.WriteAllText(work.At("src/new.txt"), "fresh");
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);
        document.Add("top", ArchiveAddition.Read([work.At("src/new.txt")], default));
        using ArchiveSelection selection = document.Listing.Select("top", ["top/new.txt"]);
        File.WriteAllText(work.At("src/new.txt"), "a longer text than the selection saw");

        using IArchiveReader reader = selection.OpenReader(default);
        ArchiveException error = Assert.Throws<ArchiveException>(() => reader.Next());

        Assert.Contains("new.txt", error.Message);
    }

    private static string ReadFirst(ArchiveDocument document, string path)
    {
        using Stream content = document.Listing.OpenContent(path, default);
        using var copy = new MemoryStream();
        content.CopyTo(copy);
        return System.Text.Encoding.UTF8.GetString(copy.ToArray());
    }
}
