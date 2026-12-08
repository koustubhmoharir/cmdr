using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Shared.Core;

namespace Csvedit.Core.Tests.Document;

/// <summary>
/// <see cref="CsvDocument"/>: opening and the index, the snapshot taken at the first edit, the external-change checks, the save and its
/// result, and the temp-file snapshot. Expected bytes and rows are written out by hand, not taken from the code under test.
/// </summary>
public sealed class CsvDocumentTests
{
    private static readonly CsvLayout Layout = new(',', 0, true, CsvEncoding.Utf8, "\r\n", QuoteAll: false);

    private const string Plain = "a,b\r\n1,2\r\n3,4\r\n";

    private static CsvDocument Open(TempFolder dir, PostQueue queue, string content, DocumentOptions? options = null, string name = "data.csv")
    {
        string path = dir.File(name);
        File.WriteAllText(path, content);
        CsvDocument document = CsvDocument.Open(path, Layout, queue.Post, options);
        queue.WaitUntil(() => document.Index.Complete);
        return document;
    }

    private static List<string[]> Rows(CsvDocument document) =>
        Enumerable.Range(0, document.RowCount).Select(row => document.Rows.Fields(row).ToArray()).ToList();

    private static void SetCell(CsvDocument document, int row, int column, string value) =>
        document.Edit(overlay => overlay.SetCells(row, column, [[value]]));

    /// <summary>Saves and waits for the completed save and the re-index of the saved file (the swap posts the new scan's batches).</summary>
    private static void SaveAndWait(CsvDocument document, PostQueue queue)
    {
        queue.Await(document.SaveAsync());
        queue.WaitUntil(() => document.Index.Complete);
    }

    [Fact]
    public void Open_IndexesTheRowsAndTheHeader()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();

        using CsvDocument document = Open(dir, queue, Plain);

