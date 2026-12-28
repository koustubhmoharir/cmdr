using Shared.Core;
using Shared.Core.Tests.Files;

namespace Shared.Core.Tests.Archives;

/// <summary>
/// A save whose replacement of the archive fails: what is kept of the new archive, where, and that nothing removes it. And what the stamp
/// of an archive's file sees.
/// </summary>
public class ArchiveSaveFailureTests
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private static ArchiveDocument OpenWithDeletion(Work work)
    {
        new ZipBuilder().File("a.txt", "alpha").File("b.txt", "beta").WriteTo(work.At("in/a.zip"));
        Directory.CreateDirectory(work.At("spill"));
        ArchiveDocument document = ArchiveDocument.Open(work.At("in/a.zip"), default, work.At("spill"));
        document.Delete(["a.txt"]);
        return document;
    }

    // What an in-place write leaves when the disk is full: a shortened file that is no archive.
    private static void FailPartWay(string path, Action<Stream> write)
    {
        File.WriteAllText(path, "PK half");
        throw new IOException("No space left on device");
    }

    private static ArchiveException SaveWith(ArchiveDocument document, Action<string, Action<Stream>> replace)
    {
        using ArchiveSave save = document.BeginSave();
        save.ReplaceArchive = replace;
        return Assert.Throws<ArchiveException>(() => save.Run(null, default));
    }

    private static void AssertNewArchive(string path)
    {
        using ArchiveDocument kept = ArchiveDocument.Open(path, default);
        Assert.Null(kept.Listing.Find("a.txt"));
        Assert.NotNull(kept.Listing.Find("b.txt"));
    }

    private static void Age(string path) => File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-2));

    [Fact]
    public void ReplacementThatDamagesTheArchive_KeepsTheNewOneInAFolderThatStays()
    {
        using var work = new Work();
        ArchiveDocument document = OpenWithDeletion(work);

        ArchiveException error = SaveWith(document, FailPartWay);

        string folder = Assert.Single(Directory.GetDirectories(work.At("spill")));
        string kept = Path.Join(folder, "a.zip");
        Assert.Matches("^termex-archive-kept-[0-9a-f]{8}$", Path.GetFileName(folder));
        Assert.Contains("damaged", error.Message);
        Assert.Contains("No space left on device", error.Message);
        Assert.Contains(kept, error.Message);
        AssertNewArchive(kept);
        if (OperatingSystem.IsLinux() && UnixOwnership.IsRoot && UnixOwnership.SudoUser() is { } user)
        {
            Assert.Equal(user, UnixOwnership.TryReadOwnership(folder)!.Value.Uid);
            Assert.Equal(user, UnixOwnership.TryReadOwnership(kept)!.Value.Uid);
        }

        if (OperatingSystem.IsLinux())
        {
            Assert.Equal(OwnerOnly, File.GetUnixFileMode(folder));
        }

        Assert.True(document.IsDirty);

        // Neither a second save, a refresh, a later temporary folder nor the close of the document removes the copy.
        using (ArchiveSave again = document.BeginSave())
        {
            Assert.Throws<ArchiveChangedException>(() => again.Run(null, default));
        }

        Assert.ThrowsAny<ArchiveException>(() => document.BeginRefresh().Run(default));
        Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow.AddHours(-2));
        ArchiveSpillFolder.Create(work.At("spill")).Dispose();
        document.Dispose();
        AssertNewArchive(kept);
    }

    [Fact]
    public void ReplacementThatLosesTheArchive_KeepsTheNewOne()
    {
        using var work = new Work();
        using ArchiveDocument document = OpenWithDeletion(work);

        SaveWith(document, (path, _) =>
        {
            File.Delete(path);
            throw new IOException("gone");
        });

        AssertNewArchive(Path.Join(Assert.Single(Directory.GetDirectories(work.At("spill"))), "a.zip"));
    }

    [Fact]
    public void ReplacementThatLeavesTheArchive_KeepsNothing()
    {
        using var work = new Work();
        using ArchiveDocument document = OpenWithDeletion(work);
        byte[] before = File.ReadAllBytes(work.At("in/a.zip"));

        using ArchiveSave save = document.BeginSave();
        save.ReplaceArchive = (_, _) => throw new IOException("refused");
        IOException error = Assert.Throws<IOException>(() => save.Run(null, default));

        Assert.Equal("refused", error.Message);
        Assert.Equal(before, File.ReadAllBytes(work.At("in/a.zip")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(work.At("spill")));
    }

    [Fact]
    public void NewArchiveThatCannotBeMoved_StaysInItsTemporaryFolder()
    {
        if (!OperatingSystem.IsLinux() || UnixOwnership.IsRoot)
        {
            return;
        }

        using var work = new Work();
        using ArchiveDocument document = OpenWithDeletion(work);

        // The folder for the copy cannot be made then.
        ArchiveException error = SaveWith(document, (path, write) =>
        {
            File.SetUnixFileMode(work.At("spill"), UnixFileMode.UserRead | UnixFileMode.UserExecute);
            FailPartWay(path, write);
        });

        File.SetUnixFileMode(work.At("spill"), OwnerOnly);
        string folder = Assert.Single(Directory.GetDirectories(work.At("spill")));
        string kept = Path.Join(folder, "new-archive.zip");
        Assert.Contains(kept, error.Message);
        Age(Path.Join(folder, "lock"));
        ArchiveSpillFolder.Create(work.At("spill")).Dispose();
        AssertNewArchive(kept);
    }

    [Fact]
    public void AnotherFileOfTheSameLengthAndTime_IsAChange()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        using ArchiveDocument document = OpenWithDeletion(work);
        string path = work.At("in/a.zip");
        DateTime time = File.GetLastWriteTimeUtc(path);
        File.Copy(path, work.At("in/other.zip"));
        File.SetLastWriteTimeUtc(work.At("in/other.zip"), time);
        Assert.False(document.ChangedOnDisk());

        File.Move(work.At("in/other.zip"), path, overwrite: true);

        Assert.True(document.ChangedOnDisk());
    }
}
