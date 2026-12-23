using System.Text;
using Cfgedit.Core;
using Cfgedit.Tui;
using Cleanup.Core.Categories;
using Cleanup.Core.Config;
using Cleanup.Core.Deletion;
using Cleanup.Core.Scan;
using Cleanup.Core.Safety;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cleanup.Tui;

/// <summary>
/// A cleanup tab of an editor host (termex): the <see cref="CleanupView"/>, the check that fills it, the deletion of what the user ticked, and the
/// configuration, which F4 edits in the same tab with <see cref="TabConfigEditor"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Threads.</b> Every member runs on the UI thread. The check and the deletion run on threads of their own; what they report comes back through
/// <see cref="Dispatch"/>, which is the application's <c>Invoke</c>. A check's results are dropped when a newer check started or the tab was
/// disposed; the deletion's result is dropped after the tab was disposed.
/// </para>
/// <para>
/// <b>Questions.</b> Every question goes through a replaceable property (<see cref="Ask"/>, <see cref="AskNow"/>, <see cref="Report"/>), so a test
/// never leaves a dialog open. Only one delete question is open at a time.
/// </para>
/// <para>
/// <b>Ticks.</b> The model keeps the user's ticks across checks and reloads. A category whose <c>selected</c> setting changed in the configuration
/// follows the new setting, its own tick and the ticks of its items with it.
/// </para>
/// </remarks>
internal sealed class CleanupSession : IEditorSession, IEditorRunningWork, IEditorViewState
{
    /// <summary>How often the header's count of the deletion is read while it runs.</summary>
    internal static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>The longest that closing waits for a deletion to stop.</summary>
    private static readonly TimeSpan FinishWait = TimeSpan.FromSeconds(5);

    private readonly IEditorHost _host;
    private readonly string _path;
    private readonly Func<string?, CleanupEnvironment> _environmentFor;
    private readonly Func<DateTime> _utcNow;
    private readonly CleanupModel _model;
    private readonly CleanupView _tab;
    private readonly View _view;
    private readonly TabConfigEditor _editor;
    private CleanupSettings _settings;
    private bool _exists;
    private CleanupState _state = new ReadyState();
    private CleanupScanResult? _result;
    private IReadOnlyList<DiskSpaceInfo> _mounts = [];
    private int _checkId;
    private CancellationTokenSource? _checkCancel;
    private int _finished;
    private int _total;
    private bool _started;
    private bool _asking;
    private DeletionRun? _deletion;
    private object? _pollTimer;
    private long _revision;
    private bool _disposed;

