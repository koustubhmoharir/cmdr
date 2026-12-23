using System.ComponentModel;

namespace Services.Core;

// The abstraction keeps the state machine testable without modifying machine services.
internal interface IWindowsServiceControl
{
    IReadOnlyList<WindowsServiceSnapshot> List(CancellationToken ct);
    IWindowsServiceHandle Open(string name, ServiceAction action);
}
internal interface IWindowsServiceHandle : IDisposable
{
    WindowsServiceSnapshot Query(bool includeConfig = false);
    void Start();
    void Stop();
}
internal record WindowsServiceSnapshot(string Name, string DisplayName, uint Type, uint State, uint Controls, uint Pid, string Startup, string Description, uint Win32Exit = 0, string Publisher = "");

public sealed class WindowsServices : IServiceManager
{
    private readonly Func<string, ServiceAction, CancellationToken, Task<ServiceResult>> elevate;
    private readonly IWindowsServiceControl control;
    public bool IsWindows => true;
    public WindowsServices(Func<string, ServiceAction, CancellationToken, Task<ServiceResult>> elevate) : this(elevate, new NativeWindowsServiceControl()) { }
    internal WindowsServices(Func<string, ServiceAction, CancellationToken, Task<ServiceResult>> elevate, IWindowsServiceControl control)
    {
        this.elevate = elevate ?? throw new ArgumentNullException(nameof(elevate));
        this.control = control ?? throw new ArgumentNullException(nameof(control));
    }

    public static bool ValidName(string unit) => !string.IsNullOrWhiteSpace(unit) && unit.Length <= 256 && !unit.Any(c => c is '/' or '\\' || char.IsControl(c));
    public Task<IReadOnlyList<ServiceInfo>> ListAsync(ServiceScope scope, CancellationToken ct)
    {
        if (scope != ServiceScope.System) throw new ArgumentException("Windows supports local system services only.", nameof(scope));
        ct.ThrowIfCancellationRequested();
        var list = control.List(ct)
            .Where(s => (s.Type & 0x30) != 0 && ValidName(s.Name))
            .Select(s =>
            {
                bool failed = s.State == 1 && s.Win32Exit is not (0 or 1077);
                return new ServiceInfo(s.Name, failed ? ServiceState.Failed : State(s.State),
                    s.Startup, s.Description, s.Pid > 0 && s.Pid <= int.MaxValue ? (int)s.Pid : null,
                    null, failed ? $"Exit code {s.Win32Exit}" : "")
                {
                    DisplayName = s.DisplayName,
                    Publisher = s.Publisher,
                    AcceptsStop = (s.Controls & 1) != 0,
                    IsDisabled = s.Startup == "disabled"
                };
            })
            .OrderBy(s => s.Unit, StringComparer.OrdinalIgnoreCase).ToArray();
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<ServiceInfo>>(list);
    }

    private static ServiceState State(uint state) => state switch
    {
        1 => ServiceState.Stopped,
        2 => ServiceState.Starting,
        3 => ServiceState.Stopping,
        4 => ServiceState.Running,
        5 => ServiceState.Continuing,
        6 => ServiceState.Pausing,
        7 => ServiceState.Paused,
        _ => ServiceState.Unknown
    };

    public async Task<ServiceResult> RunAsync(ServiceScope scope, string unit, ServiceAction action, bool sudo, CancellationToken ct)
    {
        if (scope != ServiceScope.System) throw new ArgumentException("Windows supports local system services only.", nameof(scope));
        if (!ValidName(unit)) throw new ArgumentException("Expected an exact service name.", nameof(unit));
        if (!Enum.IsDefined(action)) throw new ArgumentOutOfRangeException(nameof(action));
        ct.ThrowIfCancellationRequested();
        if (sudo) return await elevate(unit, action, ct);
        bool stopped = false, mutated = false;
        try
        {
            using var service = control.Open(unit, action);
            var s = service.Query(includeConfig: action != ServiceAction.Stop);
            if ((s.Type & 0x30) == 0) return new(Outcome.Error, "The target is not a Win32 service.");
            if (action is ServiceAction.Start or ServiceAction.Restart && s.Startup == "disabled") return new(Outcome.Error, "The service is disabled.");
            if (action == ServiceAction.Start)
            {
                if (s.State != 1) return new(Outcome.Error, "The service is not stopped.");
                ct.ThrowIfCancellationRequested();
                service.Start();
                mutated = true;
                await WaitFor(service, 4, ct);
            }
            else
            {
                if (s.State is not (4 or 7) || (s.Controls & 1) == 0) return new(Outcome.Error, "The service cannot currently be stopped.");
                ct.ThrowIfCancellationRequested();
                service.Stop();
                mutated = true;
                // Once a restart has accepted STOP, complete its bounded sequence even
                // if the tab closes, so cancellation does not strand the service.
                var completionToken = action == ServiceAction.Restart ? CancellationToken.None : ct;
                await WaitFor(service, 1, completionToken);
                stopped = true;
                if (action == ServiceAction.Restart)
                {
                    s = service.Query(includeConfig: true);
                    if ((s.Type & 0x30) == 0 || s.State != 1 || s.Startup == "disabled") return new(Outcome.PartialFailure, "Service stopped but could not be restarted.");
                    service.Start();
                    await WaitFor(service, 4, completionToken);
                }
            }
            return new(Outcome.Success, "Service operation completed.");
        }
        catch (Win32Exception ex)
        {
            var outcome = stopped ? Outcome.PartialFailure :
                !mutated && ex.NativeErrorCode == 5 ? Outcome.Denied : Outcome.Error;
            return new(outcome, stopped ? $"Service stopped but restart failed: {ex.Message}" : ex.Message)
                { NativeError = ex.NativeErrorCode };
        }
        catch (TimeoutException ex)
        {
            return new(stopped ? Outcome.PartialFailure : Outcome.Error,
                stopped ? $"Service stopped but restart failed: {ex.Message}" : ex.Message) { NativeError = 1460 };
        }
    }
    private static async Task WaitFor(IWindowsServiceHandle service, uint state, CancellationToken ct)
    {
        var deadline = System.Diagnostics.Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(30))
        {
            ct.ThrowIfCancellationRequested();
            var current = service.Query();
            if (current.State == state) return;
            if (current.State is not (2 or 3 or 5 or 6))
            {
                if (current.State == 1 && current.Win32Exit != 0) throw new Win32Exception((int)current.Win32Exit);
                throw new Win32Exception(1062, "Service reached an unexpected state.");
            }
            await Task.Delay(250, ct);
        }
        throw new TimeoutException("Timed out waiting for the service.");
    }
}
