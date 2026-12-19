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
    [Fact]
    public void LocalFoldsIgnoreStringsAndPreserveTrailingText()
    {
        const string source = "class C\n{\n  string s = \"{ }\"; // {\n  void M() {\n  }\n};";
        using var area = new TextArea { Document = new TextDocument(source) };
        using var folds = new CodeFolds(area);
        folds.UpdateLocal("x.cs");
        var regions = area.FoldingManager!.AllFoldings.ToArray();
        Assert.Equal(2, regions.Length);
        Assert.Equal(source.LastIndexOf('}') + 1, regions[0].EndOffset);
        area.CaretOffset = 0;
        Assert.True(folds.Toggle());
        folds.UpdateLocal("x.cs");
        Assert.True(area.FoldingManager.AllFoldings.First().IsFolded);
    }

    [Theory]
    [InlineData("main.go", "func Save() {\n    s := `}`\n}\n")]
    [InlineData("main.mts", "function save() {\n    let s = `}`;\n}\n")]
    [InlineData("service.cs", "void Save()\n{\n    var s = \"}\"; // {\n}\n")]
    public void Server_refresh_keeps_a_single_collapsed_brace_region(string path, string text)
    {
        using var area = new TextArea { Document = new TextDocument(text) };
        using var folds = new CodeFolds(area);
        folds.UpdateLocal(path);
        Assert.True(folds.Toggle());
        int line = path.EndsWith(".cs", StringComparison.Ordinal) ? 1 : 0;
        folds.Update(JsonSerializer.SerializeToElement(new[] { new { startLine = line, endLine = line + 2 } }), path);
        var fold = Assert.Single(area.FoldingManager!.AllFoldings);
        Assert.True(fold.IsFolded);
        Assert.Equal(0, area.Document!.GetLineByOffset(fold.StartOffset).Offset);
        Assert.Equal(text.LastIndexOf('}') + 1, fold.EndOffset);
        Assert.Contains("{...}", fold.Title);
    }
}
