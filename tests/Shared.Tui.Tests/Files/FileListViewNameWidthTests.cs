using System.IO;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Shared.Tui.Tests.Files;

/// <summary>
/// The width of the name region: it follows the widest name on the screen plus a margin, grows when a longer name comes on the screen, does not
/// shrink while the folder is shown, and is fitted afresh for another folder or a new search.
/// </summary>
[Collection("Terminal GUI")]
public sealed class FileListViewNameWidthTests
{
    private const int Width = 120;
    private const int Height = 12;
    private static readonly DateTime Modified = new(2026, 12, 12, 10, 30, 0);

    // The names sort in three groups: twelve of 20 characters on the first rows, six of 24 after them, and six of 32 at the bottom. The name region
    // grows only when the bottom group comes on the screen, by the 12 characters the names differ by.
    private static void AddNames(string folder)
    {
        for (int i = 0; i < 12; i++)
        {
            AddFile(folder, ("a" + i.ToString("D2")).PadRight(20, 'x'));
        }

        for (int i = 0; i < 6; i++)
        {
            AddFile(folder, ("m" + i).PadRight(24, 'x'));
        }

        for (int i = 0; i < 6; i++)
        {
            AddFile(folder, ("z" + i).PadRight(32, 'x'));
        }
    }

    private static void AddFile(string folder, string name) => File.WriteAllBytes(Path.Combine(folder, name), []);

    // Moves the cursor down until the entry under it starts with the letter, so that the test does not depend on how many keys the list takes.
    private static void MoveTo(FileListView view, char first)
    {
        for (int i = 0; i < 40 && view.Current is { } current && !current.Name.StartsWith(first); i++)
        {
            Host.Key(view, Key.CursorDown);
        }
    }

    // The x of the Size column's separator, which is where the name region ends.
    private static int SizeColumnX(FileListView view) => view.HeaderBounds(FileListColumnMenu.Size)!.Value.X - 1;

    [Fact]
    public void The_name_region_grows_only_when_a_longer_name_comes_on_the_screen_and_is_fitted_afresh_for_another_folder()
    {
        using var temp = new TempFolder();
        AddNames(temp.Root);
        string other = temp.AddFolder("other");
        AddNames(other);
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        int top = 0;
        int middle = 0;
        int bottom = 0;
        int back = 0;
        int fresh = 0;

        List<TerminalScreen> screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(temp.Root),
            () => top = SizeColumnX(view),
            () =>
            {
                // The cursor on the first middle name scrolls the twenty-four character names into view: within the margin, so nothing moves.
                MoveTo(view, 'm');
            },
            () => middle = SizeColumnX(view),
            () => MoveTo(view, 'z'),
            () => bottom = SizeColumnX(view),
            () => Host.Key(view, Key.Home),
            () => back = SizeColumnX(view),
            () => view.Open(other),
            () => fresh = SizeColumnX(view));

        Assert.Equal(top, middle);
        Assert.Equal(top + 12, bottom);
        Assert.Equal(bottom, back);
        Assert.Equal(top, fresh);

        // The columns are where the header puts them on the rows too, once the region has grown.
        TerminalScreen grown = screens[^1];
        Assert.Equal(grown.Text(0).IndexOf('│'), grown.Text(grown.RowOf("a00")).IndexOf('│'));
    }

    [Fact]
    public void A_new_search_is_fitted_afresh_to_the_names_it_finds()
    {
        using var temp = new TempFolder();
        AddNames(temp.Root);
        using IApplication app = Host.Start(Width, Height);
        var queue = new UiQueue();
        FileListView view = Make.View(app, post: queue.Post);
        int top = 0;
        int widened = 0;
        int searched = 0;

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(temp.Root),
            () => top = SizeColumnX(view),
            () => MoveTo(view, 'z'),
            () => widened = SizeColumnX(view),
            () => view.Search("a"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => searched = SizeColumnX(view));

        Assert.True(widened > top);

        // The search finds the names of the first group only, so the region is fitted to them again.
        Assert.Equal(top, searched);
    }
}
