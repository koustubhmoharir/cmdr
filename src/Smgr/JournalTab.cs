using System.Diagnostics;
using System.Threading.Channels;
using Logvu.Tui;
using Services.Core;
using Terminal.Gui.ViewBase;

namespace Smgr;

// One reader per tab. A bounded pipe between the process and UI applies backpressure
// during bursts and while the terminal has been handed to an interactive command.
internal sealed class JournalTab : ElevatingSession
{
    private readonly JournalSession _viewer;
    private readonly IServiceEvents? _events;
    private CancellationTokenSource? _reader;
    private object? _timer;
    private CancellationTokenSource? _history;
    private bool _sudo, _started;
    public ServiceScope Scope { get; }
    public string Unit { get; }
    public override View View => _viewer.View;
    private string Label => _events == null && Unit.EndsWith(".service", StringComparison.Ordinal) ? Unit[..^8] : Unit;
    public override string Path => $"{(Scope == ServiceScope.User ? "User " : "")}{Label} logs{(_sudo ? " [sudo]" : "")}";

    internal JournalTab(SmgrWindow host, ServiceScope scope, string unit, bool sudo, IServiceEvents? events = null) : base(host)
    {
        Scope = scope;
        Unit = unit;
        _events = events;
        _sudo = sudo;
        _viewer = new(host, Path);
        _viewer.OlderRequested += cursor => Older(cursor);
        _viewer.HostCommands = host.RestartCommands;
    }

    public override void Activate()
    {
        _viewer.Activate();
        if (!_started)
        {
            _started = true;
            Start(_sudo);
        }
    }

    public override void Deactivate() => _viewer.Deactivate();

    internal void Reopen(bool sudo)
    {
        if (_reader == null || sudo && !_sudo) Start(sudo);
    }

    private void Start(bool sudo, bool authenticated = false, bool limited = false)
    {
        if (Disposed) return;
        if (sudo && (Scope != ServiceScope.System || Host.Sudo == SudoMode.Off))
        {
            _viewer.Status("Sudo is unavailable for this request.", true);
            return;
        }
        Stop();
        _sudo = sudo;
        Relabel();
        var source = _reader = new CancellationTokenSource();
        var ct = source.Token;
        var pipe = Channel.CreateBounded<string>(1024);
        if (_events != null) _viewer.Status("System log · Service Control Manager events 7011, 7023, 7031 and 7040 only", false);
        var result = Task.Run(() => _events?.FollowAsync(pipe.Writer, ct)
            ?? Stream(Host.JournalCommand(Scope, Unit, sudo), sudo, pipe.Writer, ct,
                warnPartial: !limited && Scope == ServiceScope.System));
        _timer = Host.App.AddTimeout(TimeSpan.FromMilliseconds(75), () =>
        {
            if (_reader != source) return false;
            if (pipe.Reader.TryRead(out string? first))
            {
                var batch = new List<string> { first };
                while (batch.Count < 256 && pipe.Reader.TryRead(out var next)) batch.Add(next);
                _viewer.AppendBatch(batch);
                return true;
            }
            if (!result.IsCompleted) return true;
            _timer = null;
            _reader = null;
            source.Dispose();
            var failure = result.IsCompletedSuccessfully ? result.Result :
                new ServiceResult(Outcome.Error, result.Exception?.GetBaseException().Message ?? "Reader cancelled.");
            _viewer.Status(failure.Message, true);
            if (_events != null || Host.Active != this) return false;
            if (!sudo && Scope == ServiceScope.System && failure.Outcome == Outcome.Denied)
                OfferElevation($"Read the system journal for {Unit}", yes =>
                {
                    if (yes) Start(true);
                    else if (failure.Message.Contains("not seeing messages", StringComparison.OrdinalIgnoreCase))
                    {
                        Start(false, limited: true);
                        _viewer.Status("Showing only entries accessible to your account.", false);
                    }
                });
            else if (sudo && !authenticated && failure.Outcome == Outcome.PasswordRequired)
            {
                // Authenticate separately. The continuing reader must never own the terminal.
                if (AuthenticateReader()) Start(true, authenticated: true);
            }
            return false;
        });
    }

    private bool AuthenticateReader()
    {
        var validate = new ProcessStartInfo("/usr/bin/sudo") { UseShellExecute = false };
        validate.ArgumentList.Add("-v");
        if (Prompt(validate) == 0) return true;
        _viewer.Status("Authentication cancelled or unavailable.", true);
        return false;
    }

