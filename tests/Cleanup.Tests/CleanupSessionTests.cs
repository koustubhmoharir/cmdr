using Cleanup.Core.Config;
using Cleanup.Core.Scan;
using Cleanup.Tui;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Cleanup.Tests;

/// <summary>
/// The cleanup tab over a temporary world: the check, the ticks, the question and the deletion, the configuration in the tab, and the
/// deletion in progress. Keys go through the tab as the user sends them. The check and the deletion run on threads of their own, and their results
/// are run by the test when it pumps, so each step is decided by the test. Only the temporary world is ever deleted.
/// </summary>
[Collection("Terminal GUI")]
public sealed class CleanupSessionTests : IDisposable
{
    private const string Del = "_Delete";
    private readonly CleanupSessionFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public void The_check_starts_when_the_tab_is_first_shown_and_the_biggest_category_items_come_first()
    {
        Folder("go-build1", 100);
        Folder("go-build2", 9000);
        CleanupSession session = _fixture.Open();
        Assert.IsType<ReadyState>(session.State);
        Assert.Equal(0, session.Model.ItemCount);

        session.Activate();
        Assert.IsType<CheckingState>(session.State);
        Waited(session);

        Assert.Equal(2, session.Model.ItemCount);
        Assert.NotNull(session.Model.CheckedAtUtc);
        Assert.Equal("goBuildTemp", session.Model.Rows[1].Key.Id);
        session.Model.Expand(1);
        Assert.EndsWith("go-build2", session.Model.Rows[2].Title, StringComparison.Ordinal);
        Assert.EndsWith("go-build1", session.Model.Rows[3].Title, StringComparison.Ordinal);
    }

    [Fact]
    public void Space_ticks_a_category_with_its_items_and_the_totals_follow()
    {
        Folder("go-build1", 100);
        CleanupSession session = Checked();
        Assert.Equal(1, session.Model.TickedCount);

        session.Tab.HandleKey(Key.Space);

        Assert.Equal(0, session.Model.TickedCount);
        Assert.Equal(CleanupBox.Off, session.Model.BoxOf(session.Model.Rows[1]));
    }

    [Fact]
    public void F5_keeps_the_ticks_and_the_cursor_when_the_configuration_did_not_change()
    {
        Folder("go-build1", 100);
        Folder("go-build2", 100);
        CleanupSession session = Checked();
        session.Model.Expand(1);
        session.Model.CursorTo(3);
        string cursor = session.Model.Cursor!.Value.Id;
        session.Tab.HandleKey(Key.Space);
        Assert.Equal(1, session.Model.TickedCount);

        session.Tab.HandleKey(Key.F5);
        Waited(session);

        Assert.Equal(1, session.Model.TickedCount);
        Assert.Equal(cursor, session.Model.Cursor!.Value.Id);
    }

    [Fact]
    public void Del_asks_one_question_and_Delete_removes_the_items_from_the_disk_and_the_list()
    {
        Folder("go-build1", 100);
        Folder("go-build2", 100);
        CleanupSession session = Checked();
        _fixture.AutoAnswer = choices => 0;

        session.Tab.HandleKey(Key.Delete);
        _fixture.WaitUntil(() => !session.IsDeleting && session.Message is not null, "the deletion to end");

        (string title, string message, string[] choices) = _fixture.Asked.Single();
        Assert.Equal("Delete", title);
        Assert.StartsWith("Delete 2 items permanently? This frees ", message, StringComparison.Ordinal);
        Assert.Equal(new[] { "_Delete", "_Cancel" }, choices);
        Assert.False(Directory.Exists(Path.Combine(_fixture.World.Temp, "go-build1")));
        Assert.False(Directory.Exists(Path.Combine(_fixture.World.Temp, "go-build2")));
        Assert.Equal(0, session.Model.ItemCount);
        Assert.StartsWith("Deleted 2 items, ", session.Message, StringComparison.Ordinal);
        Assert.EndsWith(".", session.Message, StringComparison.Ordinal);
        Assert.IsType<ReadyState>(session.State);
    }

