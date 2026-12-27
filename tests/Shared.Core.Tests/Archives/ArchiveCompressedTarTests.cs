using System.Security.Cryptography;
using System.Text;
using Shared.Core;
using Shared.Core.Tests.Files;
using SharpCompress.Compressors;
using SharpCompress.Compressors.BZip2;
using SharpCompress.Compressors.ZStandard;
using SharpCompress.Compressors.ZStandard.Unsafe;

namespace Shared.Core.Tests.Archives;

using Files = Shared.Core.Tests.Files.Files;

/// <summary>
/// tar archives inside xz, bzip2 and zstandard. The xz fixture holds two xz streams one after the other; bzip2 and zstandard archives are made
/// here with the library's compression streams. Formats are found from the content, and a compressed file that does not hold a tar is refused.
/// </summary>
public class ArchiveCompressedTarTests
{
    // The first xz stream of two-streams.tar.xz ends at byte 224, and the second one begins there.
    private const int FirstXzStreamEnd = 224;

    [Fact]
    public void TwoXzStreams_ReadAsOneTar()
    {
        ArchiveContents contents = ArchiveContents.Read(Fixture.Of("two-streams.tar.xz"), default);

        Assert.Equal(ArchiveFormat.TarXz, contents.Format);
        Assert.Equal("top", contents.TopLevelDirectory);
        Assert.Equal(3, contents.FileCount);
        Assert.Equal(11, contents.TotalSize);
        Assert.Equal(4, contents.ItemCount);
        Assert.Equal("top/absolute", Assert.Single(contents.Refused).Name);
    }

