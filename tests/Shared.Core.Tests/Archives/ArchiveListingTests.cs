using System.Text;
using Shared.Core;
using Shared.Core.Tests.Files;

namespace Shared.Core.Tests.Archives;

using Files = Shared.Core.Tests.Files.Files;

/// <summary>
/// The tree that a document shows: the entries of each format, the implicit folders, duplicates, refused entries, the content read through
/// the listing, and the stamp that refuses an archive changed on disk.
/// </summary>
public class ArchiveListingTests
{
    private static readonly DateTimeOffset Stamp = new(2020, 1, 2, 3, 4, 6, TimeSpan.Zero);

    [Fact]
    public void ZipTree_HasItsFoldersAndFiles()
    {
        using var work = new Work();
        new ZipBuilder().File("top/a.txt", "alpha").File("top/sub/b.txt", "beta").Dir("top/empty/").WriteTo(work.At("in/top.zip"));

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);

        Assert.Equal(ArchiveFormat.Zip, document.Format);
        Assert.Equal(ArchiveNodeKind.Folder, document.Listing.Find("top")!.Kind);
        Assert.Equal(ArchiveNodeKind.Folder, document.Listing.Find("top/empty")!.Kind);
        ArchiveNode file = document.Listing.Find("top/sub/b.txt")!;
        Assert.Equal(ArchiveNodeKind.File, file.Kind);
        Assert.Equal("b.txt", file.Name);
        Assert.Equal(4, file.Size);
        Assert.Equal(ArchiveChange.None, file.Change);
        Assert.Equal(new[] { "top/a.txt", "top/sub", "top/empty" }, Paths(document.Listing.Children("top")));
        Assert.Empty(document.Listing.Children("top/a.txt"));
        Assert.Null(document.Listing.Find("missing"));
        Assert.Equal(2, document.Listing.FileCount);
        Assert.Equal(9, document.Listing.TotalSize);
    }

    [Fact]
    public void FindOfTheEmptyPath_IsTheRoot()
    {
        using var work = new Work();
        new ZipBuilder().File("top/a.txt", "alpha").WriteTo(work.At("in/top.zip"));

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.zip"), default);

        ArchiveNode root = document.Listing.Find(string.Empty)!;
        Assert.Equal(ArchiveNodeKind.Folder, root.Kind);
        Assert.Equal(string.Empty, root.Name);
        Assert.Equal(new[] { "top" }, Paths(document.Listing.Children(string.Empty)));
    }

    [Fact]
    public void TarAndTarGzip_ListTheSameTree()
    {
        using var work = new Work();
        // A builder's entries hold their streams, which are read to the end by a write, so each archive gets its own builder.
        static TarBuilder Build() => new TarBuilder().Dir("top/").File("top/a.txt", "alpha").File("top/sub/b.txt", "beta").Dir("top/empty/");
        Build().WriteTo(work.At("in/top.tar"), gzip: false);
        Build().WriteTo(work.At("in/top.tar.gz"), gzip: true);

        using ArchiveDocument plain = ArchiveDocument.Open(work.At("in/top.tar"), default);
        using ArchiveDocument gzip = ArchiveDocument.Open(work.At("in/top.tar.gz"), default);

        Assert.Equal(ArchiveFormat.Tar, plain.Format);
        Assert.Equal(ArchiveFormat.TarGzip, gzip.Format);
        Assert.Equal(Paths(plain.Listing.Below(string.Empty)), Paths(gzip.Listing.Below(string.Empty)));
        Assert.Equal(2, gzip.Listing.FileCount);
        Assert.Equal("beta", ReadText(gzip.Listing, "top/sub/b.txt"));
    }

    [Fact]
    public void ImplicitFolders_ExistInTheTree()
    {
        using var work = new Work();
        new TarBuilder().File("a/b/c.txt", "gamma").WriteTo(work.At("in/deep.tar"), gzip: false);

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/deep.tar"), default);

        Assert.Equal(ArchiveNodeKind.Folder, document.Listing.Find("a")!.Kind);
        Assert.Equal(ArchiveNodeKind.Folder, document.Listing.Find("a/b")!.Kind);
        Assert.Null(document.Listing.Find("a")!.ModifiedUtc);
        Assert.Equal(new[] { "a/b" }, Paths(document.Listing.Children("a")));
    }

    [Fact]
    public void Below_ListsParentsBeforeTheirChildren()
    {
        using var work = new Work();
        new ZipBuilder().File("top/x/y/z.txt", "z").File("top/w.txt", "w").WriteTo(work.At("in/order.zip"));

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/order.zip"), default);

        IReadOnlyList<string> order = Paths(document.Listing.Below("top"));
        Assert.Equal(new[] { "top/x", "top/x/y", "top/x/y/z.txt", "top/w.txt" }, order);
        Assert.Empty(document.Listing.Below("top/w.txt"));
    }

    [Fact]
    public void Below_WalksAVeryDeepArchiveWithoutRecursion()
    {
        using var work = new Work();
        var zip = new ZipBuilder();
        string path = string.Join('/', Enumerable.Repeat("d", 200)) + "/f.txt";
        zip.File(path, "deep");
        zip.WriteTo(work.At("in/deep.zip"));

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/deep.zip"), default);

        Assert.Equal(201, document.Listing.Below(string.Empty).Count());
        Assert.Equal("deep", ReadText(document.Listing, path));
    }

    [Fact]
    public void Duplicates_TheLastEntryCountsAndItsContentIsRead()
    {
        using var work = new Work();
        new ZipBuilder().File("x.txt", "first").File("x.txt", "second").WriteTo(work.At("in/dup.zip"));

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/dup.zip"), default);

        Assert.Single(document.Listing.Children(string.Empty));
        Assert.Equal(1, document.Listing.FileCount);
        Assert.Equal("second", ReadText(document.Listing, "x.txt"));
    }

    [Fact]
    public void DuplicatesInTar_TheLastEntryCountsAndItsContentIsRead()
    {
        using var work = new Work();
        new TarBuilder().File("x.txt", "first").File("x.txt", "second").WriteTo(work.At("in/dup.tar.gz"), gzip: true);

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/dup.tar.gz"), default);

        Assert.Single(document.Listing.Children(string.Empty));
        Assert.Equal("second", ReadText(document.Listing, "x.txt"));
    }

    [Fact]
    public void RefusedEntries_AreReportedAndAbsentFromTheTree()
    {
        using var work = new Work();
        new ZipBuilder()
            .File("top/ok.txt", "ok")
            .File("../evil.txt", "evil")
            .File("/abs.txt", "abs")
            .Raw("top/device", [], unchecked((int)((0x2000u | 0x1A4u) << 16)))
            .WriteTo(work.At("in/refused.zip"));

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/refused.zip"), default);

        Assert.Equal(3, document.Listing.Refused.Count);
        Assert.Contains(document.Listing.Refused, refusal => refusal.Name == "../evil.txt");
        Assert.Contains(document.Listing.Refused, refusal => refusal.Name == "top/device");
        Assert.Null(document.Listing.Find("top/device"));
        Assert.Null(document.Listing.Find("evil.txt"));
        Assert.Equal(1, document.Listing.FileCount);
    }

    [Theory]
    [InlineData("links.7z")]
    [InlineData("links.tar.xz")]
    [InlineData("Rar5.rar")]
    [InlineData("Rar5.solid.rar")]
    public void ContentThroughTheListing_EqualsTheExtractedBytes(string fixture)
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        Extracts.Run(Fixture.Of(fixture), work.At("out"), ArchiveLayout.AsIs);

        using ArchiveDocument document = ArchiveDocument.Open(Fixture.Of(fixture), default);

        ArchiveNode[] files = document.Listing.Below(string.Empty).Where(node => node.Kind == ArchiveNodeKind.File).ToArray();
        Assert.NotEmpty(files);
        foreach (ArchiveNode file in files)
        {
            using Stream content = document.Listing.OpenContent(file.Path, default);
            using var copy = new MemoryStream();
            content.CopyTo(copy);
            Assert.Equal(File.ReadAllBytes(work.At("out/" + file.Path)), copy.ToArray());
        }
    }

    [Fact]
    public void ContentThroughTheListing_OfEveryZipFile()
    {
        using var work = new Work();
        var zip = new ZipBuilder();
        for (int i = 0; i < 20; i++)
        {
            zip.Bytes($"data/file{i}.bin", Files.Pattern(1000 + i * 37));
        }

        zip.WriteTo(work.At("in/many.zip"), compress: true);
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/many.zip"), default);

        for (int i = 0; i < 20; i++)
        {
            using Stream content = document.Listing.OpenContent($"data/file{i}.bin", default);
            using var copy = new MemoryStream();
            content.CopyTo(copy);
            Assert.Equal(Files.Pattern(1000 + i * 37), copy.ToArray());
        }
    }

    [Fact]
    public void HardLink_HasTheContentOfTheFileItCopies()
    {
        using var work = new Work();
        new TarBuilder().File("top/a.txt", "alpha").Hard("top/b.txt", "top/a.txt").WriteTo(work.At("in/hard.tar.gz"), gzip: true);

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/hard.tar.gz"), default);

        ArchiveNode link = document.Listing.Find("top/b.txt")!;
        Assert.Equal(ArchiveNodeKind.File, link.Kind);
        Assert.Equal(2, document.Listing.FileCount);
        Assert.Equal("alpha", ReadText(document.Listing, "top/b.txt"));
        Assert.Equal("alpha", ReadText(document.Listing, "top/a.txt"));
    }

    [Fact]
    public void ChangedOnDisk_IsReportedAndTheContentIsRefused()
    {
        using var work = new Work();
        new ZipBuilder().File("a.txt", "alpha").WriteTo(work.At("in/changing.zip"));
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/changing.zip"), default);
        Assert.False(document.ChangedOnDisk());

        new ZipBuilder().File("a.txt", "a different and longer text").WriteTo(work.At("in/changing.zip"));

        Assert.True(document.ChangedOnDisk());
        ArchiveException error = Assert.Throws<ArchiveException>(() => document.Listing.OpenContent("a.txt", default));
        Assert.Equal("'changing.zip' changed on disk since it was opened. Refresh to read it again.", error.Message);
    }

    [Fact]
    public void ArchiveGone_IsChangedOnDisk()
    {
        using var work = new Work();
        new ZipBuilder().File("a.txt", "alpha").WriteTo(work.At("in/gone.zip"));
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/gone.zip"), default);

        File.Delete(work.At("in/gone.zip"));

        Assert.True(document.ChangedOnDisk());
    }

    [Fact]
    public void DocumentDisposedWhileAContentStreamIsOpen_StillReads()
    {
        using var work = new Work();
        new ZipBuilder().File("a.txt", "still here").WriteTo(work.At("in/open.zip"));
        ArchiveDocument document = ArchiveDocument.Open(work.At("in/open.zip"), default);
        Stream content = document.Listing.OpenContent("a.txt", default);

        document.Dispose();

        using var copy = new MemoryStream();
        content.CopyTo(copy);
        Assert.Equal("still here", Encoding.UTF8.GetString(copy.ToArray()));
        content.Dispose();
        content.Dispose();
        Assert.Throws<ObjectDisposedException>(() => document.Listing.Select(string.Empty, ["a.txt"]));
    }

    [Fact]
    public void ZipMakesNoSpillFolder()
    {
        using var work = new Work();
        new ZipBuilder().File("a.txt", "alpha").WriteTo(work.At("in/plain.zip"));
        Directory.CreateDirectory(work.At("spill"));

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/plain.zip"), default, work.At("spill"));

        Assert.Empty(Directory.EnumerateFileSystemEntries(work.At("spill")));
    }

    [Fact]
    public void CompressedTar_OpensAsItsOwnFormat()
    {
        using ArchiveDocument document = ArchiveDocument.Open(Fixture.Of("two-streams.tar.xz"), default);

        Assert.Equal(ArchiveFormat.TarXz, document.Format);
        Assert.Equal(ArchiveNodeKind.Folder, document.Listing.Find("top")!.Kind);
        Assert.Equal(3, document.Listing.FileCount);
    }

    [Fact]
    public void LargeArchive_IsListedInFull()
    {
        using var work = new Work();
        var zip = new ZipBuilder();
        for (int i = 0; i < 20_000; i++)
        {
            zip.File($"many/f{i}.txt", "x");
        }

        zip.WriteTo(work.At("in/large.zip"));

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/large.zip"), default);

        Assert.Equal(20_000, document.Listing.Children("many").Count);
        Assert.Equal(20_000, document.Listing.FileCount);
    }

    private static IReadOnlyList<string> Paths(IEnumerable<ArchiveNode> nodes) => nodes.Select(node => node.Path).ToArray();

    private static string ReadText(ArchiveListing listing, string path)
    {
        using Stream content = listing.OpenContent(path, default);
        using var copy = new MemoryStream();
        content.CopyTo(copy);
        return Encoding.UTF8.GetString(copy.ToArray());
    }
}
