using Shared.Core;
using Shared.Core.Tests.Files;

namespace Shared.Core.Tests.Archives;

/// <summary>
/// The temporary folder that a compressed tar is unpacked into: its mode, when it is removed, what is removed as stale, and what is never
/// touched. Each test gives the folder its own parent, so the tests do not depend on the temporary folder of the system.
/// </summary>
public class ArchiveSpillTests
{
    private const string SpillPattern = @"^termex-archive-[0-9a-f]{8}\.tmp$";

    [Fact]
    public void SpillFolder_IsMadeForTheUserOnlyAndHoldsTheTar()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        new TarBuilder().File("a.txt", "alpha").WriteTo(work.At("in/a.tar.gz"), gzip: true);
        Directory.CreateDirectory(work.At("spill"));

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/a.tar.gz"), default, work.At("spill"));

        string folder = Assert.Single(Directory.GetDirectories(work.At("spill")));
        Assert.Matches(SpillPattern, Path.GetFileName(folder));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
        Assert.True(File.Exists(Path.Join(folder, "lock")));
        Assert.Equal("alpha", ReadText(document, "a.txt"));
    }

    [Fact]
    public void SpillFolder_IsRemovedWhenTheDocumentIsDisposed()
    {
        using var work = new Work();
        new TarBuilder().File("a.txt", "alpha").WriteTo(work.At("in/a.tar.gz"), gzip: true);
        Directory.CreateDirectory(work.At("spill"));
        ArchiveDocument document = ArchiveDocument.Open(work.At("in/a.tar.gz"), default, work.At("spill"));
        Assert.Single(Directory.GetDirectories(work.At("spill")));

        document.Dispose();

        Assert.Empty(Directory.EnumerateFileSystemEntries(work.At("spill")));
    }

    [Fact]
    public void SpillFolder_IsRemovedAfterAFailedOpen()
    {
        using var work = new Work();
        new TarBuilder().File("a.txt", "alpha").WriteTo(work.At("in/damaged.tar.gz"), gzip: true);
        ArchiveBytes.FlipFromEnd(work.At("in/damaged.tar.gz"), 8);
        Directory.CreateDirectory(work.At("spill"));

        ArchiveException error = Assert.Throws<ArchiveException>(() => ArchiveDocument.Open(work.At("in/damaged.tar.gz"), default, work.At("spill")));

        Assert.Contains("damaged", error.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(work.At("spill")));
    }

    [Fact]
    public void SpillFolder_IsRemovedAfterACancelledOpen()
    {
        using var work = new Work();
        new TarBuilder().File("a.txt", "alpha").WriteTo(work.At("in/a.tar.gz"), gzip: true);
        Directory.CreateDirectory(work.At("spill"));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => ArchiveDocument.Open(work.At("in/a.tar.gz"), cancel.Token, work.At("spill")));

        Assert.Empty(Directory.EnumerateFileSystemEntries(work.At("spill")));
    }

    [Fact]
    public void DamagedGzipTrailer_FailsTheOpen()
    {
        using var work = new Work();
        new TarBuilder().File("a.txt", "alpha").WriteTo(work.At("in/trailer.tar.gz"), gzip: true);
        ArchiveBytes.FlipFromEnd(work.At("in/trailer.tar.gz"), 8);

        ArchiveException error = Assert.Throws<ArchiveException>(() => ArchiveDocument.Open(work.At("in/trailer.tar.gz"), default, work.At("spill")));

        Assert.Contains("trailer.tar.gz", error.Message);
    }

    [Fact]
    public void TruncatedTarGz_FailsTheOpen()
    {
        using var work = new Work();
        new TarBuilder().File("a.txt", "alpha".PadRight(40_000, 'x')).WriteTo(work.At("in/cut.tar.gz"), gzip: true);
        byte[] bytes = File.ReadAllBytes(work.At("in/cut.tar.gz"));
        File.WriteAllBytes(work.At("in/cut.tar.gz"), bytes[..(bytes.Length / 2)]);
        Directory.CreateDirectory(work.At("spill"));

        Assert.ThrowsAny<ArchiveException>(() => ArchiveDocument.Open(work.At("in/cut.tar.gz"), default, work.At("spill")));

        Assert.Empty(Directory.EnumerateFileSystemEntries(work.At("spill")));
    }

    [Fact]
    public void StaleFolderWithoutLock_OlderThanAnHour_IsRemoved()
    {
        using var work = new Work();
        new TarBuilder().File("a.txt", "alpha").WriteTo(work.At("in/a.tar.gz"), gzip: true);
        string stale = MakeFolder(work.At("spill"), "termex-archive-0a1b2c3d.tmp");
        File.WriteAllText(Path.Join(stale, "left.tar"), "old");
        Directory.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddHours(-2));

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/a.tar.gz"), default, work.At("spill"));

        Assert.False(Directory.Exists(stale));
        Assert.Equal("alpha", ReadText(document, "a.txt"));
    }

    [Fact]
    public void FolderWithoutLock_NewerThanAnHour_IsKept()
    {
        using var work = new Work();
        new TarBuilder().File("a.txt", "alpha").WriteTo(work.At("in/a.tar.gz"), gzip: true);
        string young = MakeFolder(work.At("spill"), "termex-archive-1a2b3c4d.tmp");

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/a.tar.gz"), default, work.At("spill"));

        Assert.True(Directory.Exists(young));
        Assert.Equal(2, Directory.GetDirectories(work.At("spill")).Length);
    }

    [Fact]
    public void StaleFolderWithAFreeLock_IsRemoved()
    {
        using var work = new Work();
        new TarBuilder().File("a.txt", "alpha").WriteTo(work.At("in/a.tar.gz"), gzip: true);
        string crashed = MakeFolder(work.At("spill"), "termex-archive-2b3c4d5e.tmp");
        File.WriteAllText(Path.Join(crashed, "lock"), string.Empty);
        File.SetLastWriteTimeUtc(Path.Join(crashed, "lock"), DateTime.UtcNow.AddMinutes(-2));

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/a.tar.gz"), default, work.At("spill"));

        Assert.False(Directory.Exists(crashed));
    }

    [Fact]
    public void FolderWithAFreshFreeLock_IsKept()
    {
        using var work = new Work();
        new TarBuilder().File("a.txt", "alpha").WriteTo(work.At("in/a.tar.gz"), gzip: true);
        string starting = MakeFolder(work.At("spill"), "termex-archive-4d5e6f70.tmp");
        File.WriteAllText(Path.Join(starting, "lock"), string.Empty);

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/a.tar.gz"), default, work.At("spill"));

        Assert.True(File.Exists(Path.Join(starting, "lock")));
    }

    [Fact]
    public void LockedFolder_IsKept()
    {
        using var work = new Work();
        new TarBuilder().File("a.txt", "alpha").WriteTo(work.At("in/a.tar.gz"), gzip: true);
        string busy = MakeFolder(work.At("spill"), "termex-archive-3c4d5e6f.tmp");
        using var held = new FileStream(Path.Join(busy, "lock"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        File.SetLastWriteTimeUtc(held.SafeFileHandle, DateTime.UtcNow.AddHours(-2));
        File.WriteAllText(Path.Join(busy, "data.tar"), "kept");
        Directory.SetLastWriteTimeUtc(busy, DateTime.UtcNow.AddHours(-2));

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/a.tar.gz"), default, work.At("spill"));

        Assert.True(Directory.Exists(busy));
        Assert.True(File.Exists(Path.Join(busy, "data.tar")));
    }

    [Fact]
    public void LinkWithAMatchingName_IsNeitherFollowedNorRemoved()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        new TarBuilder().File("a.txt", "alpha").WriteTo(work.At("in/a.tar.gz"), gzip: true);
        string elsewhere = work.At("elsewhere");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Join(elsewhere, "keep.txt"), "keep");
        Directory.CreateDirectory(work.At("spill"));
        string link = Path.Join(work.At("spill"), "termex-archive-4d5e6f70.tmp");
        File.CreateSymbolicLink(link, elsewhere);

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/a.tar.gz"), default, work.At("spill"));

        Assert.NotNull(new FileInfo(link).LinkTarget);
        Assert.Equal("keep", File.ReadAllText(Path.Join(elsewhere, "keep.txt")));
        Assert.Equal("alpha", ReadText(document, "a.txt"));
    }

    [Fact]
    public void FolderOfAnotherName_IsNeverTouched()
    {
        using var work = new Work();
        new TarBuilder().File("a.txt", "alpha").WriteTo(work.At("in/a.tar.gz"), gzip: true);
        string other = MakeFolder(work.At("spill"), "not-ours");
        Directory.SetLastWriteTimeUtc(other, DateTime.UtcNow.AddHours(-5));

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/a.tar.gz"), default, work.At("spill"));

        Assert.True(Directory.Exists(other));
    }

    [Fact]
    public void UnpackingReportsRisingBytesOfTheCompressedFileUpToItsLength()
    {
        using var work = new Work();
        var noise = new byte[2_000_000];
        new Random(1).NextBytes(noise);
        new TarBuilder().Bytes("a.bin", noise).WriteTo(work.At("in/a.tar.gz"), gzip: true);
        long length = new FileInfo(work.At("in/a.tar.gz")).Length;
        var opened = new List<(long Done, long Total)>();
        var again = new List<(long Done, long Total)>();

        using ArchiveDocument document = ArchiveDocument.Open(
            work.At("in/a.tar.gz"), default, work.At("spill"), (done, total) => opened.Add((done, total)));
        using ArchiveRefreshResult result = document.BeginRefresh().Run(default, (done, total) => again.Add((done, total)));

        foreach (List<(long Done, long Total)> reports in new[] { opened, again })
        {
            Assert.True(reports.Count > 1);
            Assert.All(reports, report => Assert.Equal(length, report.Total));
            Assert.All(reports.Zip(reports.Skip(1)), pair => Assert.True(pair.First.Done < pair.Second.Done));
            Assert.Equal(length, reports[^1].Done);
        }
    }

    [Fact]
    public void AZipReportsNoReadProgress()
    {
        using var work = new Work();
        new RawZip().Add("a.txt", "alpha").WriteTo(work.At("in/a.zip"));
        int reports = 0;

        using ArchiveDocument document = ArchiveDocument.Open(work.At("in/a.zip"), default, (_, _) => reports++);
        using ArchiveRefreshResult result = document.BeginRefresh().Run(default, (_, _) => reports++);

        Assert.Equal(0, reports);
    }

    private static string MakeFolder(string parent, string name)
    {
        Directory.CreateDirectory(parent);
        string folder = Path.Join(parent, name);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static string ReadText(ArchiveDocument document, string path)
    {
        using Stream content = document.Listing.OpenContent(path, default);
        using var copy = new MemoryStream();
        content.CopyTo(copy);
        return System.Text.Encoding.UTF8.GetString(copy.ToArray());
    }

    [Fact]
    public void StaleCheck_ALockThatCannotBeOpenedForWriting_LeavesTheFolder()
    {
        // The lock is opened for writing, which some network file systems need for an exclusive lock. A read-only lock shows it.
        if (!OperatingSystem.IsLinux() || UnixOwnership.IsRoot)
        {
            return;
        }

        using var work = new Work();
        string folder = work.At("spill/termex-archive-0123abcd.tmp");
        Directory.CreateDirectory(folder);
        string lockPath = Path.Join(folder, "lock");
        File.WriteAllText(lockPath, string.Empty);
        File.SetLastWriteTimeUtc(lockPath, DateTime.UtcNow.AddHours(-2));
        File.SetUnixFileMode(lockPath, UnixFileMode.UserRead);

        ArchiveSpillFolder.Create(work.At("spill")).Dispose();

        Assert.True(Directory.Exists(folder));
    }
}
