using Cfgedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;

namespace Cfgedit.Tests;

[Collection("Terminal GUI")]
public sealed class ViewStateTests
{
    private sealed class Host(IApplication app) : IEditorHost
    {
        public IApplication App => app;
        public void Browse() { }
        public void Quit() { }
        public void Close(IEditorSession session) { }
        public void Navigate(string path, string? fragment) { }
        public void History(bool forward) { }
    }

    [Fact]
    public void Tree_position_round_trips_without_document_values_and_clamps_changed_paths()
    {
        string path = Path.Combine(Path.GetTempPath(), $"cfg-state-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{\"alpha\": {\"secret\": 123}, \"beta\": 456}");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            using IEditorSession session = new ConfigEditorFactory([]).Open(new Host(app), path, FileCreation.None)!;
            var window = (MainWindow)session.View;
            var state = (IEditorViewState)session;
            var node = window.Controller.Document.Root.Children[0].Children.Last();
            window.Tree.RevealPart(node.Path, 0);
            string saved = state.CaptureViewState();
            Assert.DoesNotContain("secret", saved);
            window.Tree.MoveCursorTo(window.Controller.Document.Root.Path, false, 0);
            state.RestoreViewState(saved);
            Assert.Equal(node.Path, window.Tree.CursorNode!.Path);
            state.RestoreViewState("{bad");
            Assert.Equal(node.Path, window.Tree.CursorNode!.Path);
            state.RestoreViewState("{\"Version\":1,\"Mode\":\"tree\",\"Tree\":{\"Selected\":[999],\"Collapsed\":[]}}");
            Assert.NotNull(window.Tree.CursorNode);
        }
        finally { File.Delete(path); }
    }
}
