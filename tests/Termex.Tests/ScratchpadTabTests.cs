using Mdedit.Tui;
using Scratchpad.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Termex.Tests;

/// <summary>Scratchpads in the workspace, with their real factory over temp files.</summary>
public sealed class ScratchpadTabTests : IDisposable
{
    private const string Note = ":termex-scratchpad: 1\n:hardbreaks-option:\n\n[x=0,y=0]\n****\nmine\n****\n";

    private readonly string _folder = Directory.CreateTempSubdirectory("termex-pad-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Write(string name, string text)
    {
        string file = Path.Combine(_folder, name);
        File.WriteAllText(file, text);
        return file;
    }

    private void Run(Func<IApplication, Workspace, IEnumerable<bool>> steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(100, 30);
        using var workspace = new Workspace(
            app,
            [new MarkdownEditorFactory(), new ScratchpadEditorFactory(), new AsciidocEditorFactory(), new TextEditorFactory()],
            _folder);
        workspace.EditorPrompt = (_, _, _, _) => throw new InvalidOperationException("A question about the editor was asked.");
        workspace.ReportError = message => throw new InvalidOperationException(message);
        UiScenario.Run(app, workspace, () => steps(app, workspace));
    }

    private static string Screen(IApplication app) =>
        string.Join("\n", Enumerable.Range(0, app.Screen.Height).Select(row => UiScenario.Row(app, row)));

    private static void Press(IApplication app, params Key[] keys)
    {
        foreach (Key key in keys)
        {
            app.Keyboard.RaiseKeyDownEvent(new Key(key));
        }
    }

    [Fact]
    public void A_scratchpad_opens_in_its_editor_and_another_AsciiDoc_file_in_that_of_AsciiDoc()
    {
        string pad = Write("pad.adoc", Note);
        string other = Write("other.adoc", "= Title\n");
        Run(Steps);

        IEnumerable<bool> Steps(IApplication app, Workspace workspace)
        {
            Assert.True(workspace.Open(pad));
            Assert.Contains("Scratchpad", workspace.Title, StringComparison.Ordinal);
            Assert.True(workspace.Open(other));
            Assert.DoesNotContain("Scratchpad", workspace.Title, StringComparison.Ordinal);
            yield return true;
            Assert.DoesNotContain("Not a scratchpad", Screen(app), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_file_with_the_attribute_that_is_no_scratchpad_opens_as_AsciiDoc_with_the_reason_as_information()
    {
        string broken = Write("broken.adoc", ":termex-scratchpad: 1\n\nloose text\n");
        Run(Steps);

        IEnumerable<bool> Steps(IApplication app, Workspace workspace)
        {
            Assert.True(workspace.Open(broken));
            yield return true;
            Assert.DoesNotContain("Scratchpad", workspace.Title, StringComparison.Ordinal);
            Assert.IsNotType<Dialog>(app.TopRunnableView);
            Assert.Contains("Not a scratchpad: line 3: ", Screen(app), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_new_scratchpad_is_written_at_once_and_opens_in_its_editor()
    {
        string path = Path.Combine(_folder, "new.adoc");
        Run(Steps);

        IEnumerable<bool> Steps(IApplication app, Workspace workspace)
        {
            Assert.True(((IBrowserHost)workspace).OpenNewScratchpad(path));
            Assert.Contains("Scratchpad", workspace.Title, StringComparison.Ordinal);
            foreach (bool tick in UiScenario.Until(() => File.Exists(path) && new FileInfo(path).Length > 0, "The new file")) yield return tick;
            Assert.Contains(":termex-scratchpad:", File.ReadAllText(path));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Closing_and_quitting_right_after_typing_writes_it_without_a_question(bool quit)
    {
        string pad = Write("pad.adoc", Note);
        Run(Steps);

        IEnumerable<bool> Steps(IApplication app, Workspace workspace)
        {
            Assert.True(workspace.Open(pad));
            yield return true;
            IEditorSession session = workspace.Active!;
            Press(app, Key.Enter, Key.End, new Key('!'));
            if (quit)
            {
                workspace.Quit();
            }
            else
            {
                workspace.Close(session);
                Assert.NotSame(session, workspace.Active);
            }

            Assert.IsNotType<Dialog>(app.TopRunnableView);
            Assert.Contains("mine!", File.ReadAllText(pad));
        }
    }

    [Fact]
    public void A_file_that_stopped_being_a_scratchpad_is_opened_again_in_the_AsciiDoc_editor()
    {
        string pad = Write("pad.adoc", Note);
        Run(Steps);

        IEnumerable<bool> Steps(IApplication app, Workspace workspace)
        {
            Assert.True(workspace.Open(pad));
            yield return true;
            IEditorSession session = workspace.Active!;
            DialogScope scope = DialogScope.Of(session.View)!;
            File.WriteAllText(pad, "= Plain now\n");
            foreach (bool tick in UiScenario.Until(() => scope.HasOpenDialog, "The question")) yield return tick;

            // The first button has the focus and opens the file as AsciiDoc, as nothing is unsaved.
            Press(app, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => workspace.Active != session, "The other editor")) yield return tick;
            Assert.Equal(pad, workspace.Active!.Path);
            Assert.DoesNotContain("Scratchpad", workspace.Title, StringComparison.Ordinal);
            Assert.Equal("= Plain now\n", File.ReadAllText(pad));
        }
    }

    [Fact]
    public void A_link_in_a_scratchpad_opens_its_file_in_a_tab_and_Alt_Left_returns_to_the_scratchpad()
    {
        // The item has one link, so Ctrl+Enter follows it without the caret on it.
        string pad = Write("pad.adoc", ":termex-scratchpad: 1\n:hardbreaks-option:\n\n[x=0,y=0]\n* see link:other.adoc[other] now\n");
        string other = Write("other.adoc", "= Title\n");
        Run(Steps);

        IEnumerable<bool> Steps(IApplication app, Workspace workspace)
        {
            Assert.True(workspace.Open(pad));
            IEditorSession scratchpad = workspace.Active!;
            Press(app, Key.Enter, Key.Enter.WithCtrl);
            foreach (bool tick in UiScenario.Until(() => workspace.Active != scratchpad, "The opened file")) yield return tick;
            Assert.Equal(other, workspace.Active!.Path);

            Press(app, Key.CursorLeft.WithAlt);
            foreach (bool tick in UiScenario.Until(() => workspace.Active == scratchpad, "The scratchpad again")) yield return tick;
            Assert.Equal(pad, workspace.Active!.Path);
        }
    }
}
