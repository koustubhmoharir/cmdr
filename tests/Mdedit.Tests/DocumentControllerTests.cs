using System.Text;
using Mdedit.Tui;
using Shared.Core;

namespace Mdedit.Tests;

/// <summary>
/// The file decisions without a terminal: the save's bytes and its question about a changed file, the unsaved-changes flow of a quit or a
/// switch, and the check for a change on disk with each answer. The questions are callbacks that receive the answer; a callback that must
/// not be asked fails the test. The helpers below run a flow whose answers are given at once and return its result.
/// </summary>
public sealed class DocumentControllerTests : IDisposable
{
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"mdedit-controller-{Guid.NewGuid():N}");

    [Fact]
    public void A_save_writes_the_edited_text_and_keeps_the_BOM_and_the_CRLF_line_breaks_of_the_other_lines()
    {
        string path = Write("notes.md", Bom.Concat(Utf8("a\r\nb\r\n")).ToArray());
        var controller = Controller(path);

        SaveResult result = Save(controller, "a\r\nX\r\n", UnaskedAnswer<ExternalChangeChoice>());

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.Null(result.Error);
        Assert.Equal(Bom.Concat(Utf8("a\r\nX\r\n")).ToArray(), File.ReadAllBytes(path));
        Assert.False(controller.IsDirty("a\r\nX\r\n"));
    }

    [Fact]
    public void A_save_asks_only_when_the_file_changed_on_disk_and_Overwrite_writes_over_it()
    {
        string path = Write("notes.md", Utf8("first\n"));
        var controller = Controller(path);
        File.WriteAllText(path, "someone else\n");
        int asked = 0;

        SaveResult result = Save(controller, "mine\n", answered =>
        {
            asked++;
            answered(ExternalChangeChoice.Overwrite);
        });

        Assert.Equal(1, asked);
        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.Equal("mine\n", File.ReadAllText(path));
    }

    [Fact]
    public void Cancel_on_the_changed_file_question_writes_nothing()
    {
        string path = Write("notes.md", Utf8("first\n"));
        var controller = Controller(path);
        File.WriteAllText(path, "someone else\n");

        SaveResult result = Save(controller, "mine\n", Answer(ExternalChangeChoice.Cancel));

        Assert.Equal(SaveOutcome.Cancelled, result.Outcome);
        Assert.Equal("someone else\n", File.ReadAllText(path));
    }

    [Fact]
    public void Reload_on_the_changed_file_question_reads_the_file_and_writes_nothing()
    {
        string path = Write("notes.md", Utf8("first\n"));
        var controller = Controller(path);
        File.WriteAllText(path, "someone else\n");

        SaveResult result = Save(controller, "mine\n", Answer(ExternalChangeChoice.Reload));

        Assert.Equal(SaveOutcome.Reloaded, result.Outcome);
        Assert.Equal("someone else\n", controller.File.Text.Text);
        Assert.Equal("someone else\n", File.ReadAllText(path));
    }

    [Fact]
    public void A_save_whose_question_is_answered_later_finishes_only_then()
    {
        string path = Write("notes.md", Utf8("first\n"));
        var controller = Controller(path);
        File.WriteAllText(path, "someone else\n");
        Action<ExternalChangeChoice>? pending = null;
        SaveResult? result = null;

        controller.SaveFlow("mine\n", answered => pending = answered, finished => result = finished);

        Assert.Null(result);
        Assert.Equal("someone else\n", File.ReadAllText(path));

        pending!(ExternalChangeChoice.Overwrite);

        Assert.Equal(SaveOutcome.Saved, result!.Outcome);
        Assert.Equal("mine\n", File.ReadAllText(path));
    }

    [Fact]
    public void A_save_into_a_missing_folder_fails_with_the_folder_named_and_the_document_stays_dirty()
    {
        string path = Path.Combine(_dir, "missing", "new.md");
        var controller = new DocumentController(TextFile.CreateNew(path, SourceText.Create(string.Empty, Utf8NoBom, hasBom: false)));

        SaveResult result = Save(controller, "text\n", UnaskedAnswer<ExternalChangeChoice>());

        Assert.Equal(SaveOutcome.Failed, result.Outcome);
        Assert.Contains("does not exist", result.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(path));
        Assert.True(controller.IsDirty("text\n"));
    }

    [Fact]
    public void A_new_file_is_dirty_until_its_first_save_even_when_its_text_is_empty()
    {
        string path = Path.Combine(_dir, "new.md");
        Directory.CreateDirectory(_dir);
        var controller = new DocumentController(TextFile.CreateNew(path, SourceText.Create(string.Empty, Utf8NoBom, hasBom: false)));

        Assert.True(controller.IsDirty(string.Empty));

        Save(controller, string.Empty, UnaskedAnswer<ExternalChangeChoice>());

        Assert.False(controller.IsDirty(string.Empty));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void A_clean_file_changed_on_disk_reloads_without_asking()
    {
        string path = Write("notes.md", Utf8("first\n"));
        var controller = Controller(path);
        File.WriteAllText(path, "second\n");

        ExternalResult result = Check(controller, () => false, UnaskedAnswer<bool>(), UnaskedAnswer<bool>());

        Assert.Equal(ExternalOutcome.Reloaded, result.Outcome);
        Assert.Equal("second\n", controller.File.Text.Text);
    }

    [Fact]
    public void Without_a_change_the_check_answers_None_and_asks_nothing()
    {
        string path = Write("notes.md", Utf8("first\n"));

        ExternalResult result = Check(Controller(path), Unasked<bool>(), UnaskedAnswer<bool>(), UnaskedAnswer<bool>());

        Assert.Equal(ExternalOutcome.None, result.Outcome);
    }

    [Fact]
    public void A_dirty_document_with_Keep_mine_keeps_the_text_and_the_next_save_does_not_ask()
    {
        string path = Write("notes.md", Utf8("first\n"));
        var controller = Controller(path);
        File.WriteAllText(path, "second\n");

        ExternalResult result = Check(controller, () => true, Answer(false), UnaskedAnswer<bool>());

        Assert.Equal(ExternalOutcome.KeptMine, result.Outcome);
        Assert.True(controller.IsDirty("edited\n"));
        Assert.Equal(SaveOutcome.Saved, Save(controller, "edited\n", UnaskedAnswer<ExternalChangeChoice>()).Outcome);
        Assert.Equal("edited\n", File.ReadAllText(path));
    }

    [Fact]
    public void A_dirty_document_with_Reload_reads_the_file()
    {
        string path = Write("notes.md", Utf8("first\n"));
        var controller = Controller(path);
        File.WriteAllText(path, "second\n");

        ExternalResult result = Check(controller, () => true, Answer(true), UnaskedAnswer<bool>());

        Assert.Equal(ExternalOutcome.Reloaded, result.Outcome);
        Assert.Equal("second\n", controller.File.Text.Text);
    }

    [Fact]
    public void A_deleted_file_with_Keep_becomes_an_unsaved_new_file_and_the_next_save_creates_it()
    {
        string path = Write("notes.md", Utf8("first\n"));
        var controller = Controller(path);
        File.Delete(path);

        ExternalResult result = Check(controller, () => true, UnaskedAnswer<bool>(), Answer(true));

        Assert.Equal(ExternalOutcome.KeptDeleted, result.Outcome);
        Assert.False(controller.File.Exists);
        Assert.True(controller.IsDirty("first\n"));
        Assert.Equal(SaveOutcome.Saved, Save(controller, "first\n", UnaskedAnswer<ExternalChangeChoice>()).Outcome);
        Assert.Equal("first\n", File.ReadAllText(path));
    }

    [Fact]
    public void A_deleted_file_with_Close_changes_nothing_and_says_close()
    {
        string path = Write("notes.md", Utf8("first\n"));
        var controller = Controller(path);
        File.Delete(path);

        ExternalResult result = Check(controller, () => true, UnaskedAnswer<bool>(), Answer(false));

        Assert.Equal(ExternalOutcome.Close, result.Outcome);
        Assert.True(controller.File.Exists);
    }

    [Fact]
    public void A_file_that_cannot_be_read_is_reported_once_and_then_the_check_answers_None()
    {
        string path = Write("notes.md", Utf8("first\n"));
        var controller = Controller(path);
        File.Delete(path);
        Directory.CreateDirectory(path);

        ExternalResult first = Check(controller, Unasked<bool>(), UnaskedAnswer<bool>(), UnaskedAnswer<bool>());
        ExternalResult second = Check(controller, Unasked<bool>(), UnaskedAnswer<bool>(), UnaskedAnswer<bool>());

        Assert.Equal(ExternalOutcome.Failed, first.Outcome);
        Assert.Contains("is a folder", first.Error, StringComparison.Ordinal);
        Assert.Equal(ExternalOutcome.None, second.Outcome);
    }

    private DocumentController Controller(string path) => new(TextFile.Open(path, (bytes, full) => SourceText.Decode(bytes, full)));

    // Runs a save whose question, if any, is answered at once, and returns its result.
    private static SaveResult Save(DocumentController controller, string text, Action<Action<ExternalChangeChoice>> ask)
    {
        SaveResult? result = null;
        controller.SaveFlow(text, ask, finished => result = finished);
        return result ?? throw new InvalidOperationException("The save did not finish.");
    }

    // Runs a check whose questions, if any, are answered at once, and returns its result.
    private static ExternalResult Check(DocumentController controller, Func<bool> isDirty, Action<Action<bool>> reload, Action<Action<bool>> keep)
    {
        ExternalResult? result = null;
        controller.CheckExternal(isDirty, reload, keep, finished => result = finished);
        return result ?? throw new InvalidOperationException("The check did not finish.");
    }

    private static Action<Action<T>> Answer<T>(T value) => answered => answered(value);

    private static Func<T> Unasked<T>() => () => throw new InvalidOperationException("This question must not be asked.");

    private static Action<Action<T>> UnaskedAnswer<T>() => _ => throw new InvalidOperationException("This question must not be asked.");

    private static UTF8Encoding Utf8NoBom => new(encoderShouldEmitUTF8Identifier: false);

    private static byte[] Utf8(string text) => Utf8NoBom.GetBytes(text);

    private string Write(string name, byte[] bytes)
    {
        Directory.CreateDirectory(_dir);
        string path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }
}