    [Fact]
    public void Del_with_nothing_ticked_says_so_and_asks_nothing()
    {
        Folder("go-build1", 100);
        CleanupSession session = Checked();
        session.Tab.HandleKey(Key.Space);

        session.Tab.HandleKey(Key.Delete);

        Assert.Empty(_fixture.Asked);
        Assert.Equal(CleanupTexts.NothingTicked, session.Message);
        Assert.True(Directory.Exists(Path.Combine(_fixture.World.Temp, "go-build1")));
    }

    [Fact]
    public void Del_while_a_question_is_open_does_not_open_a_second_one()
    {
        Folder("go-build1", 100);
        CleanupSession session = Checked();

        session.Tab.HandleKey(Key.Delete);
        session.Tab.HandleKey(Key.Delete);

        Assert.Single(_fixture.Asked);
        Assert.True(session.IsAsking);
        _fixture.Answer(1);
        Assert.False(session.IsAsking);
        Assert.True(Directory.Exists(Path.Combine(_fixture.World.Temp, "go-build1")));
    }

    [Fact]
    public void A_document_open_during_the_scan_disables_its_folder()
    {
        Folder("go-build1", 100);
        _fixture.Host.Open.Add(Path.Combine(_fixture.World.Temp, "go-build1", "data"));
        var session = Checked();
        session.Model.ExpandAll();
        var row = Assert.Single(session.Model.Rows, r => r.Key.Kind == CleanupRowKind.Refused);
        Assert.Equal(CleanupBox.None, session.Model.BoxOf(row));
        Assert.Contains("open document", row.Reason);
        Assert.Empty(session.Model.PlanDelete().Items);
    }

    [Fact]
    public void Recent_items_require_two_affirmative_answers_and_cancellation_preserves_the_selection()
    {
        Folder("go-build1", 100);
        _fixture.World.Now = DateTime.UtcNow;
        var session = Checked();
        var model = session.Model;
        int group = model.Rows.ToList().FindIndex(r => r.Key.Kind == CleanupRowKind.KeptCategory && r.CategoryId == "goBuildTemp");
        Assert.True(model.TickAt(group));
        session.Delete();
        Assert.Equal(new[] { "_Cancel", "C_ontinue" }, _fixture.Asked.Single().Choices);
        _fixture.Answer(0);
        Assert.Single(model.PlanDelete().UnsafeItems);
        session.Delete();
        _fixture.Answer(1);
        Assert.Equal("Delete", _fixture.Asked.Last().Title);
        _fixture.Answer(1);
        string path = Path.Combine(_fixture.World.Temp, "go-build1");
        Assert.True(Directory.Exists(path));
        session.Delete();
        _fixture.Answer(1);
        _fixture.Answer(0);
        _fixture.WaitUntil(() => !session.IsDeleting, "the deletion to end");
        Assert.False(Directory.Exists(path));
        Assert.Empty(model.PlanDelete().UnsafeItems);
        Assert.DoesNotContain(session.LastResult!.Categories.SelectMany(c => c.Refused), i => i.Path == path);
    }

    [Fact]
    public void An_item_that_holds_an_open_document_is_counted_in_the_question_and_kept()
    {
        Folder("go-build1", 100);
        Folder("go-build2", 100);
        string document = Path.Combine(_fixture.World.Temp, "go-build1", "data");
        CleanupSession session = Checked();
        _fixture.Host.Open.Add(document);
        _fixture.AutoAnswer = choices => 0;

        session.Tab.HandleKey(Key.Delete);
        _fixture.WaitUntil(() => !session.IsDeleting && session.Message is not null, "the deletion to end");

        (_, string message, _) = _fixture.Asked.Single();
        Assert.StartsWith("Delete 1 item permanently? This frees ", message, StringComparison.Ordinal);
        Assert.Contains("\n1 item holds an open document and is kept.", message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(Path.Combine(_fixture.World.Temp, "go-build1")));
        Assert.False(Directory.Exists(Path.Combine(_fixture.World.Temp, "go-build2")));
        Assert.StartsWith("Deleted 1 item, ", session.Message, StringComparison.Ordinal);
        Assert.EndsWith(", 1 left.", session.Message, StringComparison.Ordinal);
        Assert.Equal(1, session.Model.ItemCount);
        Assert.Equal(0, session.Model.TickedCount);
    }

