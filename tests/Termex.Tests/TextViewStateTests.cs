using System.Text.Json;
using Shared.Tui;
using Terminal.Gui.App;
using Termex;

namespace Termex.Tests;

public sealed class TextViewStateTests
{
    [Fact]
    public void Restores_nondefault_position_and_fold()
    {
        Run("class C {\n  void M() {\n    Work();\n  }\n}\n" + string.Join("\n", Enumerable.Repeat(new string('x', 120), 60)), (app, session, done) =>
        {
            var area = session.Editor.Area;
            if (area.WordWrap) app.Keyboard.RaiseKeyDownEvent(Terminal.Gui.Input.Key.W.WithAlt);
            session.GoToLine(1, 0);
            app.Keyboard.RaiseKeyDownEvent(Terminal.Gui.Input.Key.Z.WithAlt);
            session.GoToLine(35, 45);
            area.Viewport = area.Viewport with { X = 10, Y = 20 };
            string state = session.CaptureViewState();
            Assert.DoesNotContain("Work", state);
            using var json = JsonDocument.Parse(state);
            Assert.NotEmpty(json.RootElement.GetProperty("Folds").EnumerateArray());
            int x = area.Viewport.X, y = area.Viewport.Y;
            Assert.True(x > 0);
            Assert.True(y > 0);
            session.GoToLine(1, 0);
            app.Keyboard.RaiseKeyDownEvent(Terminal.Gui.Input.Key.D0.WithAlt);
            session.GoToLine(2, 0);
            session.Deactivate();
            session.RestoreViewState(state);
            session.Activate();
            app.LayoutAndDraw();
            var pos = area.Document!.GetLocation(area.CaretOffset);
            Assert.Equal(35, pos.Line);
            Assert.Equal(46, pos.Column);
            Assert.Equal(x, area.Viewport.X);
            Assert.Equal(y, area.Viewport.Y);
            session.GoToLine(34, 40);
            using var restored = JsonDocument.Parse(session.CaptureViewState());
            Assert.NotEmpty(restored.RootElement.GetProperty("Folds").EnumerateArray());
            done();
        });
    }

    [Fact]
    public void The_language_of_the_path_alone_is_kept_and_taken_back()
    {
        string state = "";
        Run("x", (app, session, done) =>
        {
            SyntaxChoices choices = SyntaxChoices.For(app);
            Assert.DoesNotContain("Language", session.CaptureViewState());
            choices.Choose(session.Path, true, "json");
            state = session.CaptureViewState();
            done();
        });
        Assert.Contains("\"Language\":\"json\"", state);

        Run("x", (app, session, done) =>
        {
            session.Deactivate();
            session.RestoreViewState(state);
            session.Activate();
            Assert.Equal("Json", session.Editor.Area.HighlightingDefinition?.Name);
            done();
        });

        Run("x", (app, session, done) =>
        {
            session.RestoreViewState(state.Replace("json", "cobol"));
            Assert.Null(SyntaxChoices.For(app).PathChoice(session.Path));
            Assert.Equal("C#", session.Editor.Area.HighlightingDefinition?.Name);
            done();
        });
    }

    [Fact]
    public void Changed_file_clamps_caret()
    {
        Run("short\nend", (app, session, done) => {
            session.Deactivate();
            session.RestoreViewState("{\"Version\":1,\"Line\":100,\"Column\":100,\"X\":0,\"Y\":0,\"Folds\":[]}");
            session.Activate();
            var pos = session.Editor.Area.Document!.GetLocation(session.Editor.Area.CaretOffset);
            Assert.Equal(2, pos.Line);
            Assert.Equal(4, pos.Column);
            done();
        });
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{\"Version\":99,\"Line\":1,\"Column\":0,\"X\":0,\"Y\":0,\"Folds\":[]}")]
    [InlineData("{\"Version\":1,\"Line\":-1,\"Column\":0,\"X\":0,\"Y\":0,\"Folds\":[]}")]
    public void Invalid_state_is_ignored(string state)
    {
        Run("first\nsecond", (app, session, done) => {
            session.GoToLine(2, 2);
            session.Deactivate();
            session.RestoreViewState(state);
            session.Activate();
            Assert.Equal(2, session.Editor.Area.Document!.GetLocation(session.Editor.Area.CaretOffset).Line);
            done();
        });
    }

    private static void Run(string text, Action<IApplication, TextEditorSession, Action> test)
    {
        string path = Path.Combine(Path.GetTempPath(), $"termex-state-{Guid.NewGuid():N}.cs");
        try {
            File.WriteAllText(path, text);
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            using var workspace = new Workspace(app, [new TextEditorFactory()], Path.GetDirectoryName(path)!, null);
            UiScenario.Run(app, workspace, Steps);
            IEnumerable<bool> Steps()
            {
                Assert.True(workspace.Open(path));
                app.LayoutAndDraw();
                bool finished = false;
                test(app, Assert.IsType<TextEditorSession>(workspace.Active), () => finished = true);
                foreach (bool tick in UiScenario.Until(() => finished)) yield return tick;
            }
        } finally { File.Delete(path); }
    }
}
