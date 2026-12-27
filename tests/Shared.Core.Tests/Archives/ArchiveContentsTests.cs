using System.IO.Compression;
using System.Text;
using Shared.Core;
using Shared.Core.Tests.Files;

namespace Shared.Core.Tests.Archives;

// Inside this namespace the simple name Files would find the namespace Shared.Core.Tests.Files first, so the helper is named here.
using Files = Shared.Core.Tests.Files.Files;

/// <summary>Format detection from the content, and the counts that a scan reports.</summary>
public class ArchiveContentsTests
{
    [Fact]
    public void ZipWithATarGzName_IsFoundFromItsContent()
    {
        using var work = new Work();
        new ZipBuilder().File("a.txt", "A").WriteTo(work.At("misnamed.tar.gz"));

        ArchiveContents contents = ArchiveContents.Read(work.At("misnamed.tar.gz"), default);

        Assert.Equal(ArchiveFormat.Zip, contents.Format);
        Assert.Equal(1, contents.FileCount);
    }

    [Fact]
    public void TarGzWithAZipName_IsFoundFromItsContent()
    {
        using var work = new Work();
        new TarBuilder().File("a.txt", "A").WriteTo(work.At("misnamed.zip"), gzip: true);

        ArchiveContents contents = ArchiveContents.Read(work.At("misnamed.zip"), default);

        Assert.Equal(ArchiveFormat.TarGzip, contents.Format);
        Assert.Equal(1, contents.FileCount);
    }

    [Fact]
    public void PlainTarWithATextName_IsFoundFromItsHeader()
    {
        using var work = new Work();
        new TarBuilder().File("a.txt", "A").WriteTo(work.At("plain.txt"), gzip: false);

        ArchiveContents contents = ArchiveContents.Read(work.At("plain.txt"), default);

        Assert.Equal(ArchiveFormat.Tar, contents.Format);
        Assert.Equal(1, contents.FileCount);
    }

    [Fact]
    public void EmptyZip_HasNoEntries()
    {
        using var work = new Work();
        byte[] endOfCentralDirectory = [0x50, 0x4B, 0x05, 0x06, .. new byte[18]];
        Files.WriteBytes(work.At("empty.zip"), endOfCentralDirectory);

        ArchiveContents contents = ArchiveContents.Read(work.At("empty.zip"), default);

        Assert.Equal(ArchiveFormat.Zip, contents.Format);
        Assert.Equal(0, contents.DirectItems);
        Assert.Equal(0, contents.FileCount);
        Assert.Null(contents.TopLevelDirectory);
        Assert.Empty(contents.Refused);
    }

    [Fact]
    public void EmptyTarGz_IsAnArchiveWithNothingInIt()
    {
        using var work = new Work();
        // An empty tar is two zero blocks, which the gzip wraps. TarBuilder with no entries writes no bytes, so it is not used here.
        using (var file = File.Create(work.At("empty.tar.gz")))
        using (var gzip = new GZipStream(file, CompressionLevel.Optimal))
        {
            gzip.Write(new byte[1024]);
        }

        ArchiveContents contents = ArchiveContents.Read(work.At("empty.tar.gz"), default);

        Assert.Equal(ArchiveFormat.TarGzip, contents.Format);
        Assert.Equal(0, contents.DirectItems);
    }

    [Fact]
    public void GzipThatHoldsNoTar_IsAClearError()
    {
        using var work = new Work();
        using (var file = new FileStream(work.At("notes.tar.gz"), FileMode.Create))
        using (var gzip = new GZipStream(file, CompressionLevel.Optimal))
        {
            gzip.Write(Encoding.UTF8.GetBytes("hello, this is just text and not a tar archive at all, padded to be long enough"));
        }

        ArchiveException error = Assert.Throws<ArchiveException>(() => ArchiveContents.Read(work.At("notes.tar.gz"), default));

        Assert.Contains("does not hold a tar archive", error.Message);
    }

