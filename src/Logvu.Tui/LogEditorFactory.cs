using Cfgedit.Core;
using Cfgedit.Tui;
using Logvu.Core.Config;
using Logvu.Core.Store;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Logvu.Tui;

/// <summary>
/// Opens logvu configuration files as sessions of an editor host (termex). A file is a configuration when it is JSON and its <c>$schema</c>
/// names logvu's schema. The file is not recorded in logvu's own recent list: the host keeps its own.
/// </summary>
public sealed class LogEditorFactory : IEditorFactory
{
    private readonly TrustedFolders? _folders;
    private readonly Func<IApplication, TrustQuestion, bool>? _ask;
    private readonly Func<IApplication, string, HostedEditorOptions, HostedEditResult>? _editFile;

    /// <summary>Creates the factory with logvu's trusted folders in the user's profile.</summary>
    public LogEditorFactory()
        : this(LogvuHost.DefaultTrustedFolders(), ask: null, editFile: null)
    {
    }

    /// <param name="folders">The trusted folders, or null when there is no store location: then every script asks.</param>
    /// <param name="ask">Asks the trust question in the application. The dialog by default. Tests pass their own.</param>
    /// <param name="editFile">The hosted editor for F4, or null for <see cref="HostedEditor.Edit"/>. Tests pass their own.</param>
    internal LogEditorFactory(
        TrustedFolders? folders,
        Func<IApplication, TrustQuestion, bool>? ask,
        Func<IApplication, string, HostedEditorOptions, HostedEditResult>? editFile)
    {
        _folders = folders;
        _ask = ask;
        _editFile = editFile;
    }

    public string Id => "logvu";
    public string Name => "Logs (logvu)";

    public bool Matches(string path) => JsonSchemaReference.IsConfigFile(path, LogvuConfig.SchemaUri);

    /// <summary>
    /// Opens the config as a tab. It loads as the pickers load it, so the question about its script comes first, and a cancel returns null.
    /// A config that does not load throws <see cref="IOException"/> with its message. logvu cannot create a config, so with <paramref name="create"/>
    /// and no file, this throws too.
    /// </summary>
    public IEditorSession? Open(IEditorHost host, string path, bool create)
    {
        ArgumentNullException.ThrowIfNull(host);
        string full = Path.GetFullPath(path);
        if (create && !File.Exists(full))
        {
            throw new IOException($"{full} does not exist.");
        }

        EnvScriptTrust trust = LogvuHost.TrustFor(host.App, _folders, _ask);
        (LogvuConfig? config, string? error) = LogvuHost.TryLoad(host.App, full, trust);
        if (error is not null)
        {
            throw new IOException(error);
        }

        return config is null ? null : new LogEditorSession(host, config, trust, _editFile);
    }
}

/// <summary>
/// A logvu config shown in a tab of an editor host: the timeline, as a child of the session's view. The tab is hidden with its store
/// paused, so it reads nothing until it is shown again. F4 saves the config and reloads it, and the timeline is replaced in the same tab
/// with the reloaded config, carrying the active filter. Nothing is saved, so the session is never dirty or busy.
/// </summary>
internal sealed class LogEditorSession : IEditorSession
{
    private readonly IEditorHost _host;
    private readonly EnvScriptTrust _trust;
    private readonly Func<IApplication, string, HostedEditorOptions, HostedEditResult>? _editFile;
    private readonly string _path;
    private readonly View _view;
    private LogStore _store;
    private TimelineController _controller;
    private long _revision;
    private bool _disposed;

    internal LogEditorSession(
        IEditorHost host,
        LogvuConfig config,
        EnvScriptTrust trust,
        Func<IApplication, string, HostedEditorOptions, HostedEditResult>? editFile)
    {
        _host = host;
        _trust = trust;
        _editFile = editFile;
        _path = config.ConfigPath;
        _view = new View { Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
        _store = new LogStore(config);
        _controller = Create(config, carried: null);
        _view.Add(_controller.Window);
        _controller.Start();
    }

    /// <summary>The store of the config the tab shows now: the successor after a reload. For the tests of the factory.</summary>
    internal LogStore Store => _store;

    /// <summary>The controller of the config the tab shows now. For the tests of the factory.</summary>
    internal TimelineController Timeline => _controller;

    public View View => _view;
    public string Path => _path;
    public bool IsDirty => false;
    public bool IsBusy => false;
    public long Revision => _revision;
    public string? LossWarning => null;
    public event Action? Changed;
    public bool PrepareToLeave() => true;
    public void Activate() => _controller.Activate();
    public void Deactivate() => _controller.Deactivate();

    /// <summary>Nothing is saved: the config is read only, so the save completes at once with success.</summary>
    public void Save(Action<bool> completed)
    {
        ArgumentNullException.ThrowIfNull(completed);
        completed(true);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _controller.Dispose();
        _view.Remove(_controller.Window);
        _controller.Window.Dispose();
        StopInBackground(_store);
        _view.Dispose();
    }

    // The controller of the config over the session's store, which it starts when it is made.
    private TimelineController Create(LogvuConfig config, TimelineController.CarriedFilter? carried) =>
        new(
            _host.App,
            _store,
            new LogStoreDetailSource(_store),
            config,
            post: null,
            initialFilter: carried,
            editFile: _editFile,
            reload: path => LogvuHost.LoadConfig(_host.App, path, _trust),
            host: _host,
            done: Replace);

    // F4 saved the config and the window ended with its successor (see TimelineController.EndWindow). The successor takes the tab's place,
    // with the filter carried over, and is shown as the tab is. The old window is still handling the key that ended it, so it is disposed
    // after that key, as the detail view of a timeline is.
    private void Replace()
    {
        TimelineController old = _controller;
        LogStore oldStore = _store;
        Window oldWindow = old.Window;
        LogvuConfig next = old.SwitchTo!;
        TimelineController.CarriedFilter carried = old.SwitchFilter!.Value;

        old.Dispose();
        _view.Remove(oldWindow);
        _store = new LogStore(next);
        _controller = Create(next, carried);
        _view.Add(_controller.Window);
        _controller.Start();
        _controller.Activate();
        _host.App.Invoke(oldWindow.Dispose);
        StopInBackground(oldStore);

        _revision++;
        Changed?.Invoke();
    }

    // LogStore.DisposeAsync waits for the worker, which may be in the middle of a run, so the wait is not done on the UI thread. The store
    // stops in the background: its controller is disposed already, so no update reaches it. A failure of the stop is shown while the
    // application still runs.
    private void StopInBackground(LogStore store) =>
        _ = store.DisposeAsync().AsTask().ContinueWith(
            task => ShowStopFailure(task.Exception!.GetBaseException().Message),
            TaskContinuationOptions.OnlyOnFaulted);

    private void ShowStopFailure(string message)
    {
        try
        {
            _host.App.Invoke(() => MessageBox.ErrorQuery(_host.App, "Logs", $"The log store did not stop cleanly: {message}", "_OK"));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            // The application has stopped, so there is nobody to show the failure to.
        }
    }
}
