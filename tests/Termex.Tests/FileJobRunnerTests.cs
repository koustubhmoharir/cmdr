using Shared.Core;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Termex;

namespace Termex.Tests;

/// <summary>The runner of the file jobs: one job at a time, its questions and guards on the UI thread, its completion, its cancel and its dispose.</summary>
public sealed class FileJobRunnerTests
{
    private static readonly FileJobRequest Request = new(FileJobKind.Copy, ["/source/a.txt"], "/target");
    private static readonly FileConflict Conflict = new("/source/a.txt", "/target/a.txt", false, true, 10, null, 20, null);
    private static readonly FileJobRequest TrashRequest = new(FileJobKind.Trash, ["/source/a.txt"], null);

    // Runs the steps on a UI loop of a real application, as the workspace does.
    private static void OnUi(Func<IApplication, IEnumerable<bool>> steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 20);
        var window = new Window { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), BorderStyle = LineStyle.None };
        UiScenario.Run(app, window, () => steps(app));
    }

    // A job that waits for nothing: it returns the result given.
    private static FileJobResult Returns(int done, IReadOnlyList<FileJobError>? errors = null, bool cancelled = false) =>
        new(done, 0, errors ?? [], cancelled, []);

    [Fact]
    public void A_finished_job_calls_completed_once_on_the_ui_thread_and_is_no_longer_running()
    {
        OnUi(Steps);

        IEnumerable<bool> Steps(IApplication app)
        {
            int ui = Environment.CurrentManagedThreadId;
            using var runner = new FileJobRunner(app, (_, _) => null, (_, _, _, _) => Returns(2));
            var calls = new List<(FileJobResult Result, int Thread)>();
            Assert.True(runner.Start(Request, result => calls.Add((result, Environment.CurrentManagedThreadId))));
            Assert.True(runner.IsRunning);
            Assert.False(runner.Start(Request, _ => calls.Add((Returns(0), -1))));

            foreach (bool tick in UiScenario.Until(() => calls.Count > 0, "The completion")) yield return tick;
            yield return true;
            Assert.Single(calls);
            Assert.Equal(ui, calls[0].Thread);
            Assert.Equal(2, calls[0].Result.Done);
            Assert.False(runner.IsRunning);
            Assert.Null(runner.Status);
        }
    }

    [Fact]
    public void A_guard_is_evaluated_on_the_ui_thread_and_its_answer_reaches_the_job()
    {
        OnUi(Steps);

        IEnumerable<bool> Steps(IApplication app)
        {
            int ui = Environment.CurrentManagedThreadId;
            int guardThread = -1;
            string? answer = "not asked";
            using var runner = new FileJobRunner(
                app,
                (operation, path) => { guardThread = Environment.CurrentManagedThreadId; return operation == "move" ? "Refused." : null; },
                (_, host, _, _) =>
                {
                    answer = host.Guard("move", "/target/a.txt");
                    return Returns(0);
                });
            bool done = false;
            runner.Start(Request, _ => done = true);
            foreach (bool tick in UiScenario.Until(() => done, "The completion")) yield return tick;
            Assert.Equal(ui, guardThread);
            Assert.Equal("Refused.", answer);
        }
    }

    [Fact]
    public void A_question_is_held_until_it_is_answered_and_the_answer_reaches_the_job()
    {
        OnUi(Steps);

        IEnumerable<bool> Steps(IApplication app)
        {
            ConflictAnswer? answer = null;
            using var runner = new FileJobRunner(app, (_, _) => null, (_, host, _, _) =>
            {
                answer = host.Resolve(Conflict);
                return Returns(answer.Choice == ConflictChoice.KeepBoth ? 1 : 0);
            });
            bool done = false;
            runner.Start(Request, _ => done = true);
            foreach (bool tick in UiScenario.Until(() => runner.NeedsAnswer, "The question")) yield return tick;
            Assert.Same(Conflict, runner.Question);
            Assert.Equal("Copy needs an answer", runner.Status);
            Assert.Null(answer);
            yield return true;
            Assert.False(done);

            runner.Answer(new ConflictAnswer(ConflictChoice.KeepBoth, true));
            Assert.False(runner.NeedsAnswer);
            Assert.Null(runner.Question);
            foreach (bool tick in UiScenario.Until(() => done, "The completion")) yield return tick;
            Assert.Equal(new ConflictAnswer(ConflictChoice.KeepBoth, true), answer);
        }
    }

    [Fact]
    public void Cancel_while_a_question_is_pending_answers_it_with_a_cancel_and_the_job_ends_cancelled()
    {
        OnUi(Steps);

        IEnumerable<bool> Steps(IApplication app)
        {
            ConflictAnswer? answer = null;
            using var runner = new FileJobRunner(app, (_, _) => null, (_, host, _, token) =>
            {
                answer = host.Resolve(Conflict);
                return Returns(0, cancelled: token.IsCancellationRequested);
            });
            FileJobResult? result = null;
            runner.Start(Request, r => result = r);
            foreach (bool tick in UiScenario.Until(() => runner.NeedsAnswer, "The question")) yield return tick;

            runner.Cancel();
            Assert.False(runner.NeedsAnswer);
            Assert.Equal("Cancelling…", runner.Status);
            foreach (bool tick in UiScenario.Until(() => result is not null, "The completion")) yield return tick;
            Assert.True(result!.Cancelled);
            Assert.Equal(ConflictChoice.Cancel, answer!.Choice);
            Assert.False(runner.IsRunning);
        }
    }

    [Fact]
    public void Cancel_before_a_guard_is_answered_does_not_call_the_guard_and_the_job_goes_on_to_its_end()
    {
        OnUi(Steps);

        IEnumerable<bool> Steps(IApplication app)
        {
            int guardCalls = 0;
            string? refusal = null;
            var reached = new ManualResetEventSlim();
            var release = new ManualResetEventSlim();
            using var runner = new FileJobRunner(app, (_, _) => { guardCalls++; return null; }, (_, host, _, _) =>
            {
                reached.Set();
                release.Wait();
                refusal = host.Guard("overwrite", "/target/a.txt");
                return Returns(0, cancelled: true);
            });
            FileJobResult? result = null;
            runner.Start(Request, r => result = r);
            foreach (bool tick in UiScenario.Until(() => reached.IsSet, "The job before its guard")) yield return tick;

            // The cancel comes before the job asks, so the request is never posted to the UI thread.
            runner.Cancel();
            release.Set();
            foreach (bool tick in UiScenario.Until(() => result is not null, "The completion")) yield return tick;
            Assert.Equal(0, guardCalls);
            Assert.NotNull(refusal);
            Assert.True(result!.Cancelled);
        }
    }

    [Fact]
    public void A_job_that_throws_ends_with_the_error_as_a_problem_until_it_is_seen()
    {
        OnUi(Steps);

        IEnumerable<bool> Steps(IApplication app)
        {
            using var runner = new FileJobRunner(app, (_, _) => null, (_, _, _, _) => throw new InvalidOperationException("The disk is full."));
            FileJobResult? result = null;
            runner.Start(Request, r => result = r);
            foreach (bool tick in UiScenario.Until(() => result is not null, "The completion")) yield return tick;

            Assert.Equal(new[] { "The disk is full." }, result!.Errors.Select(error => error.Message));
            Assert.Equal("Copy: 1 problem", runner.Status);
            Assert.Equal(FileJobKind.Copy, runner.Unseen!.Value.Kind);

            runner.MarkSeen();
            Assert.Null(runner.Unseen);
            Assert.Null(runner.Status);
        }
    }

    [Fact]
    public void A_later_job_without_problems_keeps_the_problems_of_an_earlier_one_until_they_are_seen()
    {
        OnUi(Steps);

        IEnumerable<bool> Steps(IApplication app)
        {
            var results = new List<FileJobResult>();
            var jobs = new Queue<Func<FileJobResult>>(
            [
                () => Returns(0, [new FileJobError("/a", "Cannot copy a.")]),
                () => Returns(1),
            ]);
            using var runner = new FileJobRunner(app, (_, _) => null, (_, _, _, _) => jobs.Dequeue()());
            runner.Start(Request, results.Add);
            foreach (bool tick in UiScenario.Until(() => results.Count == 1, "The first completion")) yield return tick;
            runner.Start(Request, results.Add);
            foreach (bool tick in UiScenario.Until(() => results.Count == 2, "The second completion")) yield return tick;

            Assert.NotNull(runner.Unseen);
            Assert.Equal("Copy: 1 problem", runner.Status);
        }
    }

    [Fact]
    public void Dispose_during_a_question_stops_the_job_and_completes_it_once_without_waiting_for_the_ui()
    {
        bool returned = false;
        OnUi(Steps);

        IEnumerable<bool> Steps(IApplication app)
        {
            var calls = new List<FileJobResult>();
            var runner = new FileJobRunner(app, (_, _) => null, (_, host, _, token) =>
            {
                host.Resolve(Conflict);
                returned = true;
                return Returns(0, cancelled: token.IsCancellationRequested);
            });
            runner.Start(Request, calls.Add);
            foreach (bool tick in UiScenario.Until(() => runner.NeedsAnswer, "The question")) yield return tick;

            runner.Dispose();
            Assert.True(returned);
            Assert.Single(calls);
            Assert.True(calls[0].Cancelled);
            runner.Dispose();
            Assert.False(runner.Start(Request, _ => { }));

            // The worker's own completion is posted to this thread and must not complete the job a second time.
            yield return true;
            yield return true;
            Assert.Single(calls);
        }
    }

    [Fact]
    public void A_set_aside_question_is_held_until_it_is_answered_and_the_answer_reaches_the_job()
    {
        OnUi(Steps);

        IEnumerable<bool> Steps(IApplication app)
        {
            bool? answer = null;
            FileJobError[] items = [new FileJobError("/source/a.txt", "'/source/a.txt' cannot go to the Trash: its file system has no Trash you can write to.")];
            using var runner = new FileJobRunner(app, (_, _) => null, (_, host, _, _) =>
            {
                answer = host.DeletePermanently(items);
                return Returns(0);
            });
            bool done = false;
            runner.Start(TrashRequest, _ => done = true);
            foreach (bool tick in UiScenario.Until(() => runner.NeedsAnswer, "The question")) yield return tick;
            Assert.Same(items, runner.SetAside);
            Assert.Equal("Delete needs an answer", runner.Status);
            Assert.Null(answer);
            yield return true;
            Assert.False(done);

            runner.AnswerSetAside(true);
            Assert.False(runner.NeedsAnswer);
            Assert.Null(runner.SetAside);
            foreach (bool tick in UiScenario.Until(() => done, "The completion")) yield return tick;
            Assert.Equal(true, answer);
        }
    }

    [Fact]
    public void Cancel_while_a_set_aside_question_is_pending_leaves_the_items_and_the_job_ends_cancelled()
    {
        OnUi(Steps);

        IEnumerable<bool> Steps(IApplication app)
        {
            bool? answer = null;
            FileJobError[] items = [new FileJobError("/source/a.txt", "'/source/a.txt' cannot go to the Trash: a reason.")];
            using var runner = new FileJobRunner(app, (_, _) => null, (_, host, _, token) =>
            {
                answer = host.DeletePermanently(items);
                return Returns(0, cancelled: token.IsCancellationRequested);
            });
            FileJobResult? result = null;
            runner.Start(TrashRequest, r => result = r);
            foreach (bool tick in UiScenario.Until(() => runner.NeedsAnswer, "The question")) yield return tick;

            runner.Cancel();
            Assert.False(runner.NeedsAnswer);
            Assert.Null(runner.SetAside);
            foreach (bool tick in UiScenario.Until(() => result is not null, "The completion")) yield return tick;
            Assert.Equal(false, answer);
            Assert.True(result!.Cancelled);
        }
    }

    [Fact]
    public void AnswerSetAside_does_nothing_when_no_question_is_pending()
    {
        OnUi(Steps);

        IEnumerable<bool> Steps(IApplication app)
        {
            using var runner = new FileJobRunner(app, (_, _) => null, (_, _, _, _) => Returns(0));
            runner.AnswerSetAside(true);
            Assert.False(runner.NeedsAnswer);
            Assert.Null(runner.SetAside);
            yield return true;
        }
    }

    [Theory]
    [InlineData(FileJobKind.Copy, 450L, 1000L, 0, null, "Copying 45%")]
    [InlineData(FileJobKind.Move, 0L, null, 1, 4, "Moving 25%")]
    [InlineData(FileJobKind.Copy, 0L, null, 0, null, "Copying…")]
    [InlineData(FileJobKind.Move, 0L, null, 0, null, "Moving…")]
    [InlineData(FileJobKind.Copy, 2000L, 1000L, 0, null, "Copying 100%")]
    [InlineData(FileJobKind.Copy, 0L, 0L, 1, 2, "Copying 50%")]
    [InlineData(FileJobKind.Delete, 0L, null, 1234, null, "Deleting 1,234")]
    [InlineData(FileJobKind.Trash, 0L, null, 3, null, "Deleting 3")]
    public void The_progress_text_is_by_bytes_then_by_items_then_plain(FileJobKind kind, long bytesDone, long? bytesTotal, int itemsDone, int? itemsTotal, string expected)
    {
        Assert.Equal(expected, FileJobRunner.ProgressText(kind, bytesDone, bytesTotal, itemsDone, itemsTotal));
    }

    [Theory]
    [InlineData(FileJobKind.Copy, "Copy")]
    [InlineData(FileJobKind.Move, "Move")]
    [InlineData(FileJobKind.Delete, "Delete")]
    [InlineData(FileJobKind.Trash, "Delete")]
    public void The_verb_of_a_job_kind_is_the_word_the_status_and_the_menus_use(FileJobKind kind, string verb)
    {
        Assert.Equal(verb, FileJobRunner.Verb(kind));
    }
}