    private void Older(string cursor, bool authenticated = false)
    {
        if (_history != null || Disposed) return;
        if (_sudo && Host.Sudo == SudoMode.Off)
        {
            _viewer.Status("Sudo is off. Loading older entries would start another reader.", true);
            return;
        }
        bool sudo = _sudo;
        var source = _history = new CancellationTokenSource();
        var ct = source.Token;
        _viewer.Status("Reading older entries…", false);
        _ = Task.Run(async () =>
        {
            var lines = new List<string>();
            ServiceResult result;
            try
            {
                if (_events != null)
                {
                    lines.AddRange(await _events.OlderAsync(cursor, ct));
                    result = new(Outcome.Success, "");
                }
                else
                {
                    var start = LinuxCommands.History(Scope, Unit, sudo, cursor);
                    using var process = Process.Start(start) ?? throw new IOException("Could not start journalctl.");
                    using var registration = ct.Register(() => Terminate(process));
                    var error = process.StandardError.ReadToEndAsync(ct);
                    while (await process.StandardOutput.ReadLineAsync(ct) is { } line) lines.Add(line);
                    await process.WaitForExitAsync(ct);
                    result = LinuxCommands.Failure(process.ExitCode, await error, sudo);
                    lines.Reverse();
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { result = new(Outcome.Error, ex.Message); }
            if (ct.IsCancellationRequested) return;
            Host.App.Invoke(() =>
            {
                if (_history != source) return;
                _history = null;
                source.Dispose();
                if (result.Outcome == Outcome.Success)
                {
                    // --cursor includes the anchor. The viewer deduplicates by journal cursor.
                    _viewer.PrependBatch(lines);
                }
                else if (sudo && !authenticated && result.Outcome == Outcome.PasswordRequired && Host.Active == this)
                {
                    if (AuthenticateReader()) Older(cursor, authenticated: true);
                }
                else _viewer.Status(result.Message, true);
            });
        });
    }

    // Cancel synchronously, even when the UI loop is already shutting down. The pipe
    // hangup also signals a following journalctl running under a different uid.
    private static void Terminate(Process process)
    {
        try { if (!process.HasExited) process.Kill(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    internal static async Task<ServiceResult> Stream(ProcessStartInfo start, bool sudo, ChannelWriter<string> output, CancellationToken ct, bool warnPartial = true)
    {
        ct.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new IOException("Could not start journalctl.");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = stop.Token;
        using var registration = token.Register(() => Terminate(process));
        async Task Read()
        {
            while (await process.StandardOutput.ReadLineAsync(token) is { } line)
                await output.WriteAsync(line, token);
        }

        async Task<ServiceResult> Errors()
        {
            string message = "";
            while (await process.StandardError.ReadLineAsync(token) is { } line)
            {
                // journalctl can follow an incomplete journal indefinitely while warning on stderr.
                if (!sudo && ((warnPartial && line.Contains("not seeing messages", StringComparison.OrdinalIgnoreCase))
                    || line.Contains("insufficient permissions", StringComparison.OrdinalIgnoreCase)))
                    return new(Outcome.Denied, line);
                if (message.Length < 4096) message += line + "\n";
            }
            await process.WaitForExitAsync(token);
            return process.ExitCode == 0 ? new(Outcome.Error, "Journal reader ended.") :
                LinuxCommands.Failure(process.ExitCode, message, sudo);
        }

        var read = Read();
        var errors = Errors();
        try
        {
            if (await Task.WhenAny(read, errors) == read) await read;
            var result = await errors;
            if (process.HasExited) await read;
            ct.ThrowIfCancellationRequested();
            return result;
        }
        finally
        {
            stop.Cancel();
            // Closing stdout also ends journalctl --follow if sudo owns the child.
            process.StandardOutput.Dispose();
        }
    }

    private void Stop()
    {
        if (_timer != null) Host.App.RemoveTimeout(_timer);
        _timer = null;
        _history?.Cancel();
        _history?.Dispose();
        _history = null;
        _reader?.Cancel();
        _reader?.Dispose();
        _reader = null;
    }

    protected override void DisposeView() => _viewer.Dispose();

    public override void Dispose()
    {
        Stop();
        base.Dispose();
    }
}