    [Fact]
    public void RandomBytes_AreNotAnArchive()
    {
        using var work = new Work();
        Files.Write(work.At("text.zip"), new string('x', 2000));

        ArchiveException error = Assert.Throws<ArchiveException>(() => ArchiveContents.Read(work.At("text.zip"), default));

        Assert.Contains("is not a supported archive", error.Message);
        Assert.Contains("7z, rar", error.Message);
    }

    [Fact]
    public void EmptyFile_IsNotAnArchive()
    {
        using var work = new Work();
        Files.Write(work.At("empty.tar"), string.Empty);

        Assert.Throws<ArchiveException>(() => ArchiveContents.Read(work.At("empty.tar"), default));
    }

    [Fact]
    public void ImpliedDirectories_CountAsItemsAndAsTheTop()
    {
        using var work = new Work();
        new ZipBuilder().File("a/b/c.txt", "12345").WriteTo(work.At("in.zip"));

        ArchiveContents contents = ArchiveContents.Read(work.At("in.zip"), default);

        Assert.Equal("a", contents.TopLevelDirectory);
        Assert.Equal(1, contents.DirectItems);
        Assert.Equal(1, contents.FileCount);
        Assert.Equal(5, contents.TotalSize);
    }

    [Fact]
    public void DotSlashPrefixes_AreReadAsTheSameFolder()
    {
        using var work = new Work();
        new ZipBuilder().File("./foo/a.txt", "a").File("./foo/b.txt", "b").WriteTo(work.At("in.zip"));

        ArchiveContents contents = ArchiveContents.Read(work.At("in.zip"), default);

        Assert.Equal("foo", contents.TopLevelDirectory);
        Assert.Equal(2, contents.DirectItems);
    }

    [Fact]
    public void OneFile_HasNoTopLevelFolder()
    {
        using var work = new Work();
        new ZipBuilder().File("one.txt", "1").WriteTo(work.At("one.zip"));

        ArchiveContents contents = ArchiveContents.Read(work.At("one.zip"), default);

        Assert.Null(contents.TopLevelDirectory);
        Assert.Equal(1, contents.DirectItems);
    }

    [Fact]
    public void SingleTopFolderWithADeepTree_CountsOnlyTheItemsDirectlyInIt()
    {
        using var work = new Work();
        new ZipBuilder()
            .Dir("foo/")
            .Dir("foo/a/")
            .Dir("foo/a/b/")
            .File("foo/a/b/c/d.txt", "1234")
            .File("foo/x.txt", "12")
            .File("foo/a/e.txt", "123")
            .WriteTo(work.At("deep.zip"));

        ArchiveContents contents = ArchiveContents.Read(work.At("deep.zip"), default);

        Assert.Equal("foo", contents.TopLevelDirectory);
        Assert.Equal(2, contents.DirectItems);
        Assert.Equal(3, contents.FileCount);
        Assert.Equal(9, contents.TotalSize);
    }

    [Fact]
    public void BackslashesInAZip_SeparateFolders()
    {
        using var work = new Work();
        new ZipBuilder().File("foo\\bar\\x.txt", "x").File("foo\\y.txt", "y").WriteTo(work.At("win.zip"));

        ArchiveContents contents = ArchiveContents.Read(work.At("win.zip"), default);

        Assert.Equal("foo", contents.TopLevelDirectory);
        Assert.Equal(2, contents.DirectItems);
    }

    [Fact]
    public void TwoTopFolders_HaveNoSingleTop()
    {
        using var work = new Work();
        new ZipBuilder().File("a/x.txt", "x").File("b/y.txt", "y").WriteTo(work.At("two.zip"));

        ArchiveContents contents = ArchiveContents.Read(work.At("two.zip"), default);

        Assert.Null(contents.TopLevelDirectory);
        Assert.Equal(2, contents.DirectItems);
    }

