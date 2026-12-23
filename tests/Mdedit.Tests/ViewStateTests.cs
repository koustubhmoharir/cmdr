using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;

namespace Mdedit.Tests;

[Collection("Terminal GUI")]
public sealed class ViewStateTests
{
    [Theory]
    [InlineData("a.md")]
    [InlineData("a.adoc")]
    public void Source_position_round_trips_and_bad_state_is_ignored(string name)
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, "# heading\n\nhello world\n");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            IEditorFactory factory = name.EndsWith(".md") ? new MarkdownEditorFactory() : new AsciidocEditorFactory();
            using IEditorSession session = factory.Open(new FakeEditorHost(app), path, FileCreation.None)!;
            var view = (IEditorViewState)session;
            var window = (MainWindow)session.View;
            view.RestoreViewState("{\"Version\":1,\"Mode\":\"source\",\"Caret\":12,\"Top\":0,\"SourceTop\":0,\"Folds\":[]}");
            Assert.True(window.InEditMode);
            Assert.Equal(12, window.Editor.CaretOffset);
            string saved = view.CaptureViewState();
            Assert.DoesNotContain("hello world", saved);
            window.Editor.PlaceCaret(0, null);
            view.RestoreViewState(saved);
            Assert.Equal(12, window.Editor.CaretOffset);
            view.RestoreViewState("{\"Version\":1,\"Mode\":\"read\",\"Caret\":12,\"Top\":4,\"Folds\":[]}");
            Assert.Contains("\"Caret\":12", view.CaptureViewState());
            view.RestoreViewState(saved);
            view.RestoreViewState("{bad");
            Assert.Equal(12, window.Editor.CaretOffset);
            view.RestoreViewState("{\"Version\":1,\"Mode\":\"source\",\"Caret\":99999,\"Top\":0,\"Folds\":[]}");
            Assert.Equal(window.Editor.Buffer.Text.Length, window.Editor.CaretOffset);
        }
        finally { Directory.Delete(folder, true); }
    }
}
