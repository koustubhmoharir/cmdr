using Csvedit.Core.Formulas;
using Csvedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;

namespace Csvedit.Tests;

public sealed class ViewStateTests
{
    [Fact]
    public void Cell_and_viewport_round_trip_and_missing_cell_clamps()
    {
        using var fixture = new WindowFixture();
        var file = fixture.Opened("data.csv", "a,b\n1,2\n3,4\n");
        var queue = new PostQueue();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var host = new FakeEditorHost(app);
        var window = new MainWindow(file, host, file.Guess.Layout!, 0, new LayoutMemory(null), queue.Post, (_, _) => () => { }, watchDisk: false);
        host.Window = window;
        using var session = new CsvEditorSession(window, file.Path);
        queue.WaitUntil(() => window.Document.Index.Complete);
        window.DocumentChanged();
        var state = (IEditorViewState)session;
        var p = window.Model.Position;
        p.Row = 1;
        p.Column = 1;
        p.FirstRow = 1;
        string saved = state.CaptureViewState();
        p.Row = 0;
        p.Column = 0;
        state.RestoreViewState(saved);
        Assert.Equal(1, p.Row);
        Assert.Equal(1, p.Column);
        state.RestoreViewState("invalid");
        Assert.Equal(1, p.Row);
        state.RestoreViewState("{\"Version\":1,\"Row\":999,\"Column\":{\"IsFormula\":false,\"Index\":999},\"Frozen\":0}");
        Assert.Equal(window.Model.Layout.RowCount - 1, p.Row);
        Assert.Equal(window.Model.Map.ViewOfFile(window.Model.Map.FileColumnCount - 1), p.Column);
    }
}