        Assert.Equal(new[] { new[] { "1", "2" }, new[] { "3", "4" } }, Rows(document));
        Assert.Equal(new[] { "a", "b" }, document.Rows.HeaderFields);
        Assert.Equal(2, document.Index.RowCount);
        Assert.False(document.IsDirty);
        Assert.False(document.IsBusy);
        Assert.Null(document.Failure);
    }

    [Fact]
    public void Open_MissingFile_Throws()
    {
        using var dir = new TempFolder();

        Assert.Throws<FileNotFoundException>(() => CsvDocument.Open(dir.File("absent.csv"), Layout, _ => { }));
    }

    [Fact]
    public async Task Save_BeforeTheIndexIsComplete_Throws()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        string path = dir.File("data.csv");
        File.WriteAllText(path, Plain);
        using CsvDocument document = CsvDocument.Open(path, Layout, queue.Post);

        // The scan's batches are queued, not applied, so the index is still empty and not complete.
        Assert.False(document.Index.Complete);
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => document.SaveAsync());
        Assert.Equal("The file is still being read.", error.Message);
        Assert.False(document.IsBusy);
    }

    [Fact]
    public void Edit_TakesASnapshot_SoTheDocumentIsUnaffectedByAnOverwriteOfTheFile()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Plain);

        SetCell(document, 0, 1, "9");
        File.WriteAllText(dir.File("data.csv"), "x,y\r\nq,w\r\n");

        // The rows are read from the snapshot, not from the overwritten file.
        Assert.Equal(new[] { new[] { "1", "9" }, new[] { "3", "4" } }, Rows(document));
        Assert.True(document.IsDirty);
        Assert.Equal(DiskChange.Changed, document.CheckDisk());
    }

    [Fact]
    public void Save_AfterAnOverwriteOfTheFile_WritesTheSnapshotWithTheEdits()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Plain);
        SetCell(document, 0, 1, "9");
        File.WriteAllText(dir.File("data.csv"), "x,y\r\nq,w\r\n");

        Task save = document.SaveAsync();
        queue.Await(save);

        Assert.Equal("a,b\r\n1,9\r\n3,4\r\n", File.ReadAllText(dir.File("data.csv")));
    }

    [Fact]
    public void Edit_FileChangedSinceOpenWithTheSameLength_ThrowsAndChangesNothing()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Plain);
        string path = dir.File("data.csv");
        File.WriteAllText(path, "a,b\r\n5,6\r\n7,8\r\n");
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddHours(1));

        Assert.Throws<FileChangedException>(() => SetCell(document, 0, 0, "Z"));

        Assert.False(document.IsDirty);
        Assert.Equal(DiskChange.Changed, document.CheckDisk());
    }

    [Fact]
    public void Edit_FileChangedSinceOpenWithAnotherLength_ThrowsAndChangesNothing()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Plain);
        File.WriteAllText(dir.File("data.csv"), Plain + "5,6\r\n");

        Assert.Throws<FileChangedException>(() => SetCell(document, 0, 0, "Z"));

        Assert.False(document.IsDirty);
        Assert.Equal(2, document.RowCount);
    }

    [Fact]
    public async Task Save_FileChangedSinceOpenBeforeAnyEdit_ThrowsAndLeavesTheFile()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Plain);
        string changed = "a,b\r\n5,6\r\n7,8\r\n9,9\r\n";
        File.WriteAllText(dir.File("data.csv"), changed);

        await Assert.ThrowsAsync<FileChangedException>(() => document.SaveAsync());

        Assert.False(document.IsBusy);
        Assert.Equal(changed, File.ReadAllText(dir.File("data.csv")));
    }

    [Fact]
    public void Save_WritesTheEditedBytesAndKeepsUntouchedRowsByteIdentical()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        const string source = "a,b\r\n1,2\n\"3\",4\r\n";
        using CsvDocument document = Open(dir, queue, source);
        SetCell(document, 0, 0, "Z");

        Task save = document.SaveAsync();
        Assert.True(document.IsBusy);
        queue.Await(save);

        // The header and the third row keep their own bytes, quotes and line ends; the edited row gets the layout's line end.
        Assert.Equal("a,b\r\nZ,2\r\n\"3\",4\r\n", File.ReadAllText(dir.File("data.csv")));
        Assert.False(document.IsBusy);
        Assert.False(document.IsDirty);
        queue.WaitUntil(() => document.Index.Complete);
        Assert.Equal(2, document.RowCount);
        Assert.Equal(new[] { new[] { "Z", "2" }, new[] { "3", "4" } }, Rows(document));
        Assert.Equal(DiskChange.Unchanged, document.CheckDisk());
    }

    [Fact]
    public void Save_ThenEditAgain_SnapshotsTheSavedFile()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Plain);
        SetCell(document, 0, 0, "Z");
        SaveAndWait(document, queue);

        SetCell(document, 1, 1, "Q");
        File.WriteAllText(dir.File("data.csv"), "x\r\n");
        SaveAndWait(document, queue);

        Assert.Equal("a,b\r\nZ,2\r\n3,Q\r\n", File.ReadAllText(dir.File("data.csv")));
    }

    [Fact]
    public async Task Edit_WhileASaveRuns_Throws()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Plain);
        SetCell(document, 0, 0, "Z");

        // The save's completion is queued, so the save stays busy until the test drains the queue.
        Task save = document.SaveAsync();

        Assert.True(document.IsBusy);
        Assert.Throws<InvalidOperationException>(() => SetCell(document, 1, 0, "Y"));
        Assert.Throws<InvalidOperationException>(() => { document.Undo(); });
        Assert.Throws<InvalidOperationException>(() => { document.Redo(); });
        await Assert.ThrowsAsync<InvalidOperationException>(() => document.SaveAsync());

        queue.Await(save);
        Assert.False(document.IsBusy);
    }

    [Fact]
    public void Save_CancelledBeforeTheWrite_LeavesTheFileAndNoTempFile()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Plain);
        SetCell(document, 0, 0, "Z");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Task save = document.SaveAsync(cancellation.Token);

        Assert.ThrowsAny<OperationCanceledException>(() => queue.Await(save));
        Assert.False(document.IsBusy);
        Assert.True(document.IsDirty);
        Assert.Equal(Plain, File.ReadAllText(dir.File("data.csv")));
        Assert.Equal(new[] { dir.File("data.csv") }, Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void Edit_ThenUndo_RestoresTheRows()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Plain);
        long before = document.Version;

        SetCell(document, 1, 0, "Y");
        Assert.True(document.Version > before);
        Assert.True(document.Undo());

        Assert.False(document.IsDirty);
        Assert.Equal(new[] { new[] { "1", "2" }, new[] { "3", "4" } }, Rows(document));
    }

    [Fact]
    public void LargeFile_SnapshotIsATempFile_DeletedOnDispose()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        string tempRoot = dir.File("temp");
        var options = new DocumentOptions { TempRoot = tempRoot, MemorySnapshotLimit = 1 };
        CsvDocument document = Open(dir, queue, Plain, options);

        SetCell(document, 0, 0, "Z");

        string[] folders = Directory.GetDirectories(tempRoot);
        Assert.Single(folders);
        // The folder also holds its lock file; the snapshot is the one other file.
        Assert.Single(Directory.GetFiles(folders[0]), file => Path.GetFileName(file) != "lock");

        document.Dispose();

        Assert.Empty(Directory.GetDirectories(tempRoot));
        Assert.Empty(Directory.GetFiles(tempRoot, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void SmallFile_SnapshotIsInMemory_NoTempFileMade()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        string tempRoot = dir.File("temp");
        using CsvDocument document = Open(dir, queue, Plain, new DocumentOptions { TempRoot = tempRoot });

        SetCell(document, 0, 0, "Z");

        Assert.False(Directory.Exists(tempRoot));
    }

    [Fact]
    public void CheckDisk_TouchThatKeepsTheContent_IsUnchangedOnceTheOpenHashIsApplied()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Plain);
        string path = dir.File("data.csv");

        TouchThatKeepsTheContent(document, queue, path);

        // The base has taken the touched stat, so a second check compares the stat alone and finds it the same.
        Assert.Equal(DiskChange.Unchanged, document.CheckDisk());
    }

    [Fact]
    public void CheckDisk_TouchBeforeTheOpenHashIsApplied_IsChanged()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        string path = dir.File("data.csv");
        File.WriteAllText(path, Plain);
        using CsvDocument document = CsvDocument.Open(path, Layout, queue.Post);

        // The hash may be computed in the background by now, but it is posted, and it is applied only when the queue is pumped.
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddHours(1));

        Assert.Equal(DiskChange.Changed, document.CheckDisk());
    }

    [Fact]
    public void CheckDisk_SameLengthDifferentContent_IsChanged()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Plain);
        string path = dir.File("data.csv");
        TouchThatKeepsTheContent(document, queue, path);

        File.WriteAllText(path, "a,b\r\n1,9\r\n3,4\r\n");
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddHours(2));

        Assert.Equal(DiskChange.Changed, document.CheckDisk());
    }

    [Fact]
    public void CheckDisk_DifferentLength_IsChanged()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Plain);
        string path = dir.File("data.csv");
        TouchThatKeepsTheContent(document, queue, path);

        File.WriteAllText(path, Plain + "5,6\r\n");

        Assert.Equal(DiskChange.Changed, document.CheckDisk());
    }

    [Fact]
    public void CheckDisk_TouchOfAFileOverTheContentCheckLimit_IsChanged()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        var options = new DocumentOptions { ContentCheckLimit = 8 };
        using CsvDocument document = Open(dir, queue, Plain, options);
        string path = dir.File("data.csv");
        queue.Drain();

        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddHours(1));

        // No hash is taken for a file over the limit, so the touch is a change and nothing is pending to confirm it.
        Assert.Equal(DiskChange.Changed, document.CheckDisk());
    }

    [Fact]
    public void CheckDisk_TouchAfterASave_IsUnchangedBecauseTheSaveHashedWhatItWrote()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Plain);
        SetCell(document, 0, 0, "Z");
        SaveAndWait(document, queue);
        string path = dir.File("data.csv");

        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddHours(1));

        Assert.Equal(DiskChange.Unchanged, document.CheckDisk());
    }

    [Fact]
    public void CheckDisk_TouchAfterAcceptDiskState_IsChangedBecauseTheStatAloneDecidesUntilTheNextSave()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Plain);
        string path = dir.File("data.csv");
        TouchThatKeepsTheContent(document, queue, path);

        // A real change of the same length, which the user keeps with Keep mine (the base takes the file's stat as it is now).
        File.WriteAllText(path, "a,b\r\n1,9\r\n3,4\r\n");
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddHours(2));
        Assert.Equal(DiskChange.Changed, document.CheckDisk());
        document.AcceptDiskState();

        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddHours(1));

        Assert.Equal(DiskChange.Changed, document.CheckDisk());
    }

    /// <summary>
    /// Pumps the queue until the open-time hash of the base is applied: the background task posts it, and only the pump applies it. Then the file is
    /// touched (its write time moves, its content stays), and the check confirms the touch as Unchanged, so the base takes the touched stat.
    /// </summary>
    private static void TouchThatKeepsTheContent(CsvDocument document, PostQueue queue, string path)
    {
        queue.WaitUntil(() => ContentHashKnown(document));
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddHours(1));
        Assert.Equal(DiskChange.Unchanged, document.CheckDisk());
    }

    /// <summary>Whether the document holds the content hash of its base (applied only by the pump).</summary>
    private static bool ContentHashKnown(CsvDocument document) => document.HasContentHash;

    [Fact]
    public void CheckDisk_DeletedAfterTheFileIsDeleted()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Plain);

        File.Delete(dir.File("data.csv"));

        Assert.Equal(DiskChange.Deleted, document.CheckDisk());
    }

    [Fact]
    public void Dispose_IsIdempotent()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        CsvDocument document = Open(dir, queue, Plain);

        document.Dispose();
        document.Dispose();

        Assert.Throws<ObjectDisposedException>(() => document.CheckDisk());
    }
}
