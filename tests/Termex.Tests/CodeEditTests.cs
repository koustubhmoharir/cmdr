using System.Text.Json;
using Shared.Tui;
using Terminal.Gui.Editor.Document;
using Terminal.Gui.ViewBase;

namespace Termex.Tests;

public class CodeEditTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public void CompletionAndImportAreOneUndo()
    {
        using var area = new TextArea { Document = new TextDocument("using X;\nclass C { Foo }") };
        using var parent = new View();
        using var completion = new CodeCompletion(area, parent);
        area.CaretOffset = area.Document!.Text.IndexOf("Foo", StringComparison.Ordinal) + 3;
        completion.Show(Json("[{\"label\":\"Foobar\"}]"), _ => { });
        Assert.True(completion.Apply(Json("""
            {"label":"Foobar","textEdit":{"range":{"start":{"line":1,"character":10},"end":{"line":1,"character":13}},"newText":"Foobar"},
             "additionalTextEdits":[{"range":{"start":{"line":0,"character":0},"end":{"line":0,"character":0}},"newText":"using Y;\n"}]}
            """)));
        Assert.Equal("using Y;\nusing X;\nclass C { Foobar }", area.Document.Text);
        area.Document.UndoStack.Undo();
        Assert.Equal("using X;\nclass C { Foo }", area.Document.Text);
    }

    [Fact]
    public void CompletionRejectsSurrogateBoundaryWithoutMutation()
    {
        using var area = new TextArea { Document = new TextDocument("a😀b") };
        using var parent = new View();
        using var completion = new CodeCompletion(area, parent);
        Assert.False(completion.Apply(Json("""
            {"label":"x","textEdit":{"range":{"start":{"line":0,"character":2},"end":{"line":0,"character":3}},"newText":"x"}}
            """)));
        Assert.Equal("a😀b", area.Document!.Text);
    }

    [Fact]
    public void CompletionRejectsOverlappingAdditionalEdit()
    {
        using var area = new TextArea { Document = new TextDocument("abcdef") };
        using var parent = new View();
        using var completion = new CodeCompletion(area, parent);
        Assert.False(completion.Apply(Json("""
            {"label":"x","textEdit":{"range":{"start":{"line":0,"character":1},"end":{"line":0,"character":4}},"newText":"x"},
             "additionalTextEdits":[{"range":{"start":{"line":0,"character":3},"end":{"line":0,"character":5}},"newText":"y"}]}
            """)));
        Assert.Equal("abcdef", area.Document!.Text);
    }
    [Fact]
    public void NestedFoldsSurviveRefreshAndReveal()
    {
        using var area = new TextArea { Document = new TextDocument("a\nb\nc\nd\ne") };
        using var folds = new CodeFolds(area);
        var ranges = Json("[{\"startLine\":0,\"endLine\":4},{\"startLine\":1,\"endLine\":3}]");
        folds.Update(ranges);
        area.CaretOffset = area.Document!.GetLineByNumber(2).Offset;
        Assert.True(folds.Toggle());
        Assert.Single(area.FoldingManager!.AllFoldings, f => f.IsFolded);
        folds.Update(ranges);
        Assert.Single(area.FoldingManager!.AllFoldings, f => f.IsFolded);
        folds.Reveal(3);
        Assert.DoesNotContain(area.FoldingManager!.AllFoldings, f => f.IsFolded);
    }
}
