using Csvedit.Core.Document;
using Csvedit.Tui;
using Terminal.Gui.Input;
using Xunit;

namespace Csvedit.Tests;

/// <summary>
/// A file that cannot be written opens read-only: the message line's position part says so, and every editing command (the inline field, the multi-line editor, paste,
/// clear, rows, save) is refused with the same message, while copying and moving the cursor still work. The file is made read-only with its Unix
/// mode, so the test runs on Linux only, and not as root (which writes any file); elsewhere it is skipped and says why. A file that becomes writable
/// again (a program that held it has closed it) is writable at the next disk check, with its message and no reload; one that stays read-only stays so.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ReadOnlyTests : IDisposable
{
    // A header and two rows, LF line endings.
    private const string Text = "id,name\n1,Ann\n2,Bob\n";

    private readonly WindowFixture _fixture = new();

    [SkippableFact]
    public void The_message_line_shows_read_only_and_the_editing_keys_are_refused_with_the_message_and_nothing_changes()
    {
        OpenedCsv file = ReadOnlyFile("people.csv");
        var queue = new PostQueue();

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.EditKey),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Delete),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.InsertKey),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.PasteKey),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.SaveKey),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key('x')));

        Assert.StartsWith("[read-only]  row ", WindowFixture.MessagePosition(session.Screens[0].Line(WindowFixture.MessageRow)), StringComparison.Ordinal);
        for (int step = 1; step < session.Screens.Count; step++)
        {
            Assert.Equal(MainWindow.ReadOnlyMessage, WindowFixture.MessageLeft(session.Screens[step].Line(WindowFixture.MessageRow)));
        }

        Assert.False(session.Window.IsEditing);
        Assert.False(session.Window.Document.IsDirty);
        Assert.Equal(new[] { new[] { "1", "Ann" }, new[] { "2", "Bob" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal(Text, WindowFixture.Read(file.Path));
    }

    [SkippableFact]
    public void Copy_and_the_cursor_keys_still_work_on_a_read_only_file()
    {
        OpenedCsv file = ReadOnlyFile("people.csv");
        var queue = new PostQueue();

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.CursorDown),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.CopyKey));

        Assert.Equal(1, session.Window.Model.Position.Row);
        Assert.Equal("Copied 1 cell", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.Equal(Text, WindowFixture.Read(file.Path));
    }

    [SkippableFact]
    public void A_file_that_can_be_written_again_is_writable_on_the_next_check_without_a_reload()
    {
        OpenedCsv file = ReadOnlyFile("people.csv");
        var queue = new PostQueue();
        CsvDocument? opened = null;

        try
        {
            WindowFixture.Session session = _fixture.Run(
                file,
                queue,
                null,
                null,
                (_, window) =>
                {
                    opened = window.Document;
                    SetMode(file.Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
                },
                (_, window) => window.CheckExternalChange(),
                (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Delete));

            Assert.Contains("[read-only]", session.Screens[0].Line(WindowFixture.MessageRow), StringComparison.Ordinal);
            Assert.DoesNotContain("read-only", session.Screens[2].Line(WindowFixture.MessageRow), StringComparison.Ordinal);
            Assert.Equal(MainWindow.WritableAgainMessage, WindowFixture.MessageLeft(session.Screens[2].Line(WindowFixture.MessageRow)));
            Assert.Same(opened, session.Window.Document);
            Assert.True(session.Window.Document.IsDirty);
        }
        finally
        {
            SetMode(file.Path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [SkippableFact]
    public void A_file_that_stays_read_only_stays_read_only_across_checks_and_shows_no_message()
    {
        OpenedCsv file = ReadOnlyFile("people.csv");
        var queue = new PostQueue();

        try
        {
            WindowFixture.Session session = _fixture.Run(
                file,
                queue,
                null,
                null,
                (_, window) => window.CheckExternalChange(),
                (_, window) => window.CheckExternalChange(),
                (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Delete));

            for (int step = 1; step <= 2; step++)
            {
                Assert.NotEqual(MainWindow.WritableAgainMessage, WindowFixture.MessageLeft(session.Screens[step].Line(WindowFixture.MessageRow)));
                Assert.Contains("[read-only]", session.Screens[step].Line(WindowFixture.MessageRow), StringComparison.Ordinal);
            }

            Assert.Equal(MainWindow.ReadOnlyMessage, WindowFixture.MessageLeft(session.Screens[3].Line(WindowFixture.MessageRow)));
            Assert.False(session.Window.Document.IsDirty);
            Assert.Equal(Text, WindowFixture.Read(file.Path));
        }
        finally
        {
            SetMode(file.Path, UnixFileMode.UserRead);
        }
    }

    [Fact]
    public void A_file_that_can_be_written_has_no_read_only_mark()
    {
        string path = _fixture.WriteFile("people.csv", Text);
        (OpenedCsv? file, string? error) = CsveditHost.TryLoad(path);
        Assert.Null(error);
        var queue = new PostQueue();

        WindowFixture.Session session = _fixture.Run(file!, queue, null, null);

        Assert.DoesNotContain("read-only", session.Screens[0].Line(WindowFixture.MessageRow), StringComparison.Ordinal);
    }

    // The file of a path, made read-only, as CsveditHost opens it. Skipped where the Unix mode does not make a file read-only.
    private OpenedCsv ReadOnlyFile(string name)
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "A read-only file is made with its Unix mode, which is only tested on Linux.");
        Skip.If(Environment.UserName == "root", "Root writes a read-only file, so the file cannot be read-only here.");

        string path = _fixture.WriteFile(name, Text);
        if (OperatingSystem.IsLinux())
        {
            SetMode(path, UnixFileMode.UserRead);
        }

        (OpenedCsv? file, string? error) = CsveditHost.TryLoad(path);
        Assert.Null(error);
        return file!;
    }

    // The Unix mode of a file that the test sets (the tests that use it are skipped off Linux, see ReadOnlyFile). Windows has no Unix mode, so the
    // call is made only where it exists.
    private static void SetMode(string path, UnixFileMode mode)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.SetUnixFileMode(path, mode);
    }

    /// <inheritdoc/>
    public void Dispose() => _fixture.Dispose();
}
