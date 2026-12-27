using Mdedit.Core.Render;
using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Point = System.Drawing.Point;

namespace Mdedit.Tests;

/// <summary>
/// A syntax that cannot edit the view (see <see cref="FakeSyntax"/>): the window has read mode and edit mode only, whatever leads to the view, and
/// no hint or command offers view mode.
/// </summary>
public sealed partial class MainWindowTests
{
    private const string FakeTable = "| A | B |\n|---|---|\n| one | two |\n";

    [Fact]
    public void ReadModeOnly_a_file_opens_in_read_mode_and_has_no_view_mode_to_show()
    {
        Session session = RunFake(
            Opened("notes.md", Sentence),
            (_, window) => window.ShowEditableView(),
            (_, window) => Type(window, "x"));

        AssertReadOnlyView(session.Window);
        Assert.Equal(Sentence, session.Window.Editor.Buffer.Text);
        Assert.Contains(MainWindow.ReadOnlyMessage, session.Screens[^1].Text(MessageRow), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadModeOnly_Alt_E_or_e_opens_the_source_at_the_caret(bool bareKey)
    {
        Session session = RunFake(
            Opened("notes.md", Sentence),
            (_, window) => window.View.PlaceCaret(Index(Sentence, "beta"), null),
            (_, window) => window.NewKeyDownEvent(bareKey ? Key.E : MainWindow.ModeKey));

        Assert.True(session.Window.InEditMode);
        Assert.False(session.Window.InReadMode);
        Assert.Equal(Index(Sentence, "beta"), session.Window.Editor.CaretOffset);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadModeOnly_Alt_E_and_Alt_R_leave_edit_mode_for_read_mode_at_the_caret(bool readKey)
    {
        Session session = RunFake(
            Opened("notes.md", Sentence),
            (_, window) => window.NewKeyDownEvent(MainWindow.ModeKey),
            (_, window) => window.Editor.PlaceCaret(Index(Sentence, "beta"), null),
            (_, window) => window.NewKeyDownEvent(readKey ? MainWindow.ReadKey : MainWindow.ModeKey));

        AssertReadOnlyView(session.Window);
        Assert.Equal(Index(Sentence, "beta"), session.Window.View.CursorOffset);
        Assert.Contains("[view]", session.Screens[^1].Text(MessageRow), StringComparison.Ordinal);
    }

    [Fact]
    public void ReadModeOnly_a_new_file_opens_in_edit_mode_and_Alt_E_shows_the_typed_text_read_only()
    {
        Session session = RunFake(
            NewFile(Path.Combine(NewFolder(), "new.md")),
            (_, window) => Type(window, "abc"),
            (_, window) => window.NewKeyDownEvent(MainWindow.ModeKey),
            (_, window) => Type(window, "x"));

        AssertReadOnlyView(session.Window);
        Assert.Equal("abc", session.Window.Editor.Buffer.Text);
        Assert.Contains("abc", session.Screens[^1].Text(0), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "Render")]
    [InlineData(true, "Render")]
    [InlineData(false, "Cancel")]
    [InlineData(true, "Cancel")]
    public void ReadModeOnly_a_large_file_shows_read_mode_when_its_render_is_accepted_and_else_stays_in_edit_mode(bool readKey, string answer)
    {
        Session session = RunFake(
            Opened("big.md", Sentence),
            new FakeSyntax(),
            limit: 4,
            (app, window) =>
            {
                using var prompt = new DialogWatch(app, "the large-file question", IsDialogTitled("Large file"), null, answer);
                window.NewKeyDownEvent(readKey ? MainWindow.ReadKey : MainWindow.ModeKey);
                prompt.Finish();
            });

        Assert.Equal(answer == "Render", session.Window.InReadMode);
        Assert.Equal(answer != "Render", session.Window.InEditMode);
    }

    [Fact]
    public void ReadModeOnly_every_text_changing_key_and_a_paste_are_refused()
    {
        Key[] keys =
        [
            Key.X, Key.D9, Key.Delete, Key.V.WithCtrl, Key.X.WithCtrl, Key.Z.WithCtrl, Key.Y.WithCtrl,
        ];
        var messages = new List<string>();
        Session session = RunFake(
            Opened("notes.md", Sentence),
            [
                .. keys.Select<Key, Action<IApplication, MainWindow>>(key => (app, window) =>
                {
                    window.Message.ClearMessage();
                    window.NewKeyDownEvent(key);
                    messages.Add(TerminalHarness.Snapshot(app, window, ReadWidth, ReadHeight).Text(MessageRow));
                }),
                (app, _) => app.RaisePasteEvent("**big** "),
            ]);

        Assert.All(messages, message => Assert.Contains(MainWindow.ReadOnlyMessage, message, StringComparison.Ordinal));
        Assert.Contains(MainWindow.ReadOnlyMessage, session.Screens[^1].Text(MessageRow), StringComparison.Ordinal);
        Assert.Equal(Sentence, session.Window.Editor.Buffer.Text);
        AssertReadOnlyView(session.Window);
    }

    [Theory]
    [InlineData("F2")]
    [InlineData("Alt+T")]
    [InlineData("Alt+CursorUp")]
    public void ReadModeOnly_table_edits_are_refused(string key)
    {
        Session session = RunFake(
            Opened("notes.md", FakeTable),
            (_, window) => window.View.PlaceCaret(Index(FakeTable, "one"), null),
            (_, window) => window.NewKeyDownEvent(new Key(key)));

        Assert.Contains(MainWindow.ReadOnlyMessage, session.Screens[^1].Text(MessageRow), StringComparison.Ordinal);
        Assert.Equal(FakeTable, session.Window.Editor.Buffer.Text);
    }

    [Fact]
    public void ReadModeOnly_a_followed_anchor_go_to_line_and_a_reload_keep_read_mode()
    {
        OpenedFile file = Opened("notes.md", AnchorLink);
        const string Changed = "# Changed\n\nText.\n";
        var modes = new List<bool>();
        Session session = RunFake(
            file,
            (_, window) =>
            {
                window.View.PlaceCaret(Index(AnchorLink, "down"), null);
                window.NewKeyDownEvent(Key.Enter);
                modes.Add(window.InReadMode);
                window.GoToLine(1, 0);
                modes.Add(window.InReadMode);
                window.GoToMatch(new Shared.Core.SearchQuery("Done", false, false, false), 7, 0);
                modes.Add(window.InReadMode);
                File.WriteAllText(file.Path, Changed);
                window.CheckExternalChange();
                modes.Add(window.InReadMode);
            });

        Assert.Equal([true, true, true, true], modes);
        Assert.Equal(Changed, session.Window.Editor.Buffer.Text);
        AssertReadOnlyView(session.Window);
    }

    [Fact]
    public void ReadModeOnly_a_position_captured_in_read_mode_is_restored_in_read_mode()
    {
        Session session = RunFake(
            Opened("notes.md", Sentence),
            (_, window) =>
            {
                window.View.PlaceCaret(Index(Sentence, "beta"), null);
                Action restore = window.CaptureSessionPosition();
                window.View.PlaceCaret(0, null);
                restore();
            });

        AssertReadOnlyView(session.Window);
        Assert.Equal(Index(Sentence, "beta"), session.Window.View.CursorOffset);
    }

    [Fact]
    public void ReadModeOnly_the_read_palette_lists_one_Edit_source_with_the_bare_key_and_the_syntax_name()
    {
        List<string> labels = [];
        RunFake(
            Opened("notes.md", PaletteNotes),
            (app, window) =>
            {
                using var palette = WatchPalette(app, dialog => labels.AddRange(dialog.Rows.Select(row => row.Label.Trim())));
                app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
                palette.Finish();
            });

        string source = Assert.Single(labels, label => label.StartsWith("Edit source", StringComparison.Ordinal));
        Assert.EndsWith(" e", source, StringComparison.Ordinal);
        Assert.Contains(labels, label => label.StartsWith("Copy Fake", StringComparison.Ordinal) && label.EndsWith(" C", StringComparison.Ordinal));
        Assert.DoesNotContain(labels, label => label.StartsWith("Editable view", StringComparison.Ordinal) || label.StartsWith("Read mode", StringComparison.Ordinal));
        Assert.DoesNotContain(labels, label => label.EndsWith("Alt+E", StringComparison.Ordinal));
    }

    [Fact]
    public void ReadModeOnly_choosing_Edit_source_in_the_palette_opens_the_source()
    {
        Session session = RunFake(
            Opened("notes.md", PaletteNotes),
            (app, _) =>
            {
                using var palette = WatchPalette(app, dialog =>
                {
                    dialog.Filter.Text = "Edit source";
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                });
                app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
                palette.Finish();
            });

        Assert.True(session.Window.InEditMode);
    }

    [Fact]
    public void ReadModeOnly_the_edit_palette_lists_Alt_E_once_and_no_Read_mode()
    {
        List<string> labels = [];
        RunFake(
            Opened("notes.md", PaletteNotes),
            (_, window) => window.NewKeyDownEvent(MainWindow.ModeKey),
            (app, _) =>
            {
                using var palette = WatchPalette(app, dialog => labels.AddRange(dialog.Rows.Select(row => row.Label.Trim())));
                app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
                palette.Finish();
            });

        string view = Assert.Single(labels, label => label.EndsWith("Alt+E", StringComparison.Ordinal));
        Assert.StartsWith("View", view, StringComparison.Ordinal);
        Assert.DoesNotContain(labels, label => label.StartsWith("Read mode", StringComparison.Ordinal) || label.EndsWith("Alt+R", StringComparison.Ordinal));
    }

    [Fact]
    public void ReadModeOnly_every_key_of_the_hints_is_a_command()
    {
        var syntax = new FakeSyntax();
        IEnumerable<Key?> read = MdeditHints.ReadCommands(onLink: true, inTable: true, syntax).Select(command => command.Key);
        IEnumerable<Key?> edit = MdeditHints.EditCommands(syntax).Select(command => command.Key);

        Assert.All(MdeditHints.Read.Targets, target => Assert.Contains(target.Key, read));
        Assert.All(MdeditHints.EditFor(syntax).Targets, target => Assert.Contains(target.Key, edit));
        Assert.DoesNotContain("Alt+R Read", MdeditHints.EditFor(syntax).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadModeOnly_the_copy_keys_copy_the_source_and_name_the_syntax()
    {
        var written = new List<string>();
        var messages = new List<string>();
        int bold = Copyable.IndexOf("bold", StringComparison.Ordinal);
        Action<IApplication, MainWindow> Copy(Key key) => (app, window) =>
        {
            window.WriteRaw = written.Add;
            window.View.SelectRange(new SourceRange(bold, bold + 4));
            window.NewKeyDownEvent(key);
            messages.Add(TerminalHarness.Snapshot(app, window, ReadWidth, ReadHeight).Text(MessageRow));
        };

        RunFake(Opened("notes.md", Copyable), Copy(Key.C.WithAlt), Copy(Key.C.WithShift));

        Assert.Equal([Osc52.Build("**bold**"), Osc52.Build("**bold**")], written);
        Assert.All(messages, message => Assert.StartsWith("Copied Fake", message, StringComparison.Ordinal));
    }

    [Fact]
    public void ReadModeOnly_the_context_menu_copies_with_the_syntax_name_and_has_no_edits()
    {
        List<string> labels = [];
        RunFake(
            Opened("notes.md", Copyable),
            (app, window) => Context(app, () => window.NewKeyDownEvent(Key.F10.WithShift), dialog => labels.AddRange(dialog.Rows.Select(row => row.Label.Trim()))));

        Assert.Contains("Copy Fake", labels);
        Assert.DoesNotContain("Copy Markdown", labels);
        Assert.DoesNotContain("Cut", labels);
        Assert.DoesNotContain("Paste", labels);
    }

    [Fact]
    public void ReadModeOnly_only_the_view_is_parsed_with_the_included_files()
    {
        var syntax = new FakeSyntax();
        RunFake(
            Opened("notes.md", Sentence),
            syntax,
            MainWindow.LargeFileBytes,
            (_, window) => window.NewKeyDownEvent(MainWindow.ModeKey),
            (_, window) => Type(window, "# Added "),
            (app, window) =>
            {
                using var outline = new DialogWatch(app, "the outline", view => view is OutlineDialog, _ => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);
                window.NewKeyDownEvent(MainWindow.OutlineKey);
                outline.Finish();
            },
            (_, window) => window.NewKeyDownEvent(MainWindow.ModeKey));

        Assert.IsType<FileIncludeSource>(syntax.Parses[0].Includes);
        Assert.IsType<FileIncludeSource>(syntax.Parses[^1].Includes);
        // The edit-mode folds and outline parse the changed text without includes.
        Assert.Contains(syntax.Parses, parse => parse.Includes is null && parse.Text.StartsWith("# Added ", StringComparison.Ordinal));
    }

    // The window is shown read-only, not in edit mode.
    private static void AssertReadOnlyView(MainWindow window)
    {
        Assert.True(window.InReadMode);
        Assert.False(window.InEditMode);
    }

    private static Session RunFake(OpenedFile file, params Action<IApplication, MainWindow>[] steps) =>
        RunFake(file, new FakeSyntax(), MainWindow.LargeFileBytes, steps);

    // The window of a tab with the fake syntax, at the read-mode size, as a tab opens it.
    private static Session RunFake(OpenedFile file, FakeSyntax syntax, long limit, params Action<IApplication, MainWindow>[] steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(ReadWidth, ReadHeight);
        var host = new FakeEditorHost(app);
        using var window = new MainWindow(file, host, (_, _) => () => { }, limit, NoLineNumbers(), syntax.Language);
        host.Window = window;
        window.ActivateSession();
        List<TerminalScreen> screens = TerminalHarness.RunWindow(
            app,
            window,
            ReadWidth,
            ReadHeight,
            steps.Select(step => (Action)(() => step(app, window))).ToArray());
        return new Session(screens, window, host);
    }
}
