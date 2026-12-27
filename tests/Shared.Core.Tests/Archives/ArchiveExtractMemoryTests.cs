using System.IO.Compression;
using Shared.Core;
using Shared.Core.Tests.Files;

namespace Shared.Core.Tests.Archives;

// Inside this namespace the simple name Files would find the namespace Shared.Core.Tests.Files first, so the helper is named here.
using Files = Shared.Core.Tests.Files.Files;

/// <summary>An entry that is large and compresses to almost nothing must be copied in chunks, not held in memory.</summary>
public class ArchiveExtractMemoryTests
{
    private const long EntrySize = 200L * 1024 * 1024;
    private const long AllocationLimit = 4L * 1024 * 1024;

    [Fact]
    public void ALargeSparseLikeEntry_IsExtractedWithLittleMemory()
    {
        using var work = new Work();
        string archive = work.At("in/zeros.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(archive)!);
        using (var file = new FileStream(archive, FileMode.Create))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
        {
            ZipArchiveEntry entry = zip.CreateEntry("zeros.bin", CompressionLevel.Fastest);
            using Stream content = entry.Open();
            var zeros = new byte[1024 * 1024];
            for (long written = 0; written < EntrySize; written += zeros.Length)
            {
                content.Write(zeros, 0, zeros.Length);
            }
        }

        Directory.CreateDirectory(work.At("out"));
        long before = GC.GetAllocatedBytesForCurrentThread();
        FileJobResult result = Extracts.Run(archive, work.At("out"), ArchiveLayout.AsIs);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Empty(result.Errors);
        Assert.Equal(EntrySize, new FileInfo(work.At("out/zeros.bin")).Length);
        Assert.True(allocated < AllocationLimit, $"The extract allocated {allocated:N0} bytes for a {EntrySize:N0} byte entry.");
    }
}
