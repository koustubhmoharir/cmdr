using Mdedit.Tui;
using Shared.Core;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Mdedit.Tests;

/// <summary>
/// The new-file flow: a new file opens in edit mode, empty and dirty until its first save; Enter writes the platform newline; a save creates the
/// file, and a failed one keeps the document dirty; Ctrl+Q asks the host to quit and creates nothing; and the Create question creates nothing
/// when it is cancelled.
/// </summary>
public sealed partial class MainWindowTests
{
    [Fact]
    public void A_new_file_opens_in_edit_mode_empty_with_the_dirty_mark_and_nothing_is_on_disk()
    {
        string path = Path.Combine(NewFolder(), "new.md");

        Session session = RunWith(NewFile(path), 40, 12);

        Assert.True(session.Window.InEditMode);
        Assert.Equal(string.Empty, session.Window.Editor.Buffer.Text);
        Assert.True(session.Window.Dirty);
        Assert.Contains("[edit]", session.Screens[0].Text(MessageRow), StringComparison.Ordinal);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Typing_and_Enter_then_Ctrl_S_creates_the_file_with_the_platform_newline()
    {
        string path = Path.Combine(NewFolder(), "new.md");
        string expected = "# Hi" + Environment.NewLine + "Body";

        Session session = RunWith(
            NewFile(path),
            40,
            12,
            (_, window) => Type(window, "# Hi"),
            (_, window) => window.NewKeyDownEvent(Key.Enter),
            (_, window) => Type(window, "Body"),
            (_, window) => window.NewKeyDownEvent(Key.S.WithCtrl),
            (_, window) => window.NewKeyDownEvent(Key.S.WithCtrl));

        Assert.Equal(Bytes(expected), File.ReadAllBytes(path));
        Assert.StartsWith("Saved", session.Screens[^1].Text(MessageRow), StringComparison.Ordinal);
        Assert.False(session.Window.Dirty);
        Assert.Contains("[edit]", session.Screens[^1].Text(MessageRow), StringComparison.Ordinal);
    }

    [Fact]
    public void A_save_into_a_missing_folder_shows_the_error_and_stays_dirty()
    {
        string folder = NewFolder();
        string path = Path.Combine(folder, "missing", "new.md");

        Session session = RunWith(
            NewFile(path),
            200,
            12,
            (_, window) => Type(window, "# Hi"),
            (_, window) => window.NewKeyDownEvent(Key.S.WithCtrl));

        Assert.False(File.Exists(path));
        Assert.Contains("does not exist", session.Screens[^1].Text(MessageRow), StringComparison.Ordinal);
        Assert.True(session.Window.Dirty);
    }

    [Fact]
    public void Quitting_an_untouched_new_file_asks_the_host_to_quit_and_creates_nothing()
    {
        string path = Path.Combine(NewFolder(), "new.md");

        Session session = RunWith(NewFile(path), 40, 12, (_, window) => window.NewKeyDownEvent(Key.Q.WithCtrl));

        Assert.Equal(1, session.Host.QuitCount);
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData("Create", true)]
    [InlineData("Cancel", false)]
    public void The_create_question_answers_Create_or_Cancel_and_creates_nothing(string answer, bool create)
    {
        string path = Path.Combine(NewFolder(), "new.md");
        bool? chosen = null;

        RunWith(
            NewFile(Path.Combine(NewFolder(), "existing.md")),
            40,
            12,
            (app, _) =>
            {
                using var prompt = new DialogWatch(app, "the create question", IsDialogTitled("New file"), v => Assert.Equal("Create new.md?", MessageOf(v)), answer);
                chosen = MdeditHost.AskNewFile(app, path);
                prompt.Finish();
            });

        Assert.Equal(create, chosen);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void A_path_that_names_neither_a_file_nor_a_folder_is_missing_and_an_existing_file_is_not()
    {
        string folder = NewFolder();
        string existing = Path.Combine(folder, "here.md");
        File.WriteAllText(existing, "x");

        Assert.True(MdeditHost.Missing(Path.Combine(folder, "gone.md")));
        Assert.False(MdeditHost.Missing(existing));
        Assert.False(MdeditHost.Missing(folder));
    }
}