    [Fact]
    public void A_stale_check_adds_its_line_to_the_question_and_Check_again_checks_again_without_deleting()
    {
        Folder("go-build1", 100);
        DateTime checkedAt = _fixture.World.Now;
        _fixture.Clock = () => checkedAt;
        CleanupSession session = Checked();
        _fixture.Clock = () => checkedAt.AddHours(2);
        _fixture.AutoAnswer = choices => choices.Length == 3 ? 1 : 2;

        session.Tab.HandleKey(Key.Delete);
        Waited(session);

        (_, string message, string[] choices) = _fixture.Asked.Single();
        Assert.Equal(new[] { "_Delete", "_Check again", "_Cancel" }, choices);
        Assert.Contains("\nThe check is 2 hours old. Files may have been used or changed since.", message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(Path.Combine(_fixture.World.Temp, "go-build1")));
        Assert.Equal(1, session.Model.ItemCount);
        Assert.Equal(_fixture.World.Now.AddHours(2), session.Model.CheckedAtUtc);
    }

    [Fact]
    public void Esc_stops_a_check_and_the_last_result_that_finished_comes_back()
    {
        Folder("go-build1", 100);
        Folder("go-build2", 100);
        CleanupSession session = Checked();
        CleanupScanResult last = session.LastResult!;
        int entered = _fixture.Gated.Entered;
        _fixture.Gated.Gate.Reset();

        session.Tab.HandleKey(Key.F5);
        _fixture.WaitUntil(() => _fixture.Gated.Entered > entered, "the check to reach its gate");
        session.Tab.HandleKey(Key.Esc);
        _fixture.Gated.Gate.Set();
        _fixture.WaitUntil(() => session.Message == CleanupTexts.CheckStopped, "the stop to show");

        Assert.IsType<ReadyState>(session.State);
        Assert.Same(last, session.LastResult);
        Assert.Equal(2, session.Model.ItemCount);
    }

    [Fact]
    public void Esc_with_no_finished_check_leaves_an_empty_list_and_the_message()
    {
        Folder("go-build1", 100);
        _fixture.Gated.Gate.Reset();
        CleanupSession session = _fixture.Open();
        int entered = _fixture.Gated.Entered;

        session.Activate();
        _fixture.WaitUntil(() => _fixture.Gated.Entered > entered, "the check to reach its gate");
        session.Tab.HandleKey(Key.Esc);
        _fixture.Gated.Gate.Set();
        _fixture.WaitUntil(() => session.Message == CleanupTexts.CheckStopped, "the stop to show");

        Assert.Null(session.LastResult);
        Assert.Equal(0, session.Model.ItemCount);
        Assert.IsType<ReadyState>(session.State);
    }

    [Fact]
    public void Disposing_while_a_check_runs_cancels_it_and_its_results_do_not_reach_the_tab()
    {
        Folder("go-build1", 100);
        _fixture.Gated.Gate.Reset();
        CleanupSession session = _fixture.Open();
        int entered = _fixture.Gated.Entered;
        session.Activate();
        _fixture.WaitUntil(() => _fixture.Gated.Entered > entered, "the check to reach its gate");

        session.Dispose();
        _fixture.Gated.Gate.Set();
        _fixture.Pump();

        Assert.Equal(0, session.Model.ItemCount);
        Assert.IsType<CheckingState>(session.State);
    }

