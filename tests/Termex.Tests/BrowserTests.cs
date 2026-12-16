using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Termex;

namespace Termex.Tests;

public sealed class BrowserTests
{
    private sealed class Factory : IEditorFactory
    {
        public string Id => "test";
        public string Name => "Test";
        public bool Matches(string path) => true;
        public IEditorSession Open(IEditorHost host, string path, FileCreation creation) => new Session(path);
    }
    private sealed class Session(string path) : IEditorSession
    {
        public View View { get; } = new TextField();
        public string Path => path;
        public bool IsDirty => false;
        public bool IsBusy => false;
        public long Revision => 0;
        public string? LossWarning => null;
        public event Action? Changed { add { } remove { } }
        public bool PrepareToLeave() => true;
        public void Activate() { }
        public void Deactivate() { }
        public void Save(Action<bool> completed) => completed(true);
        public void Dispose() => View.Dispose();
    }

    [Fact]
    public void Guard_rejects_open_files_and_their_parents_but_not_siblings()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(System.IO.Path.Combine(root, "child"));
        string file = System.IO.Path.Combine(root, "child", "document.txt");
        File.WriteAllText(file, "test");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            using var workspace = new Workspace(app, [new Factory()], root, null);
            Assert.True(workspace.Open(file));
            Assert.Contains(file, workspace.GuardFileOperation("delete", file));
            Assert.Contains(file, workspace.GuardFileOperation("rename", root));
            Assert.Null(workspace.GuardFileOperation("delete", System.IO.Path.Combine(root, "other")));
            if (!OperatingSystem.IsWindows())
            {
                string alias = System.IO.Path.Combine(root, "alias");
                Directory.CreateSymbolicLink(alias, System.IO.Path.Combine(root, "child"));
                Assert.Contains(file, workspace.GuardFileOperation("delete", alias));
            }
            File.Delete(file);
            Assert.Contains(file, workspace.GuardFileOperation("delete", file));
        }
        finally { Directory.Delete(root, true); }
    }
}
