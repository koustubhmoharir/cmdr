using Shared.Tui;
using Terminal.Gui.Input;

namespace Termex.Tests;

// The workspace's part of Run command: the menu of Open with, and what a document's menu gives it.
public sealed partial class WorkspaceBrowserTests
{
    [Fact]
    public void The_menu_of_open_with_has_run_command_after_the_editors_and_before_go_to_link_target()
    {
        var plain = new Editor("plain", "Plain", _ => true);
        var anchor = new System.Drawing.Rectangle(3, 4, 5, 1);
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            var host = (IBrowserHost)c.Workspace;
            string file = System.IO.Path.Combine(c.Root, "a.txt");
            foreach (System.Drawing.Rectangle? at in new System.Drawing.Rectangle?[] { anchor, null })
            {
                var rows = CapturePalette(c.App, () => Assert.False(host.OpenWith(file, at, () => { }, () => { })));
                int RowOf(string text) => rows.FindIndex(row => row.Contains(text));
                Assert.True(RowOf("Plain") >= 0);
                Assert.True(RowOf("Plain") < RowOf("Run command…"));
                Assert.True(RowOf("Run command…") < RowOf("Go to link target"));
            }

            int ran = 0;
            ChooseInPalette(c.App, "Run command", () => Assert.False(host.OpenWith(file, anchor, null, () => ran++)));
            Assert.Equal(1, ran);
            Assert.Empty(c.Workspace.Sessions);

            // Without something to run, the menu is as it was.
            Assert.DoesNotContain(CapturePalette(c.App, () => host.OpenWith(file, anchor)), row => row.Contains("Run command"));
        }, editors: [plain]);
    }

    [Fact]
    public void Run_command_of_a_documents_menu_gets_the_document()
    {
        var started = new List<(TerminalAction Action, string Directory, string? File)>();
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            c.Workspace.TerminalActionRequested = (action, directory, _, file) => started.Add((action, directory, file));
            string file = System.IO.Path.Combine(c.Root, "a.txt");
            Assert.True(c.Workspace.Open(file));
            c.App.LayoutAndDraw();

            ChooseInPalette(c.App, "Run command", () => c.App.Keyboard.RaiseKeyDownEvent(Key.T.WithAlt));

            Assert.Equal(new[] { (TerminalAction.RunCommand, c.Root, (string?)file) }, started);
        });
    }
}
