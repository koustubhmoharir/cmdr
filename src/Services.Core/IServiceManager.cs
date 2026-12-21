namespace Services.Core;

public interface IServiceManager
{
    bool IsWindows { get; }
    Task<IReadOnlyList<ServiceInfo>> ListAsync(ServiceScope scope, CancellationToken ct);
    Task<ServiceResult> RunAsync(ServiceScope scope, string unit, ServiceAction action, bool sudo, CancellationToken ct);
}

public enum ServiceScope { System, User }
public enum ServiceAction { Start, Stop, Restart }
public enum ServiceState { Running, Stopped, Failed, Starting, Stopping, Restarting, Paused, Pausing, Continuing, Active, Unknown }
public record ServiceInfo(string Unit, ServiceState State, string Startup, string Description, int? Pid, TimeSpan? Uptime, string Detail)
{
    public string DisplayName { get; init; } = "";
    public string Publisher { get; init; } = "";
    public bool AcceptsStop { get; init; } = true;
    public bool IsDisabled { get; init; }
    private bool StartAllowed => !IsDisabled && Startup is not ("masked" or "masked-runtime");
    public bool IsLive => State is not (ServiceState.Stopped or ServiceState.Unknown);
    public bool CanStart => (State is ServiceState.Stopped or ServiceState.Failed) && StartAllowed;
    public bool CanStop => AcceptsStop && State is ServiceState.Running or ServiceState.Active or ServiceState.Paused;
    public bool CanRestart => CanStop && StartAllowed;
}

public enum Outcome { Success, Denied, PasswordRequired, Error, PartialFailure }
public record ServiceResult(Outcome Outcome, string Message)
{
    public int NativeError { get; init; }
}