    /// <param name="host">The host the tab is in. Its application runs the questions and receives the check's and the deletion's results.</param>
    /// <param name="path">The full path of the configuration. The file may not exist (see <paramref name="exists"/>).</param>
    /// <param name="settings">The configuration as it loaded, or the defaults.</param>
    /// <param name="exists">Whether the file exists.</param>
    /// <param name="environmentFor">The environment of a check, given the file's path or null without a file.</param>
    /// <param name="utcNow">The clock, in UTC: the age of the check and the stale warning are measured against it.</param>
    internal CleanupSession(
        IEditorHost host,
        string path,
        CleanupSettings settings,
        bool exists,
        Func<string?, CleanupEnvironment> environmentFor,
        Func<DateTime>? utcNow = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _path = path ?? throw new ArgumentNullException(nameof(path));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _exists = exists;
        _environmentFor = environmentFor ?? throw new ArgumentNullException(nameof(environmentFor));
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        Dispatch = action => _host.App.Invoke(action);
        Ask = (from, title, message, choices, chosen) => Confirm.Choose(_host.App, from, title, message, choices, chosen);
        AskNow = (title, message, choices) => Confirm.Choose(_host.App, title, message, choices);
        Report = text => Confirm.Error(_host.App, _tab, "Clean up disk", text);

        _model = new CleanupModel(path => DiskSpace.MountOf(path, _mounts) ?? string.Empty);
        _tab = new CleanupView(_model, _utcNow, TimeZoneInfo.Local, () => _mounts)
        {
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };
        _tab.ShowRequested += Show;
        _tab.DeleteRequested += Delete;
        _tab.CheckRequested += StartCheck;
        _tab.ConfigRequested += EditConfig;
        _tab.StopRequested += Stop;

        _view = new View { Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
        _view.Add(_tab);
        _editor = new TabConfigEditor(host, _view);
        _editor.Changed += RaiseChanged;
    }

    /// <summary>Runs a function on the UI thread. The application's <c>Invoke</c> by default; tests queue the calls and run them themselves.</summary>
    internal Action<Action> Dispatch { get; set; }

    /// <summary>Asks a question in the scope of a view, and calls back with the index of the button, or null when cancelled.</summary>
    internal Action<View?, string, string, string[], Action<int?>> Ask { get; set; }

    /// <summary>Asks a question application-modally and returns the index of the button, or null when cancelled.</summary>
    internal Func<string, string, string[], int?> AskNow { get; set; }

    /// <summary>Shows an error that the tab cannot show on its own.</summary>
    internal Action<string> Report { get; set; }

    /// <summary>The cleanup tab, the view the session shows. For the tests.</summary>
    internal CleanupView Tab => _tab;

    /// <summary>The model of the tab. For the tests.</summary>
    internal CleanupModel Model => _model;

    /// <summary>What the tab shows now. For the tests.</summary>
    internal CleanupState State => _state;

    /// <summary>The tab's editor. For the tests.</summary>
    internal TabConfigEditor Editor => _editor;

    /// <summary>The configuration as it loaded last. For the tests.</summary>
    internal CleanupSettings Settings => _settings;

    /// <summary>The last check that finished, which a stopped check goes back to. For the tests.</summary>
    internal CleanupScanResult? LastResult => _result;

    /// <summary>Whether a deletion runs. For the tests.</summary>
    internal bool IsDeleting => _deletion is not null;

    /// <summary>Whether a question of the tab is open. For the tests.</summary>
    internal bool IsAsking => _asking;

    public View View => _view;
    public string Path => _path;
    public bool IsDirty => _editor.Session?.IsDirty ?? false;
    /// <summary>
    /// Never busy: a deletion is running work, which the host asks about when it closes the tab (<see cref="AskToClose"/>), so that the close is
    /// asked for rather than waited for.
    /// </summary>
    public bool IsBusy => false;
    public long Revision => _revision;
    public string? LossWarning => null;
    public event Action? Changed;
    public bool PrepareToLeave() => _editor.Session?.PrepareToLeave() ?? true;

    public string CaptureViewState() => System.Text.Json.JsonSerializer.Serialize(_model.CaptureVisualState(_tab.VisualScroll));

    public void RestoreViewState(string state)
    {
        try
        {
            var saved = System.Text.Json.JsonSerializer.Deserialize<CleanupModel.VisualState>(state);
            if (saved is not null)
            {
                if (_model.RestoreVisualState(saved)) _tab.RestoreVisualScroll(saved.Scroll);
            }
        }
        catch (System.Text.Json.JsonException) { }
        catch (ArgumentException) { }
    }

    // The check starts the first time the tab is shown. The editor, when it is open, is the one that is shown and gets the focus.
    public void Activate()
    {
        if (_disposed)
        {
            return;
        }

        _tab.Activate();
        if (_editor.Session is { } editor)
        {
            editor.Activate();
            editor.View.SetFocus();
        }
        else
        {
            _tab.SetFocus();
        }

        if (!_started)
        {
            _started = true;
            StartCheck();
        }
    }

    public void Deactivate()
    {
        _tab.Deactivate();
        _editor.Session?.Deactivate();
    }

    /// <summary>The tab saves nothing: the save is the editor's, while it is open. Otherwise it completes at once with success.</summary>
    public void Save(Action<bool> completed)
    {
        ArgumentNullException.ThrowIfNull(completed);
        if (_editor.Session is { } editor)
        {
            editor.Save(completed);
            return;
        }

        completed(true);
    }

    /// <summary>The tab is never dirty by itself. Only a deletion that runs keeps it open: see <see cref="AskToClose"/>.</summary>
    public bool AskToClose(string title)
    {
        if (_deletion is null)
        {
            return true;
        }

        bool quit = title == "Quit";
        int? choice = AskNow("Clean up disk", "Deleting is still running.", [quit ? "_Stop and quit" : "_Stop and close", "_Cancel"]);
        return choice == 0;
    }

    /// <summary>Stops the deletion and waits for it to stop, for at most <see cref="FinishWait"/>. Returns false when it did not stop in time.</summary>
    public bool FinishClose()
    {
        if (_deletion is not { } run)
        {
            return true;
        }

        run.Cancel.Cancel();
        bool stopped;
        try
        {
            stopped = run.Task is not { } task || task.Wait(FinishWait);
        }
        catch (AggregateException)
        {
            stopped = true; // a fault is reported by the deletion's own result, which the closed tab drops
        }

        if (stopped)
        {
            _deletion = null;
            StopPoll();
        }

        return stopped;
    }

    /// <summary>Nothing was stopped by asking, so there is nothing to undo.</summary>
    public void CancelClose()
    {
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _checkCancel?.Cancel();
        _checkCancel = null;
        _deletion?.Cancel.Cancel();
        StopPoll();
        _editor.Dispose();
        _tab.Deactivate();
        _view.Remove(_tab);
        _tab.Dispose();
        _view.Dispose();
    }

    // One counter for the changes of the tab and of the editor shown over it: it only grows, so the host sees every change.
    private void RaiseChanged()
    {
        _revision++;
        Changed?.Invoke();
    }

    // The tab's state, with the view drawn from it.
    private void SetState(CleanupState state)
    {
        if (_state is CheckingState && state is not CheckingState) StopPoll();
        _state = state;
        _tab.SetState(state);
    }

    // The documents open in the host, which the deletion keeps. A host that does not have the files gives none.
    private IReadOnlyList<string> OpenDocuments() => _host is IEditorHostFiles files ? files.OpenFiles : [];

    /// <summary>
    /// Starts a check: the configuration is read again, the user's ticks follow it, and the categories arrive as they finish. A check that runs is
    /// stopped first, and its results are dropped.
    /// </summary>
    internal void StartCheck()
    {
        if (_disposed || _deletion is not null)
        {
            return;
        }

        _checkCancel?.Cancel();
        _checkCancel = null;
        _checkId++;
        int id = _checkId;
        if (!LoadConfig())
        {
            return;
        }

        var cancel = new CancellationTokenSource();
        _checkCancel = cancel;
        _finished = 0;
        _total = 0;
        _model.BeginCheck();
        SetState(new CheckingState(0, 0));
        CleanupSettings settings = _settings;
        string? configPath = _exists ? _path : null;
        var documents = OpenDocuments().ToArray();
        StopPoll();
        _pollTimer = _host.App.AddTimeout(PollInterval, () =>
        {
            if (_disposed || id != _checkId || _state is not CheckingState) return false;
            _tab.SetNeedsDraw();
            return true;
        });
        _ = Task.Run(() => RunCheck(id, settings, configPath, documents, cancel.Token));
    }

    // Reads the configuration. A file that does not load shows its message in the tab, empties the list and keeps the last configuration that loaded,
    // so that the next good one is compared with it. Returns false then.
    private bool LoadConfig()
    {
        bool exists = File.Exists(_path);
        CleanupSettings next;
        try
        {
            next = exists ? CleanupConfigLoader.Read(_path) : CleanupSettings.Default;
        }
        catch (Exception ex) when (ex is CleanupConfigException or IOException or UnauthorizedAccessException)
        {
            _result = null;
            _model.SetResult(new CleanupScanResult(null, []));
            SetState(new MessageState(ex.Message));
            return false;
        }

        // A category whose selected setting changed follows the new setting: its ticks are forgotten before the check lists it again.
        var changed = CleanupCategories.All
            .Where(category => _settings.SelectedBy(category) != next.SelectedBy(category))
            .Select(category => category.Id)
            .ToList();
        _exists = exists;
        _settings = next;
        if (changed.Count > 0)
        {
            _model.ForgetTicks(changed);
        }

        return true;
    }

    // The check, on a thread of its own. Its results are posted to the UI thread, in order, under its id.
    private void RunCheck(int id, CleanupSettings settings, string? configPath, string[] documents, CancellationToken cancellation)
    {
        try
        {
            IReadOnlyList<DiskSpaceInfo> startMounts = DiskSpace.Mounts();
            Post(id, () => _mounts = startMounts);
            CleanupEnvironment environment = _environmentFor(configPath);
            var progress = new CleanupProgress();
            progress.CategoriesReady += categories => Post(id, () =>
            {
                _model.SetPending(categories);
                SetTotal(categories.Count);
            });
            progress.CategoryProgress += (category, seen) => Post(id, () =>
            {
                _model.SetProgress(category, seen);
                _tab.Update();
                _tab.SetNeedsDraw();
            });
            var open = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>(PathComparison.Comparer);
            progress.CategoryFinished += category =>
            {
                var targets = category.Items.Concat(category.Refused.Select(i => i.OverrideItem).OfType<ScanItem>());
                foreach (var item in CleanupDeletion.HoldingOpenDocuments(targets, documents)) open.TryAdd(item.Path, 0);
                var shown = ProtectOpen(category, open);
                Post(id, () => AddCategory(shown));
            };
            CleanupScanResult result = CleanupScan.Run(settings, environment, progress, cancellation);
            cancellation.ThrowIfCancellationRequested(); // a stopped check shows nothing it found, even when the scan ended before it noticed
            IReadOnlyList<DiskSpaceInfo> mounts = DiskSpace.Mounts();
            if (!open.IsEmpty)
                result = result with { Categories = result.Categories.Select(c => ProtectOpen(c, open)).ToArray() };
            Post(id, () => FinishCheck(result, mounts));
        }
        catch (Exception) when (cancellation.IsCancellationRequested)
        {
            Post(id, StopCheck);
        }
        catch (Exception ex)
        {
            Post(id, () => FailCheck(ex.GetBaseException().Message));
        }
    }

    private static CategoryResult ProtectOpen(CategoryResult category, IReadOnlyDictionary<string, byte> open)
    {
        if (open.Count == 0) return category;
        var reason = new CleanupRefusal(RefusalKind.Protected, CleanupDeletion.HoldsOpenDocumentReason);
        var refused = category.Refused.Select(item => open.ContainsKey(item.Path)
            ? item with { OverrideItem = null, Refusal = reason } : item).ToList();
        var items = new List<ScanItem>();
        foreach (var item in category.Items)
        {
            if (open.ContainsKey(item.Path))
                refused.Add(new RefusedItem(item.Path, item.Size, reason, LastUsedUtc: item.LastUsedUtc));
            else items.Add(item);
        }
        return category with { Items = items, Refused = refused };
    }

    // The total is the number of categories this system runs, shown as the check goes: Checking… 8 of 14.
    private void SetTotal(int total)
    {
        _total = total;
        SetState(new CheckingState(_finished, _total));
    }

    private void AddCategory(CategoryResult result)
    {
        _finished++;
        _model.AddCategory(result);
        SetState(new CheckingState(_finished, _total));
    }

    private void FinishCheck(CleanupScanResult result, IReadOnlyList<DiskSpaceInfo> mounts)
    {
        _checkCancel = null;
        _mounts = mounts;
        _result = result;
        _model.SetResult(result);
        if (result.Message is not null && result.Categories.Count == 0)
        {
            SetState(new MessageState(result.Message));
            return;
        }

        SetState(new ReadyState());
    }

    // Esc stopped the check: what it found is not shown. The last result that finished comes back, else the list is empty.
    private void StopCheck()
    {
        _checkCancel = null;
        _model.SetResult(_result ?? new CleanupScanResult(null, []));
        SetState(new ReadyState());
        Say(CleanupTexts.CheckStopped);
    }

    /// <summary>The message the tab shows on its message line now, or null when none is shown. For the tests.</summary>
    internal string? Message { get; private set; }

    // Shows a message on the tab's message line, and keeps it for Message.
    private void Say(string text, bool error = false)
    {
        Message = text;
        _tab.ShowMessage(text, error);
    }

    private void FailCheck(string message)
    {
        _checkCancel = null;
        _result = null;
        _model.SetResult(new CleanupScanResult(null, []));
        SetState(new MessageState(CleanupTexts.Failed("The check", message)));
    }

    // Runs a callback on the UI thread for a check. The check's id must still be the current one, and the tab must not be disposed.
    private void Post(int id, Action action)
    {
        PostAlways(() =>
        {
            if (id == _checkId)
            {
                action();
            }
        });
    }

    // Runs a callback on the UI thread, unless the tab was disposed or the application stopped.
    private void PostAlways(Action action)
    {
        try
        {
            Dispatch(() =>
            {
                if (!_disposed)
                {
                    action();
                }
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            // The application has stopped, so there is nobody to show the result to.
        }
    }

    /// <summary>Esc: stops the deletion, or the check. A deletion's result still lists what is gone.</summary>
    internal void Stop()
    {
        if (_deletion is { } run)
        {
            run.Cancel.Cancel();
            return;
        }

        _checkCancel?.Cancel();
    }

    /// <summary>
    /// Del: asks the question about the ticked items that are not kept, when there are any. The plan is fixed when the question opens, and the deletion
    /// gets exactly that list. Items that hold an open document are kept and counted in the question.
    /// </summary>
    internal void Delete()
    {
        if (_disposed || _asking || _deletion is not null || _state is CheckingState)
        {
            return;
        }

        CleanupDeletePlan plan = _model.PlanDelete();
        if (plan.Items.Count == 0)
        {
            Say(CleanupTexts.NothingTicked);
            return;
        }

        IReadOnlyList<ScanItem> held = CleanupDeletion.HoldingOpenDocuments(plan.Items, OpenDocuments());
        CleanupDeletePlan remaining = _model.PlanDelete(held.Select(item => item.Path).ToHashSet(PathComparison.Comparer));
        if (remaining.Items.Count == 0)
        {
            Say(CleanupTexts.NothingLeft(held.Count));
            return;
        }

        if (remaining.UnsafeItems.Count == 0)
        {
            ConfirmDelete(remaining, held);
            return;
        }

        _asking = true;
        Ask(_tab, "Not safe to delete", CleanupTexts.UnsafeQuestion(remaining.UnsafeItems), ["_Cancel", "C_ontinue"], choice =>
        {
            _asking = false;
            if (choice == 1 && !_disposed && _state is ReadyState) ConfirmDelete(remaining, held);
        });
    }

    private void ConfirmDelete(CleanupDeletePlan remaining, IReadOnlyList<ScanItem> held)
    {
        TimeSpan? stale = StaleAge();
        CleanupQuestionText question = CleanupTexts.DeleteQuestion(remaining, held.Count, stale);
        string[] choices = stale is null ? ["_Delete", "_Cancel"] : ["_Delete", "_Check again", "_Cancel"];
        _asking = true;
        Ask(_tab, "Delete", CleanupTexts.QuestionMessage(question), choices, choice =>
        {
            _asking = false;
            if (_disposed || _state is not ReadyState)
            {
                return;
            }

            if (choice == 0)
            {
                StartDeletion(remaining, held);
            }
            else if (choice == 1 && stale is not null)
            {
                StartCheck();
            }
        });
    }

    // The age of the check when it is stale, or null when it is not, or when there is no check.
    private TimeSpan? StaleAge()
    {
        if (_model.CheckedAtUtc is not { } checkedAt)
        {
            return null;
        }

        DateTime now = _utcNow();
        return CleanupTexts.IsStale(checkedAt, now) ? now - checkedAt : null;
    }

    // Starts the deletion of the plan's items, on a thread of its own. The list cannot change meanwhile, and the header counts the items as they go.
    // The items that hold an open document are not in the plan: they are left with the reason, as the deletion leaves what it keeps.
    private void StartDeletion(CleanupDeletePlan plan, IReadOnlyList<ScanItem> held)
    {
        if (_result is null || _disposed)
        {
            return;
        }

        var run = new DeletionRun(plan.Items, held.Select(item => new LeftItem(item, CleanupDeletion.HoldsOpenDocumentReason)).ToList());
        _deletion = run;
        SetState(new DeletingState(0, run.Items.Count));
        RaiseChanged();
        try
        {
            _pollTimer = _host.App.AddTimeout(PollInterval, () =>
            {
                PollDeletion();
                return _deletion is not null;
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            _pollTimer = null;
        }

        run.Task = CleanupDeletion.StartAsync(run.Items, _result, OpenDocuments(), run.Progress, run.Cancel.Token,
            plan.UnsafeItems.Select(item => item.Path).ToHashSet(PathComparison.Comparer));
        _ = run.Task.ContinueWith(task => Outcome(run, task), TaskScheduler.Default);
    }

    // The header's count: the items before the one that holds the entry the job is on. It only grows, so the count never goes back.
    internal void PollDeletion()
    {
        if (_deletion is not { } run)
        {
            return;
        }

        int done = run.Done;
        for (string? path = run.Progress.Current; path is not null; path = System.IO.Path.GetDirectoryName(path))
        {
            if (run.Index.TryGetValue(path, out int index))
            {
                done = Math.Max(done, index);
                break;
            }
        }

        if (done != run.Done)
        {
            run.Done = done;
            SetState(new DeletingState(done, run.Items.Count));
        }
    }

    // On the deletion's thread: the result, or after a fault the items checked against the disk. Then the UI thread takes it.
    private void Outcome(DeletionRun run, Task<CleanupDeletionResult> task)
    {
        CleanupDeletionResult result;
        string? fault = null;
        if (task.IsCompletedSuccessfully)
        {
            result = task.Result;
        }
        else
        {
            fault = task.Exception?.GetBaseException().Message ?? "The deletion stopped.";
            result = CheckAgainstDisk(run.Items);
        }

        PostAlways(() => FinishDeletion(run, result, fault));
    }

    // After a fault: an item that is gone is deleted, and any other stays with the reason.
    private static CleanupDeletionResult CheckAgainstDisk(IReadOnlyList<ScanItem> items)
    {
        var deleted = new List<ScanItem>();
        var left = new List<LeftItem>();
        foreach (ScanItem item in items)
        {
            if (Present(item.Path))
            {
                left.Add(new LeftItem(item, "It was not deleted, because deleting failed."));
            }
            else
            {
                deleted.Add(item);
            }
        }

        return new CleanupDeletionResult(deleted, deleted.Sum(item => item.Size), left, Cancelled: false);
    }

    // Whether something is at the path: a file, a folder or a link. Unknown counts as there.
    private static bool Present(string path)
    {
        try
        {
            return File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return true;
        }
    }

    // The deletion ended, as the user saw it: the deleted items leave the list, the left ones show their reason and are unticked, and Free is read again.
    private void FinishDeletion(DeletionRun run, CleanupDeletionResult result, string? fault)
    {
        if (!ReferenceEquals(_deletion, run))
        {
            return;
        }

        _deletion = null;
        StopPoll();
        var deletedPaths = result.Deleted.Select(item => item.Path).ToList();
        List<LeftItem> left = [.. run.Held, .. result.Left];
        _model.RemoveItems(deletedPaths);
        _model.SetLeft(left);
        _result = Without(_result, deletedPaths);
        SetState(new ReadyState());
        RaiseChanged();
        RefreshMounts();
        if (fault is not null)
        {
            Say(CleanupTexts.Failed("Deleting", fault), error: true);
            return;
        }

        Say(CleanupTexts.EndMessage(result.Deleted.Count, result.DeletedBytes, left.Count, result.Cancelled));
    }

    // The check's result without the items that were deleted, so that a stopped check goes back to what is still there.
    private static CleanupScanResult? Without(CleanupScanResult? result, IReadOnlyList<string> deleted)
    {
        if (result is null || deleted.Count == 0)
        {
            return result;
        }

        var gone = deleted.ToHashSet(PathComparison.Comparer);
        return result with
        {
            Categories = result.Categories
                .Select(category => category with
                {
                    Items = category.Items.Where(item => !gone.Contains(item.Path)).ToList(),
                    Refused = category.Refused.Where(item => !gone.Contains(item.Path)).ToList(),
                })
                .ToList(),
        };
    }

    // Reads the free space again, off the UI thread.
    private void RefreshMounts() => _ = Task.Run(() => DiskSpace.Mounts()).ContinueWith(
        task =>
        {
            if (task.IsCompletedSuccessfully)
            {
                PostAlways(() =>
                {
                    _mounts = task.Result;
                    _tab.Update();
                });
            }
        },
        TaskScheduler.Default);

    private void StopPoll()
    {
        if (_pollTimer is null)
        {
            return;
        }

        try
        {
            _host.App.RemoveTimeout(_pollTimer);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            // The application has stopped, so its timers are gone.
        }

        _pollTimer = null;
    }

    /// <summary>Enter, or a double-click: shows the path in the host's browser. A host without the files cannot show it.</summary>
    internal void Show(string path)
    {
        if (_host is IEditorHostFiles files)
        {
            files.Reveal(path);
            return;
        }

        Say("This host cannot show a path.", error: true);
    }

    /// <summary>F4: edits the configuration in the tab. A missing file is created after the question.</summary>
    internal void EditConfig()
    {
        if (_disposed || _asking || _deletion is not null)
        {
            return;
        }

        if (File.Exists(_path))
        {
            OpenEditor();
            return;
        }

        _asking = true;
        Ask(_tab, "Clean up disk", $"There is no config yet. Create {_path}?", ["_Create", "_Cancel"], choice =>
        {
            _asking = false;
            if (_disposed || choice != 0 || _editor.Session is not null)
            {
                return;
            }

            try
            {
                CreateConfig();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Report(ex.Message);
                return;
            }

            OpenEditor();
        });
    }

    // The minimal configuration: its schema and its version. The folder is made when it is missing.
    private void CreateConfig()
    {
        string? folder = System.IO.Path.GetDirectoryName(_path);
        if (folder is not null)
        {
            UnixOwnership.CreateDirectory(folder);
        }

        string text = "{\n  \"$schema\": \"" + CleanupConfig.SchemaUri + "\",\n  \"version\": " + CleanupConfigLoader.FormatVersion + "\n}\n";
        AtomicFile.Write(_path, Encoding.UTF8.GetBytes(text));
    }

    // The editor replaces the tab's view. When it saved, the configuration is read again and checked again.
    private void OpenEditor()
    {
        var options = new TabConfigEditorOptions(
            "cleanup",
            new Uri(CleanupConfig.SchemaUri),
            [new CleanupConfigCheck()],
            "cleanup",
            System.IO.Path.GetFileName(_path));
        try
        {
            _editor.Open(_path, options, _tab, saved =>
            {
                if (saved && !_disposed)
                {
                    StartCheck();
                }
            });
        }
        catch (CfgeditException ex)
        {
            Report(ex.Message);
        }
    }

    /// <summary>
    /// The state of a deletion while it runs: the items in order, the index of each top-level item by path, and the progress of the job. The count
    /// is the items before the one the job is on.
    /// </summary>
    private sealed class DeletionRun
    {
        public DeletionRun(IReadOnlyList<ScanItem> items, IReadOnlyList<LeftItem> held)
        {
            Items = items;
            Held = held;
            Index = new Dictionary<string, int>(PathComparison.Comparer);
            for (int i = 0; i < items.Count; i++)
            {
                Index.TryAdd(items[i].Path, i);
            }
        }

        public IReadOnlyList<ScanItem> Items { get; }

        /// <summary>The items that were kept before the deletion, because they hold an open document.</summary>
        public IReadOnlyList<LeftItem> Held { get; }

        public Dictionary<string, int> Index { get; }

        public FileJobProgress Progress { get; } = new();

        public CancellationTokenSource Cancel { get; } = new();

        public Task<CleanupDeletionResult>? Task { get; set; }

        public int Done { get; set; }
    }
}
