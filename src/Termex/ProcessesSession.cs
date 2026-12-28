using Processes.Core;
using Processes.Tui;
using Shared.Tui;
using Terminal.Gui.ViewBase;

namespace Termex;

internal sealed class ProcessesSession : ToolSession
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan FirstInterval = TimeSpan.FromMilliseconds(500);

    private readonly ProcessesView _list;

    // A cancelled read can still be running, and the source takes one at a time.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _scan, _details;
    private object? _timer;
    private int _reads;
    private bool _again;

    public ProcessesSession(Workspace host) : base(host)
    {
        _list = new(host.App);
        _list.RefreshRequested += () => Read(everything: true);
        _list.DetailsRequested += ShowDetails;
        _list.FolderRequested += host.ShowFolder;
    }

    public override View View => _list;
    public override string Path => "Processes";

    public override void Activate()
    {
        if (_timer is null && _scan is null) _reads = 0;
        Read(everything: false);
    }

    public override void Deactivate()
    {
        RemoveTimer();
        Cancel(ref _scan);
        Cancel(ref _details);
        _again = false;
    }

    private static void Cancel(ref CancellationTokenSource? source)
    {
        source?.Cancel();
        source?.Dispose();
        source = null;
    }

    private void RemoveTimer()
    {
        if (_timer != null) Host.App.RemoveTimeout(_timer);
        _timer = null;
    }

    private void Read(bool everything)
    {
        if (Disposed || Host.Active != this) return;
        if (_scan != null)
        {
            // Read once more after the one that runs.
            _again |= everything;
            return;
        }

        RemoveTimer();
        var scan = _scan = new CancellationTokenSource();
        var ct = scan.Token;
        var source = Host.ProcessSource;
        _ = Task.Run(async () =>
        {
            ProcessSnapshot? snapshot = null;
            string? error = null;
            try
            {
                await _gate.WaitAsync(ct);
                try { snapshot = source.Read(everything, ct); }
                finally { _gate.Release(); }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { error = ex.Message; }
            if (ct.IsCancellationRequested) return;
            Host.App.Invoke(() =>
            {
                if (_scan != scan) return;
                _scan = null;
                scan.Dispose();
                if (snapshot == null) _list.Status($"{ProcessesView.StaleStatus} · {error}", true);
                else _list.Update(snapshot);
                _reads++;
                if (_again)
                {
                    _again = false;
                    Read(everything: true);
                }
                else _timer = Host.App.AddTimeout(_reads < 2 ? FirstInterval : Interval, () =>
                {
                    _timer = null;
                    Read(everything: false);
                    return false;
                });
            });
        });
    }

    private void ShowDetails(ProcessRow row)
    {
        if (row.Ended) { Ended(row); return; }
        if (_details != null) return;
        var read = _details = new CancellationTokenSource();
        var ct = read.Token;
        var source = Host.ProcessSource;
        _ = Task.Run(() =>
        {
            ProcessDetails? details = null;
            string? error = null;
            try { details = source.ReadDetails(row.Key, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { error = ex.Message; }
            if (ct.IsCancellationRequested) return;
            Host.App.Invoke(() =>
            {
                if (_details != read) return;
                _details = null;
                read.Dispose();
                if (error != null) { _list.Status($"Cannot read the details · {error}", true); return; }
                if (details == null || _list.DetailsText(row.Key, details) is not { } text) { Ended(row); return; }
                var dialog = new ValueDialog(Host.App, TextWidth.Clean(row.Title), text, Copy)
                {
                    // A title can contain the underscore that would mark a hot key.
                    HotKeySpecifier = new System.Text.Rune('\uffff'),
                };
                DialogScope.Show(Host.App, View, dialog, _ => { });
            });
        });
    }

    private void Ended(ProcessRow row) => _list.Status($"The process {row.Key.Pid} has ended.", true);

    private void Copy(string text)
    {
        Host.App.Driver?.WriteRaw(Osc52.Build(text));
        Host.App.Clipboard?.TrySetClipboardData(text);
    }

    public override void Dispose()
    {
        Deactivate();
        base.Dispose();
    }
}