    [Fact]
    public void F4_without_a_file_asks_to_create_it_and_Create_writes_the_minimal_config_and_opens_the_editor()
    {
        _fixture.AutoAnswer = choices => 0;
        CleanupSession session = _fixture.Open(FileCreation.Ask);

        session.Tab.HandleKey(Key.F4);

        (string title, string message, string[] choices) = _fixture.Asked.Single();
        Assert.Equal("Clean up disk", title);
        Assert.Equal($"There is no config yet. Create {_fixture.ConfigPath}?", message);
        Assert.Equal(new[] { "_Create", "_Cancel" }, choices);
        string text = File.ReadAllText(_fixture.ConfigPath);
        Assert.Contains("\"$schema\": \"" + CleanupConfig.SchemaUri + "\"", text, StringComparison.Ordinal);
        Assert.Contains("\"version\": 1", text, StringComparison.Ordinal);
        Assert.EndsWith("}", text.TrimEnd(), StringComparison.Ordinal);
        Assert.NotNull(session.Editor.Session);
    }

    [Fact]
    public void F4_without_a_file_and_Cancel_writes_nothing_and_opens_nothing()
    {
        _fixture.AutoAnswer = choices => 1;
        CleanupSession session = _fixture.Open(FileCreation.Ask);

        session.Tab.HandleKey(Key.F4);

        Assert.False(File.Exists(_fixture.ConfigPath));
        Assert.Null(session.Editor.Session);
    }

    [Fact]
    public void A_saved_config_is_read_and_checked_again_when_the_editor_goes_back()
    {
        Folder("go-build1", 100);
        File.WriteAllText(_fixture.ConfigPath, CleanupSessionFixture.ConfigSelecting(selected: true));
        CleanupSession session = Checked();
        CleanupScanResult before = session.LastResult!;
        session.Tab.HandleKey(Key.F4);
        Assert.NotNull(session.Editor.Session);
        bool saved = false;
        session.Editor.Session!.Save(ok => saved = ok);
        Assert.True(saved);

        session.Editor.Leave();

        Assert.Null(session.Editor.Session);
        Waited(session);
        Assert.NotSame(before, session.LastResult);
        Assert.Equal(1, session.Model.TickedCount);
    }

    [Fact]
    public void A_saved_config_that_does_not_load_shows_the_error_empties_the_list_and_F4_still_opens_the_editor()
    {
        File.WriteAllText(_fixture.ConfigPath, CleanupSessionFixture.ConfigSelecting(selected: true));
        CleanupSession session = Checked();
        session.Tab.HandleKey(Key.F4);
        session.Editor.Session!.Save(_ => { });
        File.WriteAllText(_fixture.ConfigPath, "{ not json");

        session.Editor.Leave();

        Assert.IsType<MessageState>(session.State);
        Assert.Equal(0, session.Model.ItemCount);
        session.Tab.HandleKey(Key.F4);
        Assert.NotNull(session.Editor.Session);
    }

    [Fact]
    public void A_category_whose_selected_setting_changed_follows_the_new_setting_and_the_user_ticks_stay_otherwise()
    {
        File.WriteAllText(_fixture.ConfigPath, CleanupSessionFixture.ConfigSelecting(selected: false));
        Folder("go-build1", 100);
        CleanupSession session = Checked();
        Assert.Equal(0, session.Model.TickedCount);

        session.Tab.HandleKey(Key.Space);
        Assert.Equal(1, session.Model.TickedCount);
        session.Tab.HandleKey(Key.F5);
        Waited(session);
        Assert.Equal(1, session.Model.TickedCount);

        File.WriteAllText(_fixture.ConfigPath, CleanupSessionFixture.ConfigSelecting(selected: true));
        session.Tab.HandleKey(Key.F5);
        Waited(session);
        Assert.Equal(1, session.Model.TickedCount);

        File.WriteAllText(_fixture.ConfigPath, CleanupSessionFixture.ConfigSelecting(selected: false));
        session.Tab.HandleKey(Key.F5);
        Waited(session);
        Assert.Equal(0, session.Model.TickedCount);
    }