    [Fact]
    public void TwoXzStreams_ExtractTheSameBytesAsOneStream()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("one"));
        Directory.CreateDirectory(work.At("two"));

        Extracts.Run(Fixture.Of("links.tar.xz"), work.At("one"), ArchiveLayout.AsIs);
        FileJobResult result = Extracts.Run(Fixture.Of("two-streams.tar.xz"), work.At("two"), ArchiveLayout.AsIs);

        Assert.Contains("absolute", Assert.Single(result.Errors).Message);
        Assert.Equal(SevenZipAndRarArchiveTests.Hashes(work.At("one")), SevenZipAndRarArchiveTests.Hashes(work.At("two")));
        Extracts.AssertClean(work);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    public void ZeroPaddingBetweenXzStreams_IsSkipped(int padding)
    {
        using var work = new Work();
        string path = Concatenated(work, new byte[padding]);

        ArchiveContents contents = ArchiveContents.Read(path, default);

        Assert.Equal(3, contents.FileCount);
        Assert.Equal(11, contents.TotalSize);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(2)]
    public void PaddingThatIsNotAMultipleOfFour_IsDamage(int padding)
    {
        using var work = new Work();
        string path = Concatenated(work, new byte[padding]);

        ArchiveException error = Assert.Throws<ArchiveException>(() => ArchiveContents.Read(path, default));

        Assert.Contains("damaged", error.Message);
    }

    [Fact]
    public void BytesAfterAnXzStream_ThatDoNotBeginAnother_AreDamage()
    {
        using var work = new Work();
        string path = Concatenated(work, "not an xz stream at all"u8.ToArray());

        ArchiveException error = Assert.Throws<ArchiveException>(() => ArchiveContents.Read(path, default));

        Assert.Contains("damaged", error.Message);
    }

    [Fact]
    public void TarBzip2_ReadsAndExtracts()
    {
        using var work = new Work();
        string path = work.At("in/a.tar.bz2");
        Compressed.Write(path, Compressed.Tar("a.txt", "bzip2 text"), compressor: "bz2");
        Directory.CreateDirectory(work.At("out"));

        ArchiveContents contents = ArchiveContents.Read(path, default);
        FileJobResult result = Extracts.Run(path, work.At("out"), ArchiveLayout.AsIs);

        Assert.Equal(ArchiveFormat.TarBzip2, contents.Format);
        Assert.Equal(1, contents.FileCount);
        Assert.Empty(result.Errors);
        Assert.Equal("bzip2 text", Files.Read(work.At("out/a.txt")));
    }

    [Fact]
    public void TarZstd_ReadsAndExtracts()
    {
        using var work = new Work();
        string path = work.At("in/a.tar.zst");
        Compressed.Write(path, Compressed.Tar("a.txt", "zstd text"), compressor: "zst");
        Directory.CreateDirectory(work.At("out"));

        ArchiveContents contents = ArchiveContents.Read(path, default);
        FileJobResult result = Extracts.Run(path, work.At("out"), ArchiveLayout.AsIs);

        Assert.Equal(ArchiveFormat.TarZstd, contents.Format);
        Assert.Equal(1, contents.FileCount);
        Assert.Empty(result.Errors);
        Assert.Equal("zstd text", Files.Read(work.At("out/a.txt")));
    }

    [Theory]
    [InlineData("bz2", "x.tar.bz2")]
    [InlineData("zst", "x.tar.zst")]
    public void ACompressedFileThatHoldsNoTar_IsRefused(string compressor, string name)
    {
        using var work = new Work();
        string path = work.At(name);
        Compressed.Write(path, Encoding.UTF8.GetBytes(new string('x', 4000)), compressor);

        ArchiveException error = Assert.Throws<ArchiveException>(() => ArchiveContents.Read(path, default));

        Assert.Contains("does not hold a tar archive", error.Message);
    }

    [Theory]
    [InlineData("links.7z.001")]
    [InlineData("two.zip.001")]
    public void APartOfASplitSevenZipOrZip_IsRefusedWithItsName(string name)
    {
        using var work = new Work();
        string path = work.At(name);
        File.Copy(Fixture.Of("links.7z"), path);

        ArchiveException error = Assert.Throws<ArchiveException>(() => ArchiveContents.Read(path, default));

        Assert.Equal($"'{name}' is one part of a split archive, which termex does not extract.", error.Message);
    }

    [Fact]
    public void AnUnknownFile_NamesTheSupportedFormats()
    {
        using var work = new Work();
        string path = work.At("text.7z");
        Files.Write(path, new string('x', 2000));

        ArchiveException error = Assert.Throws<ArchiveException>(() => ArchiveContents.Read(path, default));

        Assert.Contains("is not a supported archive", error.Message);
        Assert.Contains("7z", error.Message);
        Assert.Contains("tar.zst", error.Message);
    }

    // The two streams of the fixture with the given bytes between them, in a file of its own.
    private static string Concatenated(Work work, byte[] between)
    {
        byte[] fixture = File.ReadAllBytes(Fixture.Of("two-streams.tar.xz"));
        Assert.Equal(0xFD, fixture[FirstXzStreamEnd]);
        var joined = new List<byte>(fixture.Length + between.Length);
        joined.AddRange(fixture[..FirstXzStreamEnd]);
        joined.AddRange(between);
        joined.AddRange(fixture[FirstXzStreamEnd..]);
        string path = work.At("joined/two.tar.xz");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, joined.ToArray());
        return path;
    }
}

/// <summary>Makes tar archives, and compresses them with the library's bzip2 and zstandard streams, for the tests of the compressed formats.</summary>
internal static class Compressed
{
    // A tar archive of one file, as bytes.
    internal static byte[] Tar(string name, string text) => Tar(name, Encoding.UTF8.GetBytes(text));

    internal static byte[] Tar(string name, byte[] data)
    {
        using var work = new Work();
        string path = work.At("plain.tar");
        new TarBuilder().Bytes(name, data).WriteTo(path, gzip: false);
        return File.ReadAllBytes(path);
    }

    // Writes the bytes compressed with the library's stream for bz2 or zst, so that the test makes the archive itself.
    internal static void Write(string path, byte[] data, string compressor)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write);
        if (compressor == "bz2")
        {
            using var bzip2 = BZip2Stream.Create(file, CompressionMode.Compress, decompressConcatenated: false, leaveOpen: true);
            bzip2.Write(data);
            return;
        }

        // The checksum is written, since the library checks a zstandard file only when it has one.
        using var settings = new Compressor();
        settings.SetParameter(ZSTD_cParameter.ZSTD_c_checksumFlag, 1);
        using var zstd = new CompressionStream(file, settings, leaveOpen: true);
        zstd.Write(data);
    }
}
