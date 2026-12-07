using System.Text;
using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Csvedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Csvedit.Tests;

/// <summary>
/// A path that does not exist (in a folder that does): the "Create" question, and the unsaved document it opens (one empty row, dirty, nothing on
/// disk). The first save writes the file exactly as the layout gives it (UTF-8 without a byte order mark, the platform's newline) and records it
/// once; Cancel writes nothing.
/// </summary>
[Collection("Terminal GUI")]
public sealed class NewFileTests : IDisposable
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly WindowFixture _fixture = new();

    [Fact]
    public void Create_opens_an_empty_grid_with_one_row_and_the_dirty_mark_and_writes_nothing()
    {
        string path = _fixture.NewPath("new.csv");
        var queue = new PostQueue();

        WindowFixture.Session session = _fixture.Run(WindowFixture.NewFile(path), queue, null, null);

        Assert.Equal(new[] { new[] { string.Empty } }, WindowFixture.Rows(session.Window.Document));
        Assert.True(session.Window.Document.IsDirty);
        Assert.Contains("new.csv *", session.Screens[0].Line(0), StringComparison.Ordinal);
        Assert.DoesNotContain("read-only", session.Screens[0].Line(0), StringComparison.Ordinal);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Typing_a_value_and_Ctrl_S_writes_it_with_the_layouts_newline_and_records_the_file_once()
    {
        string path = _fixture.NewPath("new.csv");
        int recorded = 0;
        var queue = new PostQueue();

        WindowFixture.Session session = _fixture.Run(
            WindowFixture.NewFile(path, onFirstSave: () => recorded++),
            queue,
            null,
            null,
            (app, _) =>
            {
                foreach (char letter in "value")
                {
                    app.Keyboard.RaiseKeyDownEvent(new Key(letter));
                }

                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            },
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.SaveKey),
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy && window.Document.Index.Complete));

        // The file's newline is the platform's: the one a new file has (no byte order mark, no header).
        Assert.Equal(Utf8.GetBytes("value" + Environment.NewLine), File.ReadAllBytes(path));
        Assert.Equal(1, recorded);
        Assert.False(session.Window.Document.IsDirty);
        Assert.Equal(WindowFixture.Line("Saved"), session.Screens[^1].Line(WindowFixture.MessageRow));
        Assert.DoesNotContain(" *", session.Screens[^1].Line(0), StringComparison.Ordinal);
    }

    [Fact]
    public void A_disk_check_of_a_new_file_that_is_still_missing_asks_nothing_and_writes_nothing()
    {
        string path = _fixture.NewPath("new.csv");
        int recorded = 0;
        var queue = new PostQueue();

        WindowFixture.Session session = _fixture.Run(
            WindowFixture.NewFile(path, onFirstSave: () => recorded++),
            queue,
            null,
            null,
            (_, window) => window.CheckExternalChange());

        Assert.False(File.Exists(path));
        Assert.Equal(0, recorded);
        Assert.True(session.Window.Document.IsDirty);
        Assert.Equal(new[] { new[] { string.Empty } }, WindowFixture.Rows(session.Window.Document));
    }

    [Fact]
    public void A_new_file_opens_with_the_defaults_of_a_new_file_by_its_extension()
    {
        Assert.Equal(',', WindowFixture.NewFile(_fixture.NewPath("new.csv")).Guess.Layout!.Delimiter);
        Assert.Equal('\t', WindowFixture.NewFile(_fixture.NewPath("new.tsv")).Guess.Layout!.Delimiter);
        Assert.Equal('\t', WindowFixture.NewFile(_fixture.NewPath("new.TAB")).Guess.Layout!.Delimiter);

        CsvLayout layout = WindowFixture.NewFile(_fixture.NewPath("new.csv")).Guess.Layout!;
        Assert.Equal(CsvEncoding.Utf8, layout.Encoding);
        Assert.Equal(Environment.NewLine, layout.Newline);
        Assert.Equal(0, layout.SkipLines);
        Assert.False(layout.HasHeader);
        Assert.False(layout.QuoteAll);
    }

    [Fact]
    public void Create_answers_the_question_with_Create()
    {
        string path = _fixture.NewPath("new.csv");
        bool create = false;

        WithApp(app =>
        {
            using var question = new DialogWatch(app, "the create question", view => view is Dialog { Title: "New file" }, top => DialogButtons.Press((Dialog)top, "Create"));
            create = CsveditHost.AskNewFile(app, path);
            question.Finish();
        });

        Assert.True(create);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Cancel_of_the_create_question_creates_nothing()
    {
        string path = _fixture.NewPath("new.csv");
        bool create = true;

        WithApp(app =>
        {
            using var question = new DialogWatch(app, "the create question", view => view is Dialog { Title: "New file" }, top => DialogButtons.Press((Dialog)top, "Cancel"));
            create = CsveditHost.AskNewFile(app, path);
            question.Finish();
        });

        Assert.False(create);
        Assert.False(File.Exists(path));
    }

    // Runs the body in a fresh application on the fake driver, at the size of the window tests.
    private static void WithApp(Action<IApplication> body)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(WindowFixture.Width, WindowFixture.Height);
        body(app);
    }

    /// <inheritdoc/>
    public void Dispose() => _fixture.Dispose();
}
