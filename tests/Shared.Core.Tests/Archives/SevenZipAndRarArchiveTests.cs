using System.Security.Cryptography;
using Shared.Core;
using Shared.Core.Tests.Files;

namespace Shared.Core.Tests.Archives;

using Files = Shared.Core.Tests.Files.Files;

/// <summary>
/// The 7z and rar fixtures, read by the scan and by the extraction: their counts, contents, times and modes, their links, and the encrypted
/// ones that are refused. The fixtures are copied to the output by the project.
/// </summary>
public class SevenZipAndRarArchiveTests
{
    private const string Top = "top";

    // The three files that every rar fixture of the same content holds, and the bytes they hold in total.
    private const long RarTotalBytes = 100926;

    [Theory]
    [InlineData("Rar2.rar")]
    [InlineData("Rar4.rar")]
    [InlineData("Rar5.rar")]
    [InlineData("Rar5.solid.rar")]
    [InlineData("Rar5.crc_blake2.rar")]
    public void EachRarFixture_IsCountedAsThreeFiles(string name)
    {
        ArchiveContents contents = ArchiveContents.Read(Fixture.Of(name), default);

        Assert.Equal(ArchiveFormat.Rar, contents.Format);
        Assert.Equal(3, contents.FileCount);
        Assert.Equal(RarTotalBytes, contents.TotalSize);
        Assert.Empty(contents.Refused);
    }

    [Fact]
    public void EachRarFixture_ExtractsTheSameBytes()
    {
        string[] names = ["Rar2.rar", "Rar4.rar", "Rar5.rar", "Rar5.solid.rar", "Rar5.crc_blake2.rar"];
        var hashes = new List<string>();
        foreach (string name in names)
        {
            using var work = new Work();
            Directory.CreateDirectory(work.At("out"));

            FileJobResult result = Extracts.Run(Fixture.Of(name), work.At("out"), ArchiveLayout.AsIs);

            Assert.Empty(result.Errors);
            Assert.Equal(3, Directory.EnumerateFiles(work.At("out"), "*", SearchOption.AllDirectories).Count());
            hashes.Add(Hashes(work.At("out")));
            Extracts.AssertClean(work);
        }

        Assert.All(hashes, hash => Assert.Equal(hashes[0], hash));
    }

