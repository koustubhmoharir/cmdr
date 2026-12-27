using Shared.Core;
using Shared.Core.Tests.Files;

namespace Shared.Core.Tests.Archives;

using Files = Shared.Core.Tests.Files.Files;

/// <summary>Archives that are damaged, or that claim impossible things, must never pass as good and never end a job with an exception.</summary>
public class ArchiveDamageTests
{
    [Fact]
    public void TarGzWithAWrongGzipChecksum_IsDamaged()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        string path = work.At("in/a.tar.gz");
        new TarBuilder().File("a.txt", "one").WriteTo(path, gzip: true);
        byte[] bytes = File.ReadAllBytes(path);
        bytes[^8] ^= 0xFF; // the first byte of the CRC-32 in the gzip trailer
        File.WriteAllBytes(path, bytes);

        AssertDamaged(work, path);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATarCutOffAnywhere_IsDamaged(bool gzip)
    {
        var random = new Random(5);
        var data = new byte[200_000];
        random.NextBytes(data);
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        string path = work.At("in/a.tar");
        new TarBuilder().Bytes("a.bin", data).Bytes("b.bin", data).WriteTo(path, gzip);
        byte[] bytes = File.ReadAllBytes(path);
        foreach (int length in new[] { 5_000, bytes.Length / 3, bytes.Length * 2 / 3 })
        {
            File.WriteAllBytes(path, bytes[..length]);
            AssertDamaged(work, path);
        }
    }

    [Fact]
    public void ADamagedListOfEntries_IsAnArchiveError()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        string path = work.At("in/a.zip");
        new ZipBuilder().File("a.txt", "one").File("b.txt", "two").WriteTo(path);
        ArchiveBytes.PatchCentral32(path, "b.txt", 0, 0x12345678);

        AssertDamaged(work, path);
    }

    [Fact]
    public void ACancelInsideARead_IsNotReportedAsDamage()
    {
        using var work = new Work();
        string path = work.At("in/a.tar.gz");
        new TarBuilder().Bytes("a.bin", new byte[2_000_000]).WriteTo(path, gzip: true);
        using var cancel = new CancellationTokenSource();
        using OpenedArchive opened = ArchiveOpener.Open(path, cancel.Token);
        Assert.NotNull(opened.Reader.Next());
        cancel.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => opened.Reader.Content.CopyTo(Stream.Null));
        Assert.ThrowsAny<OperationCanceledException>(() => opened.Reader.Next());
    }

    [Fact]
    public void HugeDeclaredSizes_DoNotOverflowTheTotal()
    {
        var planner = ArchivePlanner.ForScan(ArchiveFormat.Zip, caseInsensitive: false);
        planner.Plan(new ArchiveEntry("a", ArchiveEntryKind.File, long.MaxValue, null, null));
        planner.Plan(new ArchiveEntry("b", ArchiveEntryKind.File, long.MaxValue, null, null));

        Assert.Equal(long.MaxValue, planner.Summarize(ArchiveFormat.Zip).TotalSize);
    }

    [Fact]
    public void VeryLongAndVeryDeepNames_AreLeftOut()
    {
        Assert.NotNull(ArchivePath.Parse(new string('a', 5000), false).Refusal);
        Assert.NotNull(ArchivePath.Parse(string.Concat(Enumerable.Repeat("a/", 300)) + "x", false).Refusal);
        Assert.Null(ArchivePath.Parse(string.Concat(Enumerable.Repeat("a/", 200)) + "x", false).Refusal);
    }

    private static void AssertDamaged(Work work, string path)
    {
        FileJobResult result = Extracts.Run(path, work.At("out"), ArchiveLayout.AsIs);

        Assert.Equal(0, result.Done);
        Assert.False(result.Cancelled);
        Assert.Contains("damaged", Assert.Single(result.Errors).Message);
        Assert.Empty(Files.Names(work.At("out")));
        Extracts.AssertClean(work);
    }
}
