using System.Formats.Tar;
using System.Text;
using Shared.Core;
using Shared.Core.Tests.Files;

namespace Shared.Core.Tests.Archives;

/// <summary>A save for a test that only follows the bytes that are written, and not the check after them.</summary>
internal static class WritingProgress
{
    public static ArchiveSaveResult Run(this ArchiveSave save, Action<long, long>? progress, CancellationToken token) =>
        save.Run(
            value =>
            {
                if (!value.Checking)
                {
                    progress?.Invoke(value.Done, value.Total);
                }
            },
            token);
}

/// <summary>
/// Saving a tar and a tar.gz: the same kinds of change as for zip, the entries that are kept keep their blocks, a hard link to a dropped file
/// becomes a file with its old content, and the end of the tar is always written.
/// </summary>
public class ArchiveSaveTarTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryKindOfChange_IsWrittenAndReadBack(bool gzip)
    {
        using var work = new Work();
        string archive = work.At(gzip ? "in/top.tar.gz" : "in/top.tar");
        Base().WriteTo(archive, gzip);
        Directory.CreateDirectory(work.At("src/fresh"));
        File.WriteAllText(work.At("src/fresh/n.txt"), "new");
        File.WriteAllText(work.At("src/a.txt"), "replaced");
        using ArchiveDocument document = ArchiveDocument.Open(archive, default, work.At("spill"));
        document.Delete(["top/sub"]);
        document.Add("top", ArchiveAddition.Read([work.At("src/a.txt"), work.At("src/fresh")], default));

        Saves.Now(document);

        using ArchiveDocument reopened = ArchiveDocument.Open(archive, default, work.At("spill"));
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["top/a.txt"] = "replaced",
                ["top/keep/k.txt"] = "kept",
                ["top/fresh/n.txt"] = "new",
            },
            Trees.Texts(reopened.Listing));
        Assert.Equal(ArchiveNodeKind.Folder, reopened.Listing.Find("top/empty")!.Kind);
        Assert.Null(reopened.Listing.Find("top/sub"));
        document.Dispose();
        reopened.Dispose();
        Assert.Empty(Directory.GetFileSystemEntries(work.At("spill")));
        if (!gzip)
        {
            Assert.Equal(0, ExternalTool.Run("tar", "-tf", archive) ?? 0);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeletingEverything_WritesTheTwoEndBlocks(bool gzip)
    {
        using var work = new Work();
        string archive = work.At(gzip ? "in/all.tar.gz" : "in/all.tar");
        Base().WriteTo(archive, gzip);
        using ArchiveDocument document = ArchiveDocument.Open(archive, default, work.At("spill"));
        document.Delete(["top"]);

        Saves.Now(document);

        using ArchiveDocument reopened = ArchiveDocument.Open(archive, default, work.At("spill"));
        Assert.Empty(Trees.Lines(reopened.Listing));
        byte[] bytes = gzip ? Unpacked(archive) : File.ReadAllBytes(archive);
        Assert.True(bytes.Length >= 1024);
        Assert.All(bytes.AsSpan(bytes.Length - 1024).ToArray(), b => Assert.Equal(0, b));
    }

    [Fact]
    public void TarGz_ReportsTheCompressionThenTheCheckOnceAndMakesNoPlainTar()
    {
        using var work = new Work();
        string archive = work.At("in/big.tar.gz");
        new TarBuilder().Bytes("a.bin", Noise(300_000, 1)).Bytes("b.bin", Noise(300_000, 2)).File("drop.txt", "drop").WriteTo(archive, gzip: true);
        Directory.CreateDirectory(work.At("src"));
        File.WriteAllBytes(work.At("src/c.bin"), Noise(300_000, 3));
        using ArchiveDocument document = ArchiveDocument.Open(archive, default, work.At("spill"));
        document.Delete(["drop.txt"]);
        document.Add(string.Empty, ArchiveAddition.Read([work.At("src/c.bin")], default));
        var reports = new List<ArchiveSaveProgress>();
        var besideTheNewFile = new HashSet<string>();
        int entriesAtTheCheck = 0;

        using ArchiveSave save = document.BeginSave();
        using ArchiveSaveResult result = save.Run(
            value =>
            {
                reports.Add(value);
                string[] written = Directory.GetFiles(work.At("spill"), "new-archive.tar.gz", SearchOption.AllDirectories);
                foreach (string file in Directory.GetFiles(Path.GetDirectoryName(Assert.Single(written))!))
                {
                    besideTheNewFile.Add(Path.GetFileName(file));
                }

                if (value.Checking)
                {
                    // The new file is complete when the check is reported, so it reads to its end.
                    using var tar = new TarReader(new MemoryStream(Unpacked(written[0])));
                    while (tar.GetNextEntry() is not null)
                    {
                        entriesAtTheCheck++;
                    }
                }
            },
            default);

        Assert.Equal(["lock", "new-archive.tar.gz"], besideTheNewFile.Order(StringComparer.Ordinal));
        Assert.Equal(3, entriesAtTheCheck);
        Assert.True(reports[^1].Checking);
        ArchiveSaveProgress[] writing = reports.SkipLast(1).ToArray();
        Assert.All(writing, value => Assert.False(value.Checking));
        Assert.True(writing.Length > 3);
        Assert.Single(writing.Select(value => value.Total).Distinct());
        Assert.All(writing.Zip(writing.Skip(1)), pair => Assert.True(pair.First.Done < pair.Second.Done));
        Assert.Equal(writing[^1].Total, writing[^1].Done);
    }

    [Fact]
    public void TarGz_CancelDuringTheCompression_KeepsTheOldArchive() => Cancelled(value => !value.Checking);

    [Fact]
    public void TarGz_CancelDuringTheCheck_KeepsTheOldArchive() => Cancelled(value => value.Checking);

    private static void Cancelled(Func<ArchiveSaveProgress, bool> when)
    {
        using var work = new Work();
        string archive = work.At("in/big.tar.gz");
        new TarBuilder().Bytes("a.bin", Noise(300_000, 1)).File("drop.txt", "drop").WriteTo(archive, gzip: true);
        byte[] before = File.ReadAllBytes(archive);
        using ArchiveDocument document = ArchiveDocument.Open(archive, default, work.At("spill"));
        document.Delete(["drop.txt"]);
        using var cancel = new CancellationTokenSource();

        using ArchiveSave save = document.BeginSave();
        Assert.ThrowsAny<OperationCanceledException>(() => save.Run(
            value =>
            {
                if (when(value))
                {
                    cancel.Cancel();
                }
            },
            cancel.Token));

        Assert.Equal(before, File.ReadAllBytes(archive));
        // Only the folder of the opened archive is left.
        Assert.Single(Directory.GetDirectories(work.At("spill")));
        Assert.True(document.IsDirty);
    }

    // Content that does not compress, so that it takes several reads and writes.
    private static byte[] Noise(int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private static byte[] Unpacked(string path)
    {
        using var gzip = new System.IO.Compression.GZipStream(File.OpenRead(path), System.IO.Compression.CompressionMode.Decompress);
        using var bytes = new MemoryStream();
        gzip.CopyTo(bytes);
        return bytes.ToArray();
    }

    [Fact]
    public void KeptEntries_AreCopiedBlockForBlock()
    {
        using var work = new Work();
        string archive = work.At("in/special.tar");
        var builder = new TarBuilder();
        builder.Add(new PaxTarEntry(TarEntryType.RegularFile, "top/owned.txt")
        {
            DataStream = new MemoryStream(Encoding.UTF8.GetBytes("owned")),
            UserName = "someone",
            GroupName = "staff",
            ModificationTime = new DateTimeOffset(2019, 5, 6, 7, 8, 9, TimeSpan.Zero),
        });
        builder.Add(new PaxTarEntry(TarEntryType.BlockDevice, "top/device") { DeviceMajor = 1, DeviceMinor = 3 });
        builder.Add(new PaxTarEntry(TarEntryType.RegularFile, "top/" + new string('l', 150) + ".txt") { DataStream = new MemoryStream("long"u8.ToArray()) });
        builder.Add(new PaxTarEntry(TarEntryType.RegularFile, "top/drop.txt") { DataStream = new MemoryStream("drop"u8.ToArray()) });
        builder.Add(new PaxGlobalExtendedAttributesTarEntry(new Dictionary<string, string> { ["comment"] = "global" }));
        builder.WriteTo(archive, gzip: false);
        string original = work.At("in/original.tar");
        File.Copy(archive, original);
        using ArchiveDocument document = ArchiveDocument.Open(archive, default, work.At("spill"));
        document.Delete(["top/drop.txt"]);

        Saves.Now(document);

        Assert.Equal(GroupBytes(original, "top/owned.txt"), GroupBytes(archive, "top/owned.txt"));
        Assert.Equal(GroupBytes(original, "top/device"), GroupBytes(archive, "top/device"));
        Assert.Equal(GroupBytes(original, "top/" + new string('l', 150) + ".txt"), GroupBytes(archive, "top/" + new string('l', 150) + ".txt"));
        Assert.Equal(GroupBytes(original, "pax_global"), GroupBytes(archive, "pax_global"));
        Assert.Null(TarLayout.Read(archive).Groups.FirstOrDefault(group => group.Name == "top/drop.txt"));
    }

    [Fact]
    public void HardLink_ToADeletedFile_BecomesAFileWithTheOldContent()
    {
        using var work = new Work();
        string archive = work.At("in/links.tar");
        new TarBuilder().File("top/a.txt", "alpha").Hard("top/link.txt", "top/a.txt").WriteTo(archive, gzip: false);
        using ArchiveDocument document = ArchiveDocument.Open(archive, default, work.At("spill"));
        document.Delete(["top/a.txt"]);

        Saves.Now(document);

        using ArchiveDocument reopened = ArchiveDocument.Open(archive, default, work.At("spill"));
        Assert.Null(reopened.Listing.Find("top/a.txt"));
        Assert.Equal(ArchiveNodeKind.File, reopened.Listing.Find("top/link.txt")!.Kind);
        Assert.Equal(new Dictionary<string, string> { ["top/link.txt"] = "alpha" }, Trees.Texts(reopened.Listing));
    }

    [Fact]
    public void HardLink_ToAReplacedFile_KeepsTheOldContent()
    {
        using var work = new Work();
        string archive = work.At("in/replaced.tar");
        new TarBuilder().File("top/a.txt", "alpha").Hard("top/link.txt", "top/a.txt").WriteTo(archive, gzip: false);
        Directory.CreateDirectory(work.At("src"));
        File.WriteAllText(work.At("src/a.txt"), "new alpha");
        using ArchiveDocument document = ArchiveDocument.Open(archive, default, work.At("spill"));
        document.Add("top", ArchiveAddition.Read([work.At("src/a.txt")], default));

        Saves.Now(document);

        using ArchiveDocument reopened = ArchiveDocument.Open(archive, default, work.At("spill"));
        Assert.Equal(
            new Dictionary<string, string> { ["top/a.txt"] = "new alpha", ["top/link.txt"] = "alpha" },
            Trees.Texts(reopened.Listing));
    }

    [Fact]
    public void Duplicates_AreBothDroppedWhenTheirPathIsDeleted()
    {
        using var work = new Work();
        string archive = work.At("in/dup.tar");
        new TarBuilder().File("top/dup.txt", "one").File("top/dup.txt", "two").File("top/other.txt", "other").WriteTo(archive, gzip: false);
        using ArchiveDocument document = ArchiveDocument.Open(archive, default, work.At("spill"));
        Assert.Equal(1, document.Delete(["top/dup.txt"]));

        Saves.Now(document);

        using ArchiveDocument reopened = ArchiveDocument.Open(archive, default, work.At("spill"));
        Assert.Null(reopened.Listing.Find("top/dup.txt"));
        Assert.Equal(new Dictionary<string, string> { ["top/other.txt"] = "other" }, Trees.Texts(reopened.Listing));
    }

    [Fact]
    public void TarXz_IsReadOnlyWithAReason()
    {
        using ArchiveDocument document = ArchiveDocument.Open(Fixture.Of("links.tar.xz"), default);

        Assert.NotNull(document.ReadOnlyReason);
        Assert.Contains("tar.xz", document.ReadOnlyReason);
        Assert.Throws<InvalidOperationException>(() => document.Delete(["anything"]));
    }

    private static TarBuilder Base() => new TarBuilder()
        .Dir("top/")
        .File("top/a.txt", "alpha")
        .File("top/keep/k.txt", "kept")
        .File("top/sub/b.txt", "beta")
        .Dir("top/empty/");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FolderWithNoEntryAndNothingLeftInIt_IsWrittenAsAFolder(bool gzip)
    {
        // The tar has no entry for "top", so the folder is implicit. Once its only file is deleted, the tree still shows the folder.
        using var work = new Work();
        string archive = gzip ? "in/top.tar.gz" : "in/top.tar";
        new TarBuilder().File("top/a.txt", "alpha").File("keep.txt", "keep").WriteTo(work.At(archive), gzip);
        using ArchiveDocument document = ArchiveDocument.Open(work.At(archive), default);
        document.Delete(["top/a.txt"]);

        Saves.Now(document);

        using ArchiveDocument reopened = ArchiveDocument.Open(work.At(archive), default);
        Assert.Equal(ArchiveNodeKind.Folder, reopened.Listing.Find("top")!.Kind);
        Assert.Null(reopened.Listing.Find("top/a.txt"));
    }

    [Fact]
    public void LinkOfAPathThatIsWrittenAgainLater_IsNotWrittenAfterIt()
    {
        // The link is converted to a file when its target is deleted. A converted entry is written at the end, so it must not be the
        // link of a path whose later entry is the one that stays.
        using var work = new Work();
        new TarBuilder().File("top/a.txt", "old").Hard("top/l", "top/a.txt").File("top/l", "later").WriteTo(work.At("in/top.tar"), gzip: false);
        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/top.tar"), default);
        document.Delete(["top/a.txt"]);

        Saves.Now(document);

        using ArchiveDocument reopened = ArchiveDocument.Open(work.At("in/top.tar"), default);
        Assert.Equal("later", Trees.Texts(reopened.Listing)["top/l"]);
    }

    [Fact]
    public void ExtendedHeaderLargerThanTheLimit_IsRefusedBeforeItIsRead()
    {
        // A header of the type x whose size is 32 MB, with no data after it. It is refused by its size, not by reading past the end.
        using var work = new Work();
        byte[] header = new byte[512];
        Encoding.ASCII.GetBytes("x").CopyTo(header, 0);
        header[156] = (byte)'x';
        Encoding.ASCII.GetBytes("00200000000\0").CopyTo(header, 124);
        Directory.CreateDirectory(work.At("in"));
        File.WriteAllBytes(work.At("in/huge.tar"), header);

        LayoutRefusedException error = Assert.Throws<LayoutRefusedException>(() => TarLayout.Read(work.At("in/huge.tar")));

        Assert.Contains("too large", error.Message);
    }

    /// <summary>The blocks of the first entry with the name, from its extended headers to the end of its padded data, from a plain tar.</summary>
    private static byte[] GroupBytes(string path, string name)
    {
        TarGroup group = TarLayout.Read(path).Groups.Single(item => name == "pax_global" ? item.IsGlobal : item.Name == name);
        return File.ReadAllBytes(path)[(int)group.Start..(int)group.End];
    }
}