    [Fact]
    public void Two_tabs_check_and_keep_their_own_lists_and_ticks()
    {
        Folder("go-build1", 100);
        CleanupSession first = _fixture.Open();
        CleanupSession second = _fixture.Open();
        first.Activate();
        second.Activate();
        Waited(first);
        Waited(second);

        first.Tab.HandleKey(Key.Space);

        Assert.Equal(0, first.Model.TickedCount);
        Assert.Equal(1, second.Model.TickedCount);
        Assert.Equal(1, first.Model.ItemCount);
        Assert.Equal(1, second.Model.ItemCount);
    }

    [Fact]
    public void Closing_while_the_deletion_runs_asks_and_stopping_waits_for_it()
    {
        Folder("go-build1", 100);
        CleanupSession session = Checked();
        _fixture.AutoAnswer = choices => 0;
        session.Tab.HandleKey(Key.Delete);
        Assert.True(session.IsDeleting);
        Assert.False(session.IsBusy); // running work is asked about, not waited for

        _fixture.NowAnswers.Enqueue(1);
        Assert.False(session.AskToClose("Close"));
        Assert.True(session.IsDeleting);

        _fixture.NowAnswers.Enqueue(0);
        Assert.True(session.AskToClose("Close"));
        Assert.True(session.FinishClose());
        Assert.False(session.IsDeleting);
        _fixture.Pump();
        (_, string message, string[] choices) = _fixture.Asked.Last(question => question.Title == "Clean up disk");
        Assert.Equal("Deleting is still running.", message);
        Assert.Equal(new[] { "_Stop and close", "_Cancel" }, choices);
    }

    [Fact]
    public void Deleting_2000_items_end_to_end_empties_the_list_and_the_disk()
    {
        for (int i = 0; i < 2000; i++)
        {
            Folder("go-build" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), 10);
        }

        CleanupSession session = Checked();
        Assert.Equal(2000, session.Model.ItemCount);
        _fixture.AutoAnswer = choices => 0;

        session.Tab.HandleKey(Key.Delete);
        _fixture.WaitUntil(() => !session.IsDeleting && session.Message is not null, "the deletion to end");

        Assert.Equal(0, session.Model.ItemCount);
        Assert.StartsWith("Deleted 2,000 items, ", session.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateDirectories(_fixture.World.Temp, "go-build*"));
    }

    [Fact]
    public void Enter_shows_the_folder_of_a_category_in_the_host_that_has_the_files()
    {
        Folder("go-build1", 100);
        CleanupSession session = Checked();

        session.Tab.HandleKey(Key.Enter);

        Assert.Single(_fixture.Host.Revealed);
        Assert.EndsWith("tmp", _fixture.Host.Revealed[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Enter_in_a_host_without_the_files_says_it_cannot_show_the_path()
    {
        Folder("go-build1", 100);
        CleanupSession session = _fixture.OpenWithPlainHost();
        session.Activate();
        Waited(session);

        session.Tab.HandleKey(Key.Enter);

        Assert.Equal("This host cannot show a path.", session.Message);
        Assert.Empty(_fixture.Host.Revealed);
    }

    // A file under the temporary folder of the world, which is a go-build folder: the category's items are the folders.
    private void Folder(string name, int bytes) => _fixture.World.File(Path.Combine("tmp", name, "data"), bytes);

    // A session shown and checked, with the check run to its end.
    private CleanupSession Checked()
    {
        CleanupSession session = _fixture.Open();
        session.Activate();
        Waited(session);
        return session;
    }

    // Runs the results of the check or the deletion until the tab is ready, and the deletion has ended.
    private void Waited(CleanupSession session) =>
        _fixture.WaitUntil(() => session.State is ReadyState or MessageState && !session.IsDeleting, "the check to end");
}
