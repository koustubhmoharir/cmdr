using Csvedit.Core.Formulas;
using Csvedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Views;

namespace Csvedit.Tests;

public class EditorSessionTests
{
    [Fact]
    public void MountedSessionKeepsFormulasAndFinishesSaveWhileInactive()
    {
        using var fixture = new WindowFixture();
        var file = fixture.Opened("data.csv", "a,b\n1,2\n");
        var queue = new PostQueue();
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(60, 10);
        var host = new FakeEditorHost(app);
        var window = new MainWindow(file, host, file.Guess.Layout!, 0, new LayoutMemory(null), queue.Post, (_, _) => () => { }, watchDisk: false);
        host.Window = window;
        using var session = new CsvEditorSession(window, file.Path);
        using var workspace = new Window();
        workspace.Add(window);
        queue.WaitUntil(() => window.Document.Index.Complete);
        int callbacks = 0;
        bool saved = false;
        TerminalHarness.RunWindow(app, workspace, 60, 10, () =>
        {
            session.Activate();
            var set = window.Document.Formulas;
            var id = ColumnId.Formula(set.NextId);
            var map = new ColumnMap(window.Model.Map.FileColumnCount, set.Placements.Append(id.Index).ToArray());
            var formula = FormulaParser.Parse("=1", map.View, id, 1).Formula!;
            window.Document.EditFormulas(set.Insert(0, "one", formula));
            window.Document.Edit(o => o.SetCells(0, 0, [["changed"]]));
            window.DocumentChanged();
            Assert.NotNull(session.LossWarning);
            long revision = session.Revision;
            session.Save(ok => { callbacks++; saved = ok; });
            session.Deactivate();
            queue.WaitUntil(() => callbacks != 0);
            Assert.True(saved);
            Assert.Equal(revision, session.Revision);
            Assert.Equal(1, callbacks);
            Assert.NotNull(session.LossWarning);
            Assert.Single(window.Document.Formulas.Columns);
            session.Activate();
            Assert.Single(window.Document.Formulas.Columns);
        });
    }

    [Fact]
    public void WindowHasNoTitleBarStartsTheGridAtRowZeroAndShowsThePositionOnTheMessageLine()
    {
        using var fixture = new WindowFixture();
        var file = fixture.Opened("hosted.csv", "name,size\nalpha,1\n");
        var queue = new PostQueue();
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(60, 10);
        var host = new FakeEditorHost(app);
        var window = new MainWindow(file, host, file.Guess.Layout!, 0, new LayoutMemory(null), queue.Post, (_, _) => () => { }, watchDisk: false);
        host.Window = window;
        using var session = new CsvEditorSession(window, file.Path);
        using var workspace = new Window { BorderStyle = LineStyle.None };
        workspace.Add(window);
        queue.WaitUntil(() => window.Document.Index.Complete);
        TerminalScreen screen = TerminalHarness.RunWindow(app, workspace, 60, 10, () => session.Activate())[0];

        // The column headers are the first row; the file name is not on screen; the position is the message line's right part.
        Assert.Contains("A Text", screen.Text(0), StringComparison.Ordinal);
        Assert.DoesNotContain("hosted.csv", screen.Text(0));
        Assert.Equal(window.PositionText(), WindowFixture.MessagePosition(screen.Line(WindowFixture.MessageRow)));
        workspace.Remove(window);
    }

    [Fact]
    public void DisposeCompletesPendingSaveOnce()
    {
        using var fixture = new WindowFixture();
        var file = fixture.Opened("pending.csv", "a,b\n1,2\n");
        var queue = new PostQueue();
        using IApplication app = Application.Create();
        var host = new FakeEditorHost(app);
        var window = new MainWindow(file, host, file.Guess.Layout!, 0, new LayoutMemory(null), queue.Post, (_, _) => () => { }, watchDisk: false);
        host.Window = window;
        var session = new CsvEditorSession(window, file.Path);
        int callbacks = 0;
        bool? result = null;
        session.Save(ok => { callbacks++; result = ok; });
        session.Dispose();
        queue.Drain();
        Assert.Equal(1, callbacks);
        Assert.False(result);
    }

}
