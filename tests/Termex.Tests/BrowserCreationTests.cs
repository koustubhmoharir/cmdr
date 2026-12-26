using Terminal.Gui.Input;
using Termex;

namespace Termex.Tests;

public sealed partial class BrowserViewTests
{
    [Fact]
    public void New_nested_file_creates_parents_and_reveals_it_and_back_returns_to_origin()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);
        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.AskPath = (_, _, _, _, done) => { Assert.Empty(h.Host.Errors); done(new("one/two/note.txt", FileChoice, true)); };
            Press(h, Key.N.WithCtrl);
            yield return true;
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "one", "two", "note.txt")));
            Assert.Equal(System.IO.Path.Combine(h.Root, "one", "two"), h.List.Folder);
            Assert.Equal("note.txt", h.List.Current?.Name);
            Press(h, Key.CursorLeft.WithAlt);
            yield return true;
            Assert.Equal(h.Root, h.List.Folder);
        }
    }

    [Fact]
    public void New_path_retry_keeps_all_options()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "taken")), Body);
        IEnumerable<bool> Body(Harness h)
        {
            var asked = new List<BrowserPathDialog.Answer>();
            h.Browser.AskPath = (_, _, _, initial, done) =>
            {
                asked.Add(initial);
                Assert.True(asked.Count <= 2);
                done(asked.Count == 1 ? new("taken", FolderChoice, true) : new("nested/folder/", FolderChoice, true));
            };
            Press(h, Key.N.WithCtrl);
            yield return true;
            Assert.Equal(new BrowserPathDialog.Answer("taken", FolderChoice, true), asked[1]);
            Assert.True(Directory.Exists(System.IO.Path.Combine(h.Root, "nested", "folder")));
            Assert.Equal("folder", h.List.Current?.Name);
        }
    }

    [Fact]
    public void Temporary_browser_creates_and_selects_a_file_without_opening_it()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body,
            prepare: h => h.Browser.IsTemporary = true);
        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.AskPath = (title, _, buttons, _, done) =>
            {
                Assert.Empty(h.Host.Errors);
                Assert.Equal("New file", title);
                Assert.Single(buttons);
                done(new("nested/note.txt", 0, true));
            };
            Press(h, Key.N.WithCtrl);
            yield return true;
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "nested", "note.txt")));
            Assert.Equal("note.txt", h.List.Current?.Name);
            Assert.Empty(h.Host.Opened);
        }
    }
}
