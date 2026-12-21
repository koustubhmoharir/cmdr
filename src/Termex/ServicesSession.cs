using Services.Core;
using Services.Tui;
using Shared.Tui;
using Terminal.Gui.ViewBase;

namespace Termex;

internal sealed class ServicesSession : ToolSession
{
    private readonly ServicesView _list;
    private readonly CancellationTokenSource _life = new();
    private object? _timer;
    private CancellationTokenSource? _scan;
    private bool _pending;

    public ServicesSession(Workspace host) : base(host)
    {
        bool windows = host.ServiceManager.IsWindows;
        _list = new(host.App, windows);
        _list.RefreshRequested += Refresh;
        _list.ScopeChanged += () =>
        {
            _list.UpdateRows([]);
            _list.Status("Checking services…");
            Refresh();
        };
        _list.SudoRequested += () => Confirm.Choose(host.App, View, windows ? "UAC" : "Sudo",
            windows ? "Ask before requesting administrator access, request it automatically when required, or turn it off. Windows may prompt each time."
                : "Ask before using sudo, try it automatically when required, or turn it off for new requests. Existing log readers continue.",
            ["_Ask", "_Auto", "_Off"], choice =>
            {
                if (choice.HasValue) host.Sudo = (SudoMode)choice.Value;
                ShowMode();
            });
        _list.ActionRequested += Request;
        _list.LogsRequested += (row, sudo) =>
        {
            if (sudo && host.Sudo == SudoMode.Off) _list.Status("Sudo is off. Change the sudo setting first.", true);
            else if (!sudo || _list.Scope == ServiceScope.System) host.OpenJournal(_list.Scope, row.Unit, sudo);
        };
    }

    public override View View => _list;
    public override string Path => "Services";
    private void ShowMode() => _list.SetSudoMode(Host.Sudo.ToString());

    public override void Activate()
    {
        ShowMode();
        Refresh();
        _timer ??= Host.App.AddTimeout(TimeSpan.FromSeconds(2), () =>
        {
            if (_scan == null) Refresh();
            return true;
        });
    }

    public override void Deactivate()
    {
        if (_timer != null) Host.App.RemoveTimeout(_timer);
        _timer = null;
        CancelScan();
    }

    private void CancelScan()
    {
        _scan?.Cancel();
        _scan?.Dispose();
        _scan = null;
    }

    private void Refresh()
    {
        if (Disposed || Host.Active != this) return;
        CancelScan();
        var scan = _scan = new CancellationTokenSource();
        var scope = _list.Scope;
        var ct = scan.Token;
        _ = Task.Run(async () =>
        {
            IReadOnlyList<ServiceInfo>? rows = null;
            string? error = null;
            try { rows = await Host.ServiceManager.ListAsync(scope, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { error = ex.Message; }
            if (ct.IsCancellationRequested) return;
            Host.App.Invoke(() =>
            {
                if (_scan != scan) return;
                _scan = null;
                scan.Dispose();
                if (rows == null) _list.Status($"Service list stale · {error}", true);
                else _list.UpdateRows(rows);
            });
        });
    }

    private void Request(ServiceInfo service, ServiceAction action)
    {
        if (_pending) { _list.Status("Wait for the current service request to finish."); return; }
        var scope = _list.Scope;
        string unit = service.Unit;
        if (action == ServiceAction.Start) Begin();
        else Confirm.Choose(Host.App, View, $"{action} service",
            $"{action} {unit} ({scope})?\n{TextWidth.Clean(Host.ServiceManager.IsWindows ? service.DisplayName : service.Description)}\nThis can interrupt running work.",
            [$"_{action}", "_Cancel"], choice => { if (choice == 0) Begin(); });

        void Begin()
        {
            if (Disposed || _pending || Host.Active != this) return;
            _pending = true;
            _list.Pending(scope, unit, action);
            Run(false);
        }

        void Run(bool sudo)
        {
            var ct = _life.Token;
            _ = Task.Run(async () =>
            {
                ServiceResult result;
                try { result = await Host.ServiceManager.RunAsync(scope, unit, action, sudo, ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                catch (Exception ex) { result = new(Outcome.Error, ex.Message); }
                if (!ct.IsCancellationRequested) Host.App.Invoke(() => Complete(result, sudo));
            });
        }

        void Complete(ServiceResult result, bool sudo)
        {
            if (Disposed) return;
            if (!sudo && result.Outcome == Outcome.Denied && scope == ServiceScope.System)
            {
                OfferElevation($"{action} {unit} (System)", yes =>
                {
                    ShowMode();
                    if (yes) Run(true);
                    else Finish(result);
                });
                return;
            }
            if (!Host.ServiceManager.IsWindows && sudo && result.Outcome == Outcome.PasswordRequired)
            {
                int? code = Prompt(Systemd.Interactive(unit, action));
                result = code switch
                {
                    0 => new(Outcome.Success, ""),
                    null => new(Outcome.Error, "Authentication unavailable. Retry in the Services tab."),
                    _ => new(Outcome.Error, $"Sudo request cancelled or failed (exit {code}).")
                };
            }
            Finish(result);
        }

        void Finish(ServiceResult result)
        {
            _pending = false;
            _list.Pending(scope, unit, null);
            bool failed = result.Outcome != Outcome.Success;
            _list.Status(failed ? $"{unit} · {result.Message}" : $"{action} requested · {unit}", failed);
            Refresh();
        }
    }

    public override void Dispose()
    {
        Deactivate();
        _life.Cancel();
        _life.Dispose();
        base.Dispose();
    }
}
