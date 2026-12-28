using Csvedit.Core;
using Csvedit.Core.Csv;
using Csvedit.Core.Document;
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
        Assert.Matches("^csvedit-[0-9a-f]{8}\\.tmp$", Path.GetFileName(folder.Path));
        Assert.True(File.Exists(Path.Combine(folder.Path, "lock")));
        Assert.Equal(folder.Path, Path.GetDirectoryName(folder.NewFilePath("snapshot")));
    }

    [Fact]
    public void CleanupStale_DeletesAFolderWhoseLockIsFree()
    {
        using var dir = new TempFolder();
        string root = dir.File("temp");
        string stale = Path.Combine(root, "csvedit-aaaaaaaa.tmp");
        Directory.CreateDirectory(stale);
        File.WriteAllText(Path.Combine(stale, "lock"), string.Empty);
        // A lock made a moment ago is not tried, since its maker may be about to take it.
        File.SetLastWriteTimeUtc(Path.Combine(stale, "lock"), DateTime.UtcNow.AddMinutes(-2));
        File.WriteAllText(Path.Combine(stale, "generation.csv"), "x");

        ProductionFolder.CleanupStale(root);

        Assert.False(Directory.Exists(stale));
    }

    [Fact]
    public void CleanupStale_DeletesAnOldFolderWithoutALockFile()
    {
        using var dir = new TempFolder();
        string root = dir.File("temp");
        string stale = Path.Combine(root, "csvedit-bbbbbbbb.tmp");
        Directory.CreateDirectory(Path.Combine(stale, "inner"));
        File.WriteAllText(Path.Combine(stale, "snapshot.csv"), "x");
        // The folder's write time is set after its files are written (writing a file changes it).
        Directory.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddMinutes(-61));

        ProductionFolder.CleanupStale(root);

        Assert.False(Directory.Exists(stale));
    }

    [Fact]
    public void CleanupStale_KeepsARecentFolderWithoutALockFile()
    {
        // A folder being created has no lock file for a moment: a recent one is left alone.
        using var dir = new TempFolder();
        string root = dir.File("temp");
        string recent = Path.Combine(root, "csvedit-cccccccc.tmp");
        Directory.CreateDirectory(recent);
        File.WriteAllText(Path.Combine(recent, "snapshot.csv"), "x");
        Directory.SetLastWriteTimeUtc(recent, DateTime.UtcNow.AddMinutes(-59));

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

    [Fact]
    public void FolderAndFiles_AreForTheUserOnly()
    {
        if (OperatingSystem.IsWindows()) return;
        using var dir = new TempFolder();
        using ProductionFolder folder = ProductionFolder.Create(dir.File("temp"));
        string path = folder.NewFilePath("snapshot");

        ProductionFolder.CreateFile(path).Dispose();

        UnixFileMode file = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        Assert.Equal(file | UnixFileMode.UserExecute, File.GetUnixFileMode(folder.Path));
        Assert.Equal(file, File.GetUnixFileMode(path));
        Assert.Equal(file, File.GetUnixFileMode(Path.Combine(folder.Path, "lock")));
    }

    [Fact]
    public void DocumentTempFiles_AreForTheUserOnlyInAFolderDirectlyInTheRoot()
    {
        if (OperatingSystem.IsWindows()) return;
        Assert.Equal(Path.GetTempPath(), new DocumentOptions().TempRoot);
        using var dir = new TempFolder();
        string root = dir.File("temp");
        string path = dir.File("data.csv");
        File.WriteAllText(path, "a,b\r\n1,2\r\n");
        var queue = new PostQueue();
        var layout = new CsvLayout(',', 0, true, CsvEncoding.Utf8, "\r\n", QuoteAll: false);
        var options = new DocumentOptions { TempRoot = root, MemorySnapshotLimit = 1 };
        using CsvDocument document = CsvDocument.Open(path, layout, queue.Post, options);
        queue.WaitUntil(() => document.Index.Complete);
        document.Edit(overlay => overlay.SetCells(0, 0, [["Z"]]));

        queue.Await(document.ConsolidateAsync());
        using FileStream formula = document.CreateFormulaTempFile();

        string folder = Assert.Single(Directory.GetDirectories(root));
        string[] files = Directory.GetFiles(folder);
        Assert.True(files.Length >= 3);
        UnixFileMode expected = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        Assert.All(files, file => Assert.Equal(expected, File.GetUnixFileMode(file)));
        Assert.Equal(expected, File.GetUnixFileMode(formula.SafeFileHandle));
    }

    [Fact]
    public void DefaultDiskBudget_AsksAboutTheTempFolderItself()
    {
        using var dir = new TempFolder();
        var asked = new List<string>();

        long budget = CsvDocument.DefaultDiskBudget(dir.Path, folder =>
        {
            asked.Add(folder);
            return 3L << 30;
        });

        Assert.Equal([dir.Path], asked);
        Assert.Equal(2L << 30, budget);
    }
}