    [Fact]
    public void Rar5_KeepsTheModifiedTimesOfItsFiles()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(Fixture.Of("Rar5.rar"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Empty(result.Errors);
        // 2002-05-19 18:13:42 at +05:30, which is 12:43:42 UTC. Only whole seconds are compared.
        DateTime modified = File.GetLastWriteTimeUtc(work.At("out/exe/test.exe"));
        Assert.Equal(new DateTime(2002, 5, 19, 12, 43, 42, DateTimeKind.Utc), TrimToSecond(modified));
    }

    [Fact]
    public void Rar5_AnEmptyFolderIsKept()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));

        Extracts.Run(Fixture.Of("Rar5.rar"), work.At("out"), ArchiveLayout.AsIs);

        Assert.True(Directory.Exists(work.At("out/Empty")));
    }

    [Theory]
    [InlineData("Rar5.encrypted_filesOnly.rar")]
    [InlineData("Rar5.encrypted_filesAndHeader.rar")]
    public void AnEncryptedRar_IsRefusedWithThePasswordMessage(string name)
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));

        ArchiveException error = Assert.Throws<ArchiveException>(() => ArchiveContents.Read(Fixture.Of(name), default));
        FileJobResult result = Extracts.Run(Fixture.Of(name), work.At("out"), ArchiveLayout.AsIs);

        Assert.Contains("protected by a password", error.Message);
        Assert.Contains("protected by a password", Assert.Single(result.Errors).Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(work.At("out"), "*", SearchOption.AllDirectories));
        Extracts.AssertClean(work);
    }

    [Theory]
    [InlineData("encrypted.7z")]
    [InlineData("encrypted-names.7z")]
    public void AnEncrypted7z_IsRefusedWithThePasswordMessage(string name)
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));

        ArchiveException error = Assert.Throws<ArchiveException>(() => ArchiveContents.Read(Fixture.Of(name), default));
        FileJobResult result = Extracts.Run(Fixture.Of(name), work.At("out"), ArchiveLayout.AsIs);

        Assert.Contains("protected by a password", error.Message);
        Assert.Contains("protected by a password", Assert.Single(result.Errors).Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(work.At("out"), "*", SearchOption.AllDirectories));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void LinksAndFiles_AreCountedAsTheyAreExtracted()
    {
        ArchiveContents contents = ArchiveContents.Read(Fixture.Of("links.7z"), default);

        Assert.Equal(ArchiveFormat.SevenZip, contents.Format);
        Assert.Equal(Top, contents.TopLevelDirectory);
        Assert.Equal(3, contents.FileCount);
        Assert.Equal(11, contents.TotalSize);
        Assert.Equal(4, contents.ItemCount);
        Assert.Equal(5, contents.DirectItems);
        ArchiveRefusal refusal = Assert.Single(contents.Refused);
        Assert.Equal("top/absolute", refusal.Name);
    }

    [Fact]
    public void Links_AreCreatedAndAbsoluteOnesAreLeftOut()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(Fixture.Of("links.7z"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Single(result.Errors);
        Assert.Contains("absolute", result.Errors[0].Message);
        FileInfo link = new(work.At("out/top/link"));
        Assert.Equal("run.sh", link.LinkTarget);
        Assert.False(File.Exists(work.At("out/top/absolute")) || Directory.Exists(work.At("out/top/absolute")));
        Assert.Equal("hello\n", Files.Read(work.At("out/top/run.sh")));
        Assert.Equal("deep\n", Files.Read(work.At("out/top/sub/deep.txt")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void A7zFile_KeepsItsTimesAsUtc()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));

        Extracts.Run(Fixture.Of("links.7z"), work.At("out"), ArchiveLayout.AsIs);

        // 2020-01-02 08:34:06 at +05:30 is 03:04:06 UTC.
        Assert.Equal(new DateTime(2020, 1, 2, 3, 4, 6, DateTimeKind.Utc), TrimToSecond(File.GetLastWriteTimeUtc(work.At("out/top/run.sh"))));
    }

    [Fact]
    public void A7zFile_KeepsItsUnixModeWithinTheUmask()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));

        Extracts.Run(Fixture.Of("links.7z"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Equal((UnixFileMode)0x1ED & Umask.Allowed, File.GetUnixFileMode(work.At("out/top/run.sh")) & (UnixFileMode)0x1ED);
        Assert.Equal((UnixFileMode)0x1A4 & Umask.Allowed, File.GetUnixFileMode(work.At("out/top/zero.txt")) & (UnixFileMode)0x1ED);
    }

    [Fact]
    public void PpmdAndSolidArchives_AreReadInFull()
    {
        ArchiveContents ppmd = ArchiveContents.Read(Fixture.Of("ppmd.7z"), default);

        Assert.True(ppmd.FileCount == 2 && ppmd.TotalSize == 11, $"ppmd.7z holds {ppmd.FileCount} files of {ppmd.TotalSize} bytes.");
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        Extracts.Run(Fixture.Of("ppmd.7z"), work.At("out"), ArchiveLayout.AsIs);
        Assert.Equal("hello\n", Files.Read(work.At("out/top/run.sh")));
        Assert.Equal("deep\n", Files.Read(work.At("out/top/sub/deep.txt")));
    }

    [Fact]
    public void ABlake2Rar_ExtractsItsFilesAsTheCrcOnesDo()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(Fixture.Of("Rar5.crc_blake2.rar"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Empty(result.Errors);
        Assert.Equal(40372, new FileInfo(work.At("out/jpg/test.jpg")).Length);
    }

    [Fact]
    public void ASolid7zWithManyFiles_IsScannedAndExtractedInLinearTime()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        var clock = System.Diagnostics.Stopwatch.StartNew();

        ArchiveContents contents = ArchiveContents.Read(Fixture.Of("many-solid.7z"), default);
        FileJobResult result = Extracts.Run(Fixture.Of("many-solid.7z"), work.At("out"), ArchiveLayout.AsIs);

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"Took {clock.Elapsed}.");
        Assert.Equal(3000, contents.FileCount);
        Assert.Equal(5_778_000, contents.TotalSize);
        Assert.Empty(result.Errors);
        Assert.Equal(3000, Directory.EnumerateFiles(work.At("out"), "*", SearchOption.AllDirectories).Count());
        Extracts.AssertClean(work);
    }

    // The names and bytes of a folder, as one hash, so that two extractions can be compared.
    internal static string Hashes(string folder)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(Path.GetRelativePath(folder, file)));
            hash.AppendData(File.ReadAllBytes(file));
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    internal static DateTime TrimToSecond(DateTime time) => time.AddTicks(-(time.Ticks % TimeSpan.TicksPerSecond));
}

/// <summary>The path of a fixture, which the project copies next to the test assembly.</summary>
internal static class Fixture
{
    public static string Of(string name) => Path.Combine(AppContext.BaseDirectory, "Archives", "Fixtures", name);
}
