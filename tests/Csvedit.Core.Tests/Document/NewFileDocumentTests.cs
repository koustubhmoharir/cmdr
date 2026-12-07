using System.Text;
using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Shared.Core;

namespace Csvedit.Core.Tests.Document;

/// <summary>
/// <see cref="CsvDocument.CreateNew"/> (the document of a file that does not exist yet) and <see cref="CsvDocument.AcceptDiskState"/> (the state on
/// disk taken as the one the base is compared with). The expected bytes are written out by hand.
/// </summary>
public sealed class NewFileDocumentTests
{
    private static readonly CsvLayout NewLayout = new(',', 0, false, CsvEncoding.Utf8, "\r\n", QuoteAll: false);

    private static readonly CsvLayout FileLayout = new(',', 0, true, CsvEncoding.Utf8, "\r\n", QuoteAll: false);

    private const string Plain = "a,b\r\n1,2\r\n3,4\r\n";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private static CsvDocument Open(TempFolder dir, PostQueue queue, string content)
    {
        string path = dir.File("data.csv");
        File.WriteAllText(path, content);
        CsvDocument document = CsvDocument.Open(path, FileLayout, queue.Post);
        queue.WaitUntil(() => document.Index.Complete);
        return document;
    }

    [Fact]
    public void CreateNew_HasOneEmptyRowAndIsDirtyFromTheStart()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();

        using CsvDocument document = CsvDocument.CreateNew(dir.File("new.csv"), NewLayout, queue.Post);

        Assert.Equal(1, document.RowCount);
        Assert.Equal(new[] { new[] { string.Empty } }, Enumerable.Range(0, document.RowCount).Select(row => document.Rows.Fields(row).ToArray()));
        Assert.True(document.Index.Complete);
        Assert.True(document.IsDirty);
        Assert.Equal(DiskChange.Unchanged, document.CheckDisk());
        Assert.False(File.Exists(dir.File("new.csv")));
    }

    [Fact]
    public void CreateNew_UndoDoesNotRemoveTheRow()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = CsvDocument.CreateNew(dir.File("new.csv"), NewLayout, queue.Post);

        Assert.False(document.Undo());

        Assert.Equal(1, document.RowCount);
        Assert.True(document.IsDirty);
    }

    [Fact]
    public void CreateNew_SaveWritesTheTypedValueWithTheLayoutsNewline()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = CsvDocument.CreateNew(dir.File("new.csv"), NewLayout, queue.Post);
        document.Edit(overlay => overlay.SetCells(0, 0, [["value"]]));

        queue.Await(document.SaveAsync());
        queue.WaitUntil(() => document.Index.Complete);

        Assert.Equal(Utf8.GetBytes("value\r\n"), File.ReadAllBytes(dir.File("new.csv")));
        Assert.False(document.IsDirty);
        Assert.Equal(DiskChange.Unchanged, document.CheckDisk());
    }

    [Fact]
    public void CreateNew_SaveWithoutAnEditWritesTheNewlineOnly()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = CsvDocument.CreateNew(dir.File("new.csv"), NewLayout, queue.Post);

        queue.Await(document.SaveAsync());

        Assert.Equal(Utf8.GetBytes("\r\n"), File.ReadAllBytes(dir.File("new.csv")));
    }

    [Fact]
    public void CreateNew_CheckDiskReportsChangedWhenTheFileAppearsAfterwards()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = CsvDocument.CreateNew(dir.File("new.csv"), NewLayout, queue.Post);

        File.WriteAllText(dir.File("new.csv"), "someone else\r\n", Utf8);

        Assert.Equal(DiskChange.Changed, document.CheckDisk());
    }

    [Fact]
    public void CreateNew_WithAHeaderOrSkippedLines_Throws()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();

        Assert.Throws<ArgumentException>(() => CsvDocument.CreateNew(dir.File("a.csv"), FileLayout, queue.Post));
        Assert.Throws<ArgumentException>(() => CsvDocument.CreateNew(dir.File("b.csv"), NewLayout with { SkipLines = 1 }, queue.Post));
    }

    [Fact]
    public void AcceptDiskState_AfterAChange_CheckDiskIsUnchangedAndTheSaveOverwritesTheFile()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Plain);
        document.Edit(overlay => overlay.SetCells(0, 0, [["X"]]));
        string path = dir.File("data.csv");
        File.WriteAllText(path, "changed elsewhere\r\n", Utf8);
        Assert.Equal(DiskChange.Changed, document.CheckDisk());

        document.AcceptDiskState();

        Assert.Equal(DiskChange.Unchanged, document.CheckDisk());
        queue.Await(document.SaveAsync());
        Assert.Equal(Utf8.GetBytes("a,b\r\nX,2\r\n3,4\r\n"), File.ReadAllBytes(path));
    }

    [Fact]
    public void AcceptDiskState_AfterADeletion_CheckDiskIsUnchangedAndTheSaveWritesTheFileAgain()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Plain);
        document.Edit(overlay => overlay.SetCells(0, 0, [["X"]]));
        string path = dir.File("data.csv");
        File.Delete(path);
        Assert.Equal(DiskChange.Deleted, document.CheckDisk());

        document.AcceptDiskState();

        Assert.Equal(DiskChange.Unchanged, document.CheckDisk());
        queue.Await(document.SaveAsync());
        Assert.Equal(Utf8.GetBytes("a,b\r\nX,2\r\n3,4\r\n"), File.ReadAllBytes(path));
        Assert.Equal(DiskChange.Unchanged, document.CheckDisk());
    }

    [Fact]
    public void AcceptDiskState_DuringASave_Throws()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = CsvDocument.CreateNew(dir.File("new.csv"), NewLayout, queue.Post);
        Task save = document.SaveAsync();

        Assert.Throws<InvalidOperationException>(() => document.AcceptDiskState());

        queue.Await(save);
    }
}
