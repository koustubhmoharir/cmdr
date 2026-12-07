using System.Text;
using Csvedit.Core.Csv;
using Csvedit.Core.Document;

namespace Csvedit.Core.Tests.Document;

/// <summary>
/// The skipped lines of a document: their text (<see cref="CsvDocument.SkippedText"/>), and the skip count the layout takes after a save that
/// replaces them, also after a consolidation. Expected bytes are written out by hand.
/// </summary>
public sealed class SkippedLinesTests
{
    private const string Body = "id,name\r\n1,a\r\n2,b\r\n";

    private static CsvLayout Layout(int skip, CsvEncoding encoding = CsvEncoding.Utf8) =>
        new(',', skip, true, encoding, "\r\n", QuoteAll: false);

    private static CsvDocument Open(TempFolder dir, PostQueue queue, byte[] content, CsvLayout layout)
    {
        string path = dir.File("data.csv");
        File.WriteAllBytes(path, content);
        CsvDocument document = CsvDocument.Open(path, layout, queue.Post);
        queue.WaitUntil(() => document.Index.Complete);
        return document;
    }

    private static byte[] Utf8(string text) => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);

    private static List<string[]> Rows(CsvDocument document) =>
        Enumerable.Range(0, document.RowCount).Select(row => document.Rows.Fields(row).ToArray()).ToList();

    [Fact]
    public void SkippedText_IsTheBaseLinesBeforeTheDataWhenNotEdited()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();

        using CsvDocument document = Open(dir, queue, Utf8("Title line\r\nAnother\r\n" + Body), Layout(2));

        Assert.Equal("Title line\r\nAnother\r\n", document.SkippedText());
    }

    [Fact]
    public void SkippedText_IsEmptyWithoutSkippedLines()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();

        using CsvDocument document = Open(dir, queue, Utf8(Body), Layout(0));

        Assert.Equal(string.Empty, document.SkippedText());
    }

    [Fact]
    public void SkippedText_IsTheEditedTextOnceEdited()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Utf8("Title\r\n" + Body), Layout(1));

        document.Edit(overlay => overlay.SetSkippedText("Edited A\nEdited B"));

        Assert.Equal("Edited A\nEdited B", document.SkippedText());
    }

    [Fact]
    public void SkippedText_Utf16_DecodesTheBaseLines()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        byte[] bom = [0xFF, 0xFE];
        byte[] content = [.. bom, .. Encoding.Unicode.GetBytes("Titre é\r\nid,name\r\n1,a\r\n")];

        using CsvDocument document = Open(dir, queue, content, Layout(1, CsvEncoding.Utf16LE));

        Assert.Equal("Titre é\r\n", document.SkippedText());
    }

    [Fact]
    public async Task Save_WithEditedSkippedLines_WritesThemAndSetsTheSkipCount()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Utf8("Old title\r\n" + Body), Layout(1));
        document.Edit(overlay => overlay.SetSkippedText("New A\nNew B"));

        queue.Await(document.SaveAsync());
        queue.WaitUntil(() => document.Index.Complete);

        // The text is written as is, and the last line gets the file's newline: two physical lines.
        Assert.Equal("New A\nNew B\r\n" + Body, File.ReadAllText(dir.File("data.csv")));
        Assert.Equal(2, document.Layout.SkipLines);
        Assert.Equal(new[] { new[] { "1", "a" }, new[] { "2", "b" } }, Rows(document));
        Assert.Equal(new[] { "id", "name" }, document.Rows.HeaderFields);
        Assert.False(document.IsDirty);
    }

    [Fact]
    public async Task Save_WithTheSkippedLinesRemoved_SetsTheSkipCountToZero()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Utf8("Old title\r\n" + Body), Layout(1));
        document.Edit(overlay => overlay.SetSkippedText(string.Empty));

        queue.Await(document.SaveAsync());
        queue.WaitUntil(() => document.Index.Complete);

        Assert.Equal(Body, File.ReadAllText(dir.File("data.csv")));
        Assert.Equal(0, document.Layout.SkipLines);
        Assert.Equal(new[] { new[] { "1", "a" }, new[] { "2", "b" } }, Rows(document));
    }

    [Fact]
    public async Task Save_WithoutSkippedEdits_KeepsTheSkipCount()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Utf8("Old title\r\n" + Body), Layout(1));
        document.Edit(overlay => overlay.SetCells(0, 0, [["9"]]));

        queue.Await(document.SaveAsync());
        queue.WaitUntil(() => document.Index.Complete);

        Assert.Equal("Old title\r\n" + Body.Replace("1,a", "9,a"), File.ReadAllText(dir.File("data.csv")));
        Assert.Equal(1, document.Layout.SkipLines);
    }

    [Fact]
    public async Task Save_AfterAConsolidation_CountsTheSkippedLinesOfTheConsolidatedBase()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Utf8("Old title\r\n" + Body), Layout(1));
        document.Edit(overlay => overlay.SetSkippedText("A\nB\nC"));

        queue.Await(document.ConsolidateAsync());
        queue.WaitUntil(() => document.Index.Complete);
        queue.Await(document.SaveAsync());
        queue.WaitUntil(() => document.Index.Complete);

        Assert.Equal("A\nB\nC\r\n" + Body, File.ReadAllText(dir.File("data.csv")));
        Assert.Equal(3, document.Layout.SkipLines);
        Assert.Equal(new[] { new[] { "1", "a" }, new[] { "2", "b" } }, Rows(document));
    }

    [Fact]
    public async Task Save_Utf16_CountsTheSkippedLinesAsTheFileHoldsThem()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        byte[] bom = [0xFF, 0xFE];
        byte[] content = [.. bom, .. Encoding.Unicode.GetBytes("Titre\r\nid,name\r\n1,a\r\n")];
        using CsvDocument document = Open(dir, queue, content, Layout(1, CsvEncoding.Utf16LE));
        document.Edit(overlay => overlay.SetSkippedText("X\r\nY"));

        queue.Await(document.SaveAsync());
        queue.WaitUntil(() => document.Index.Complete);

        byte[] expected = [.. bom, .. Encoding.Unicode.GetBytes("X\r\nY\r\nid,name\r\n1,a\r\n")];
        Assert.Equal(expected, File.ReadAllBytes(dir.File("data.csv")));
        Assert.Equal(2, document.Layout.SkipLines);
    }
}