    [Fact]
    public void RefusedEntries_DoNotCountForTheLayout()
    {
        using var work = new Work();
        new ZipBuilder().File("foo/a.txt", "a").File("../evil.txt", "e").WriteTo(work.At("bad.zip"));

        ArchiveContents contents = ArchiveContents.Read(work.At("bad.zip"), default);

        Assert.Equal("foo", contents.TopLevelDirectory);
        Assert.Equal(1, contents.DirectItems);
        Assert.Equal(1, contents.FileCount);
        ArchiveRefusal refusal = Assert.Single(contents.Refused);
        Assert.Equal("../evil.txt", refusal.Name);
        Assert.Contains("..", refusal.Reason);
    }

    [Fact]
    public void TarWithAHardLinkAndASymlink_CountsEachKindAsItsOwn()
    {
        using var work = new Work();
        new TarBuilder()
            .File("foo/a.txt", "12345")
            .Hard("foo/h.txt", "foo/a.txt")
            .Link("foo/l", "a.txt")
            .WriteTo(work.At("kinds.tar"), gzip: false);

        ArchiveContents contents = ArchiveContents.Read(work.At("kinds.tar"), default);

        Assert.Equal("foo", contents.TopLevelDirectory);
        Assert.Equal(3, contents.DirectItems);
        Assert.Equal(1, contents.FileCount);
        Assert.Equal(10, contents.TotalSize);
        Assert.Empty(contents.Refused);
    }

    [Fact]
    public void TarGz_ReadsTheSameCountsAsPlainTar()
    {
        using var work = new Work();
        new TarBuilder().File("foo/a.txt", "abc").Dir("foo/sub/").File("foo/sub/b.txt", "de").WriteTo(work.At("same.tar.gz"), gzip: true);

        ArchiveContents contents = ArchiveContents.Read(work.At("same.tar.gz"), default);

        Assert.Equal("foo", contents.TopLevelDirectory);
        Assert.Equal(2, contents.DirectItems);
        Assert.Equal(2, contents.FileCount);
        Assert.Equal(5, contents.TotalSize);
    }

    [Fact]
    public void TarLongNames_ArePlacedAsFiles()
    {
        using var work = new Work();
        string name = "deep/" + new string('n', 180) + ".txt";
        new TarBuilder().File(name, "long").WriteTo(work.At("long.tar"), gzip: false);

        ArchiveContents contents = ArchiveContents.Read(work.At("long.tar"), default);

        Assert.Equal("deep", contents.TopLevelDirectory);
        Assert.Equal(1, contents.FileCount);
        Assert.Empty(contents.Refused);
    }

    [Fact]
    public void EncryptedZipEntry_IsAnErrorForTheArchive()
    {
        using var work = new Work();
        new ZipBuilder().File("secret.txt", "classified").WriteTo(work.At("locked.zip"));
        ArchiveBytes.PatchCentral16(work.At("locked.zip"), "secret.txt", 8, 0x0001);

        ArchiveException error = Assert.Throws<ArchiveException>(() => ArchiveContents.Read(work.At("locked.zip"), default));

        Assert.Contains("password", error.Message);
    }

    [Fact]
    public void TruncatedZip_IsADamagedArchive()
    {
        using var work = new Work();
        new ZipBuilder().File("a.txt", "A").WriteTo(work.At("cut.zip"));
        byte[] bytes = File.ReadAllBytes(work.At("cut.zip"));
        Files.WriteBytes(work.At("cut.zip"), bytes[..(bytes.Length / 2)]);

        ArchiveException error = Assert.Throws<ArchiveException>(() => ArchiveContents.Read(work.At("cut.zip"), default));

        Assert.Contains("damaged", error.Message);
    }

    [Fact]
    public void ACancelledScan_Throws()
    {
        using var work = new Work();
        new ZipBuilder().File("a.txt", "A").WriteTo(work.At("c.zip"));
        new TarBuilder().File("a.txt", "A").WriteTo(work.At("c.tar.gz"), gzip: true);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => ArchiveContents.Read(work.At("c.zip"), cancelled.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => ArchiveContents.Read(work.At("c.tar.gz"), cancelled.Token));
    }
}
