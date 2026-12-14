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

    /// <summary>Creates the factory with logvu's trusted folders in the user's profile.</summary>
    public LogEditorFactory()
        : this(LogvuHost.DefaultTrustedFolders(), ask: null)
    {
    }

    /// <param name="folders">The trusted folders, or null when there is no store location: then every script asks.</param>
    /// <param name="ask">Asks the trust question in the application. The dialog by default. Tests pass their own.</param>
    internal LogEditorFactory(TrustedFolders? folders, Func<IApplication, TrustQuestion, bool>? ask)
    {
        _folders = folders;
        _ask = ask;
    }

    public string Id => "logvu";
    public string Name => "Logs (logvu)";

    public bool Matches(string path) => JsonSchemaReference.IsConfigFile(path, LogvuConfig.SchemaUri);

    /// <summary>
    /// Opens the config as a tab. It loads as the timeline's reload does, so the question about its script comes first, and a cancel returns null.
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

        return config is null ? null : new LogEditorSession(host, config, trust);
    }
}

/// <summary>
/// A logvu config shown in a tab of an editor host: the timeline, as a child of the session's view. The tab is hidden with its store
/// paused, so it reads nothing until it is shown again. F4 opens the config's cfgedit editor in the same tab, in place of the timeline; the timeline
/// keeps reading meanwhile. When the editor saved the config, going back reloads it, and the timeline is replaced in the same tab with the reloaded
/// config, carrying the active filter. The timeline itself saves nothing, so the session is dirty or busy only while the editor is.
/// </summary>
internal sealed class LogEditorSession : IEditorSession
{
    private readonly IEditorHost _host;
    private readonly EnvScriptTrust _trust;
    private readonly string _path;
    private readonly View _view;
    private readonly TabConfigEditor _editor;
    private LogStore _store;
    private TimelineController _controller;
    private long _revision;
    private bool _disposed;

    internal LogEditorSession(IEditorHost host, LogvuConfig config, EnvScriptTrust trust)
    {
        _host = host;
        _trust = trust;
        _path = config.ConfigPath;
        _view = new View { Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
        _editor = new TabConfigEditor(host, _view);
        _editor.Changed += RaiseChanged;
        _store = new LogStore(config);
        _controller = Create(config, carried: null);
        _view.Add(_controller.Window);
        _controller.Start();
    }

    /// <summary>The store of the config the tab shows now: the successor after a reload. For the tests of the factory.</summary>
    internal LogStore Store => _store;

    /// <summary>The controller of the config the tab shows now. For the tests of the factory.</summary>
    internal TimelineController Timeline => _controller;

    /// <summary>The tab's editor. For the tests of the factory.</summary>
    internal TabConfigEditor Editor => _editor;

    public View View => _view;
    public string Path => _path;
    public string SavePath => _editor.Session?.Path ?? _path;
    public bool IsDirty => _editor.Session?.IsDirty ?? false;
    public bool IsBusy => _editor.Session?.IsBusy ?? false;
    public long Revision => _revision;
    public string? LossWarning => null;
    public event Action? Changed;
    public bool PrepareToLeave() => _editor.Session?.PrepareToLeave() ?? true;

    // The timeline is activated first and the editor last, so that the focus is in the editor, which is the one shown while it is open.
    public void Activate()
    {
        _controller.Activate();
        if (_editor.Session is { } editor)
        {
            editor.Activate();
            editor.View.SetFocus();
        }
    }

    public void Deactivate()
    {
        _controller.Deactivate();
        _editor.Session?.Deactivate();
    }

    /// <summary>Nothing is saved by the timeline: the config is read only, so the save completes at once with success. The editor's save is the editor's.</summary>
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

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _editor.Dispose();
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
            editFile: OpenEditor,
            reload: path => LogvuHost.LoadConfig(_host.App, path, _trust),
            host: _host,
            done: Replace);

    // F4 opens the editor over the timeline, in the tab. The timeline is not deactivated, so its store keeps reading while the editor is open.
    private void OpenEditor(string path, TabConfigEditorOptions options, Action<bool> closed) =>
        _editor.Open(path, options, _controller.Window, closed);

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
        RaiseChanged();
    }

    // One counter for the changes of the timeline and of the editor shown over it: it only grows, so the host sees every change.
    private void RaiseChanged()
    {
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
