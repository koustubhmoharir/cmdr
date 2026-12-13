using Cfgedit.Tui;
using Csvedit.Tui;
using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Termex.Tests;

public class IntegrationTests
{
    [Fact]
    public void MixedEditorsStayMountedAcrossKeyboardSwitches()
    {
        string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string md = Path.Combine(dir, "readme.md"), cfg = Path.Combine(dir, "config.json"), txt = Path.Combine(dir, "notes.txt");
            File.WriteAllText(md, "# Hello\n");
            File.WriteAllText(cfg, "{\"hello\": true}\n");
            File.WriteAllText(txt, "hello\n");
            string csv = Path.Combine(dir, "data.csv");
            File.WriteAllText(csv, "a,b,c\n1,2,3\n");
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(100, 30);
            IEditorFactory[] factories = [new MarkdownEditorFactory(), new ConfigEditorFactory([]), new CsvEditorFactory(), new TextEditorFactory()];
            using var workspace = new Workspace(app, factories, dir, null);
            Exception? error = null;
            app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
            {
                try
                {
                    Assert.True(workspace.Open(md));
                    Assert.True(workspace.Open(cfg));
                    Assert.True(workspace.Open(txt));
                    var text = Assert.IsType<TextEditorSession>(workspace.Active);
                    app.Keyboard.RaiseKeyDownEvent(Key.X);
                    Assert.True(text.IsDirty);
                    Assert.True(workspace.Open(csv));
                    Assert.Equal(4, workspace.Sessions.Count);
                    var sessions = workspace.Sessions.ToArray();
                    app.Keyboard.RaiseKeyDownEvent(Key.PageUp.WithCtrl);
                    Assert.Same(sessions[2], workspace.Active);
                    Assert.True(text.IsDirty);
                    app.Keyboard.RaiseKeyDownEvent(Key.PageUp.WithCtrl);
                    Assert.Same(sessions[1], workspace.Active);
                    app.Keyboard.RaiseKeyDownEvent(Key.PageUp.WithCtrl);
                    Assert.Same(sessions[0], workspace.Active);
                    app.Keyboard.RaiseKeyDownEvent(Key.PageUp.WithCtrl);
                    Assert.Null(workspace.Active);
                    app.Keyboard.RaiseKeyDownEvent(Key.PageUp.WithCtrl);
                    Assert.Same(sessions[3], workspace.Active);

                    // The rule is on screen row 1, and the active editor starts on row 2, whichever editor it is.
                    app.LayoutAndDraw();
                    Assert.Equal(1, workspace.SubViews.OfType<TabRule>().Single().FrameToScreen().Y);
                    Assert.Equal(2, workspace.Active!.View.FrameToScreen().Y);
                    Assert.Equal(new string('─', 100), string.Concat(Enumerable.Range(0, 100).Select(c => app.Driver!.Contents![1, c].Grapheme)));
                    Assert.All(sessions, s => Assert.NotNull(s.View.SuperView));
                    Assert.True(factories.Single(f => f.Id == "csv").Matches("DATA.CSV"));
                }
                catch (Exception ex) { error = ex; }
                finally { app.RequestStop(workspace); }
                return false;
            });
            app.Run(workspace);
            if (error != null) throw error;
        }
        finally { Directory.Delete(dir, true); }
    }
}
