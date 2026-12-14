using Shared.Core;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Shared.Tui.Tests.Files;

/// <summary>The list's request for a file's preview: Right on a file raises it, and Right on a folder or while a folder loads does not.</summary>
[Collection("Terminal GUI")]
public sealed class FileListViewPreviewTests
{
    [Fact]
    public void Right_on_a_file_raises_PreviewRequested_with_the_file_and_not_FileActivated()
    {
        using var temp = new TempFolder();
        temp.AddFile("notes.txt");
        var previews = new List<string>();
        var activated = new List<string>();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        view.PreviewRequested += entry => previews.Add(entry.FullPath);
        view.FileActivated += entry => activated.Add(entry.Name);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Assert.True(Host.Key(view, Key.CursorRight)),
            () => Assert.Equal(new[] { Path.Combine(temp.Root, "notes.txt") }, previews));

        Assert.Empty(activated);
    }

    [Fact]
    public void Right_on_a_folder_does_not_raise_PreviewRequested()
    {
        using var temp = new TempFolder();
        temp.AddFolder("sub");
        var previews = new List<string>();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        view.PreviewRequested += entry => previews.Add(entry.FullPath);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Assert.True(Host.Key(view, Key.CursorRight)),
            () => Assert.Empty(previews));
    }

    [Fact]
    public void Right_while_a_folder_loads_does_not_raise_PreviewRequested()
    {
        using var temp = new TempFolder();
        temp.AddFile("notes.txt");
        var gate = new ManualResetEventSlim(false);
        var queue = new UiQueue();
        bool hold = false;
        FolderContents Read(string folder, CancellationToken cancellation)
        {
            if (hold)
            {
                gate.Wait();
            }

            return FolderListing.Read(folder, cancellation);
        }

        var previews = new List<string>();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, Read, post: queue.Post, grace: TimeSpan.Zero);
        view.PreviewRequested += entry => previews.Add(entry.FullPath);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Settle.Loading(view, queue),
            () =>
            {
                hold = true;
                view.Refresh();
                Assert.True(view.IsLoading);
                Assert.True(Host.Key(view, Key.CursorRight));
                Assert.Empty(previews);
                gate.Set();
            },
            () => queue.WaitForPost(),
            () => queue.Drain());
    }
}
