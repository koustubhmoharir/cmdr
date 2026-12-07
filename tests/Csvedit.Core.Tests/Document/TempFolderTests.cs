using ProductionFolder = Csvedit.Core.Document.TempFolder;

namespace Csvedit.Core.Tests.Document;

/// <summary>
/// The per-document temp folder: its creation and deletion, and the cleanup of the folders whose owner is gone. One process holds the
/// locks: a lock held by a live folder in this process makes the folder "in use" for the cleanup, as another process's would.
/// </summary>
public sealed class TempFolderTests
{
    [Fact]
    public void Dispose_DeletesTheFolderWithItsFiles()
    {
        using var dir = new TempFolder();
        string root = dir.File("temp");
        ProductionFolder folder = ProductionFolder.Create(root);
        string path = folder.Path;
        File.WriteAllText(folder.NewFilePath("snapshot"), "bytes");
        Assert.True(Directory.Exists(path));

        folder.Dispose();

        Assert.False(Directory.Exists(path));
        Assert.Empty(Directory.GetDirectories(root));
    }

    [Fact]
    public void Create_MakesAFolderUnderTheRootWithALockFile()
    {
        using var dir = new TempFolder();
        string root = dir.File("temp");

        using ProductionFolder folder = ProductionFolder.Create(root);

        Assert.Equal(root, Path.GetDirectoryName(folder.Path));
        Assert.Equal(12, Path.GetFileName(folder.Path).Length);
        Assert.True(File.Exists(Path.Combine(folder.Path, "lock")));
        Assert.Equal(folder.Path, Path.GetDirectoryName(folder.NewFilePath("snapshot")));
    }

    [Fact]
    public void CleanupStale_DeletesAFolderWhoseLockIsFree()
    {
        using var dir = new TempFolder();
        string root = dir.File("temp");
        string stale = Path.Combine(root, "aaaaaaaaaaaa");
        Directory.CreateDirectory(stale);
        File.WriteAllText(Path.Combine(stale, "lock"), string.Empty);
        File.WriteAllText(Path.Combine(stale, "generation.csv"), "x");

        ProductionFolder.CleanupStale(root);

        Assert.False(Directory.Exists(stale));
    }

    [Fact]
    public void CleanupStale_DeletesAnOldFolderWithoutALockFile()
    {
        using var dir = new TempFolder();
        string root = dir.File("temp");
        string stale = Path.Combine(root, "bbbbbbbbbbbb");
        Directory.CreateDirectory(Path.Combine(stale, "inner"));
        File.WriteAllText(Path.Combine(stale, "snapshot.csv"), "x");
        // The folder's write time is set after its files are written (writing a file changes it).
        Directory.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddMinutes(-11));

        ProductionFolder.CleanupStale(root);

        Assert.False(Directory.Exists(stale));
    }

    [Fact]
    public void CleanupStale_KeepsARecentFolderWithoutALockFile()
    {
        // A folder being created has no lock file for a moment: a recent one is left alone.
        using var dir = new TempFolder();
        string root = dir.File("temp");
        string recent = Path.Combine(root, "cccccccccccc");
        Directory.CreateDirectory(recent);
        File.WriteAllText(Path.Combine(recent, "snapshot.csv"), "x");
        Directory.SetLastWriteTimeUtc(recent, DateTime.UtcNow.AddMinutes(-9));

        ProductionFolder.CleanupStale(root);

        Assert.True(Directory.Exists(recent));
    }

    [Fact]
    public void CleanupStale_SkipsAFolderWhoseLockIsHeld()
    {
        using var dir = new TempFolder();
        string root = dir.File("temp");
        using ProductionFolder live = ProductionFolder.Create(root);
        File.WriteAllText(live.NewFilePath("generation"), "x");

        ProductionFolder.CleanupStale(root);

        Assert.True(Directory.Exists(live.Path));
        Assert.Single(Directory.GetFiles(live.Path, "generation*"));
    }

    [Fact]
    public void CleanupStale_MissingRoot_DoesNothingAndDoesNotThrow()
    {
        using var dir = new TempFolder();

        ProductionFolder.CleanupStale(dir.File("absent"));

        Assert.False(Directory.Exists(dir.File("absent")));
    }
}
