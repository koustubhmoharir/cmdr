using System.Diagnostics;
using Shared.Core;
using Shared.Core.Tests.Files;

namespace Shared.Core.Tests.Archives;

/// <summary>
/// The formats read by the libraries (7z, rar, xz, bzip2, zstandard) when they are damaged, cut, cancelled or made of random damage. Whatever
/// the library throws must come out as an archive error that says damaged, and never place a file.
/// </summary>
public class ArchiveLibraryFailureTests
{
    private const int FuzzVariants = 60;
    private const int FuzzSeed = 681281296;

    [Theory]
    [InlineData("7z")]
    [InlineData("rar")]
    [InlineData("xz")]
    [InlineData("bz2")]
    [InlineData("zst")]
    public void AFlippedByte_IsDamaged_AndNothingIsPlaced(string format)
    {
        using var work = new Work();
        string path = MakeArchive(work, format);
        byte[] bytes = File.ReadAllBytes(path);
        byte[] flipped = (byte[])bytes.Clone();
        flipped[bytes.Length / 2] ^= 0x40;
        File.WriteAllBytes(path, flipped);

        AssertDamaged(work, path);
    }

    [Theory]
    [InlineData("7z")]
    [InlineData("rar")]
    [InlineData("xz")]
    [InlineData("bz2")]
    [InlineData("zst")]
    public void AFileCutAtTwoThirds_IsDamaged_AndNothingIsPlaced(string format)
    {
        using var work = new Work();
        string path = MakeArchive(work, format);
        byte[] bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length * 2 / 3)]);

        AssertDamaged(work, path);
    }

    [Theory]
    [InlineData("7z")]
    [InlineData("rar")]
    [InlineData("xz")]
    [InlineData("bz2")]
    [InlineData("zst")]
    public void ACancelWhileReadingTheContent_IsACancel(string format)
    {
        using var work = new Work();
        string path = MakeArchive(work, format);
        using var cancel = new CancellationTokenSource();
        using OpenedArchive opened = ArchiveOpener.Open(path, cancel.Token, forward: true);
        Assert.NotNull(opened.Reader.Next());
        cancel.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
        {
            while (opened.Reader.Next() is not null)
            {
            }
        });
    }

    [Theory]
    [InlineData("7z")]
    [InlineData("rar")]
    [InlineData("xz")]
    public void ACancelledScan_IsACancel(string format)
    {
        using var work = new Work();
        string path = MakeArchive(work, format);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => ArchiveContents.Read(path, cancel.Token));
    }

    [Fact]
    public void ACancelDuringAnExtractOfManyFiles_LeavesNothing()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        FileJobResult result = Extracts.Run(Fixture.Of("many-solid.7z"), work.At("out"), ArchiveLayout.AsIs, token: cancel.Token);

        Assert.True(result.Cancelled);
        Assert.Empty(Directory.EnumerateFileSystemEntries(work.At("out")));
        Extracts.AssertClean(work);
    }

    [Theory]
    [InlineData("7z")]
    [InlineData("rar")]
    [InlineData("xz")]
    [InlineData("bz2")]
    [InlineData("zst")]
    public void RandomDamage_GivesOnlyResultsOrDamageMessages(string format)
    {
        var random = new Random(FuzzSeed);
        int damaged = 0;
        using var work = new Work();
        string original = MakeArchive(work, format);
        byte[] source = File.ReadAllBytes(original);
        for (int variant = 0; variant < FuzzVariants; variant++)
        {
            // The first 8 bytes are kept, so that the format is still found and the damage is in what the library reads.
            byte[] bytes = (byte[])source.Clone();
            for (int change = random.Next(1, 5); change > 0; change--)
            {
                bytes[random.Next(8, bytes.Length)] ^= (byte)random.Next(1, 256);
            }

            string path = work.At($"fuzz/{format}-{variant}.archive");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            var each = Stopwatch.StartNew();
            string destination = work.At($"fuzz-out/{format}-{variant}");
            Directory.CreateDirectory(destination);

            try
            {
                ArchiveContents.Read(path, default);
            }
            catch (ArchiveException ex)
            {
                Assert.True(IsExpectedMessage(ex.Message), $"{format} variant {variant}: {ex.Message}");
                damaged++;
            }

            FileJobResult result = Extracts.Run(path, destination, ArchiveLayout.AsIs);
            if (result.Errors.Any(error => error.Message.Contains("damaged", StringComparison.Ordinal)))
            {
                Assert.Empty(Directory.EnumerateFileSystemEntries(destination));
                damaged++;
            }

            Assert.True(each.Elapsed < TimeSpan.FromSeconds(10), $"{format} variant {variant} took {each.Elapsed}.");
            Extracts.AssertClean(work);
        }

        Assert.True(damaged > 0, "The random damage was never seen, so the test proves nothing.");
    }

    private static bool IsExpectedMessage(string message) =>
        message.Contains("damaged", StringComparison.Ordinal)
        || message.Contains("protected by a password", StringComparison.Ordinal)
        || message.Contains("unsupported", StringComparison.Ordinal)
        || message.Contains("does not hold a tar archive", StringComparison.Ordinal)
        || message.Contains("split archive", StringComparison.Ordinal)
        || message.Contains("is not a supported archive", StringComparison.Ordinal);

    /// <summary>A small archive of each format, in the work folder: a fixture, or one made here for the formats that are not fixtures.</summary>
    private static string MakeArchive(Work work, string format)
    {
        string path = work.At($"made/source.{format}");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        switch (format)
        {
            case "7z":
                File.Copy(Fixture.Of("links.7z"), path);
                break;
            case "rar":
                File.Copy(Fixture.Of("Rar5.solid.rar"), path);
                break;
            case "xz":
                File.Copy(Fixture.Of("two-streams.tar.xz"), path);
                break;
            case "bz2":
                Compressed.Write(path, Compressed.Tar("big.bin", RandomBytes(200_000)), "bz2");
                break;
            default:
                Compressed.Write(path, Compressed.Tar("big.bin", RandomBytes(200_000)), "zst");
                break;
        }

        return path;
    }

    private static byte[] RandomBytes(int count)
    {
        var data = new byte[count];
        new Random(5).NextBytes(data);
        return data;
    }

    private static void AssertDamaged(Work work, string path)
    {
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(path, work.At("out"), ArchiveLayout.AsIs);

        Assert.Equal(0, result.Done);
        Assert.False(result.Cancelled);
        Assert.Contains("damaged", Assert.Single(result.Errors).Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(work.At("out")));
        Extracts.AssertClean(work);
    }
}
