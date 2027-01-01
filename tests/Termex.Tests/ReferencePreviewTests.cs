using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Termex.Lsp;

namespace Termex.Tests;

public sealed class ReferencePreviewTests
{
    [Fact]
    public void Go_to_line_from_reference_preview_and_find_bar()
    {
        string folder = Directory.CreateTempSubdirectory("termex-reference-goto").FullName;
        string file = Path.Combine(folder, "source.txt");
        File.WriteAllText(file, new string('x', 5000) + "\nsecond\nthird\n");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, null);
            UiScenario.Run(app, workspace, Steps);
            IEnumerable<bool> Steps()
            {
                Assert.True(workspace.Open(file));
                var references = new ReferenceView(folder, [new CodeLocation(file, new Position(0, 0))], ["x"]) { Symbol = "x" };
                workspace.ShowReferences(references, file, 1, new CancellationTokenSource());
                yield return true;
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
                var preview = references.SubViews.OfType<FilePreview>().Single();
                foreach (bool tick in UiScenario.Until(() => preview.IsShown, "Reference preview")) yield return tick;
                app.Keyboard.RaiseKeyDownEvent(Key.G.WithCtrl);
                yield return true;
                Assert.IsType<TextInputDialog>(DialogScope.Of(preview)!.TopDialog);
                app.Keyboard.RaiseKeyDownEvent(Key.D2);
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                foreach (bool tick in UiScenario.Until(() => DialogScope.Of(preview)!.TopDialog == null, "Go to line")) yield return tick;
                Assert.Contains("2:1", preview.StatusText());
                app.Keyboard.RaiseKeyDownEvent(Key.F.WithCtrl);
                yield return true;
                app.Keyboard.RaiseKeyDownEvent(Key.G.WithCtrl);
                yield return true;
                Assert.IsType<TextInputDialog>(DialogScope.Of(preview)!.TopDialog);
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                foreach (bool tick in UiScenario.Until(() => DialogScope.Of(preview)!.TopDialog == null, "Cancelled go to line")) yield return tick;
                Assert.Contains("2:1", preview.StatusText());
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Reference_preview_hints_name_formatted_for_xml_and_json()
    {
        string folder = Directory.CreateTempSubdirectory("termex-reference-format").FullName;
        string file = Path.Combine(folder, "source.json");
        File.WriteAllText(file, "[1]\n");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(100, 25);
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, null);
            UiScenario.Run(app, workspace, Steps);

            IEnumerable<bool> Steps()
            {
                Assert.True(workspace.Open(file));
                var references = new ReferenceView(folder, [new CodeLocation(file, new Position(0, 1))], ["[1]"]) { Symbol = "1" };
                workspace.ShowReferences(references, file, 1, new CancellationTokenSource());
                yield return true;
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
                var preview = references.SubViews.OfType<FilePreview>().Single();
                foreach (bool tick in UiScenario.Until(() => preview.IsShown, "Reference preview")) yield return tick;
                var hints = references.SubViews.OfType<HintsLine>().Single();
                Assert.Contains("^F Find  Alt+⇧F Formatted  ^G", UiScenario.Row(app, hints.FrameToScreen().Y), StringComparison.Ordinal);
                app.Keyboard.RaiseKeyDownEvent(Key.F.WithAlt.WithShift);
                foreach (bool tick in UiScenario.Until(() => preview.Area.Text.StartsWith("[\n", StringComparison.Ordinal), "The formatted text")) yield return tick;
                Assert.Contains("^F Find  Alt+⇧F Original text  ^G", UiScenario.Row(app, hints.FrameToScreen().Y), StringComparison.Ordinal);
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Preview_returns_to_references_jumps_and_survives_detaching()
    {
        string folder = Directory.CreateTempSubdirectory("termex-reference-preview").FullName;
        string file = Path.Combine(folder, "source.txt");
        File.WriteAllText(file, "first\nsecond match\n");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, null);
            UiScenario.Run(app, workspace, Steps);

            IEnumerable<bool> Steps()
            {
                Assert.True(workspace.Open(file));
                var session = Assert.IsType<TextEditorSession>(workspace.Active);
                var editor = Assert.IsType<TextEditorView>(session.View);
                var references = new ReferenceView(folder, [new CodeLocation(file, new Position(1, 7))], ["second match"]) { Symbol = "match" };
                workspace.ShowReferences(references, file, 1, new CancellationTokenSource());
                yield return true;
                Assert.Equal(0, references.SelectedIndex);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
                var preview = references.SubViews.OfType<FilePreview>().Single();
                foreach (bool tick in UiScenario.Until(() => preview.IsShown, "Reference preview")) yield return tick;
                yield return true;
                var header = references.SubViews.OfType<PreviewHeader>().Single();
                Assert.True(header.Visible);
                Assert.Contains("source.txt", UiScenario.Row(app, header.ViewportToScreen(System.Drawing.Point.Empty).Y));
                app.Keyboard.RaiseKeyDownEvent(Key.F.WithCtrl);
                yield return true;
                Assert.True(preview.FindOpen);
                Assert.StartsWith("Find:", UiScenario.Row(app, preview.ViewportToScreen(System.Drawing.Point.Empty).Y));
                Assert.Equal(1, preview.Area.Frame.Y);
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                yield return true;
                Assert.Equal(0, preview.Area.Frame.Y);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorLeft);
                Assert.False(header.Visible);
                Assert.False(preview.IsShown);
                Assert.True(references.HasFocus);
                Assert.Equal(0, references.SelectedIndex);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
                foreach (bool tick in UiScenario.Until(() => preview.IsShown, "Reopened preview")) yield return tick;
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                foreach (bool tick in UiScenario.Until(() => editor.Area.CaretOffset == 13, "Preview jump")) yield return tick;
                app.Keyboard.RaiseKeyDownEvent(Key.F6);
                app.Keyboard.RaiseKeyDownEvent(Key.T.WithCtrl);
                Assert.Null(workspace.DockedReferences);
                Assert.Same(references, workspace.Active!.View);
                Assert.True(references.Detached);
                Assert.Equal(0, references.SelectedIndex);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
                foreach (bool tick in UiScenario.Until(() => preview.IsShown, "Detached preview")) yield return tick;
                app.Keyboard.RaiseKeyDownEvent(Key.CursorLeft);
                Assert.False(preview.IsShown);
                Assert.Equal(0, references.SelectedIndex);
            }
        }
        finally { Directory.Delete(folder, true); }
    }
}
