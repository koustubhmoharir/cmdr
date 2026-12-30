using Cfgedit.Core;
using Cfgedit.Tui;
using Cmdr.Core.Config;
using Cmdr.Core.Session;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Session = Cmdr.Core.Session.Session;

namespace Cmdr.Tui;

/// <summary>
/// Opens cmdr configuration files as sessions of an editor host (termex). A file is a configuration when it is JSON and its <c>$schema</c>
/// names cmdr's schema. The file is not recorded in cmdr's own recent list: the host keeps its own.
/// </summary>
public sealed class CommandEditorFactory : IEditorFactory
{
    public string Id => "cmdr";
    public string Name => "Commands (cmdr)";

    public bool Matches(string path) => JsonSchemaReference.IsConfigFile(path, CmdrConfig.SchemaUri);

    /// <summary>
    /// Opens the file in run mode. With a <paramref name="creation"/> other than <see cref="FileCreation.None"/> and no file, creates it in edit
    /// mode, after asking whether to create it when it is <see cref="FileCreation.Ask"/>; No returns null. A file that does not load throws
    /// <see cref="IOException"/> with its message.
    /// </summary>
    public IEditorSession? Open(IEditorHost host, string path, FileCreation creation)
    {
        ArgumentNullException.ThrowIfNull(host);
        string full = System.IO.Path.GetFullPath(path);
        SessionMode mode = SessionMode.Run;
        if (creation != FileCreation.None && !File.Exists(full))
        {
            if (creation == FileCreation.Ask && !TuiHost.AskCreate(host.App, full))
            {
                return null;
            }

            mode = SessionMode.Edit;
        }

        try
        {
            return new CommandEditorSession(host, Session.Load(full, mode));
        }
        catch (ConfigException ex)
        {
            throw new IOException(ex.Message, ex);
        }
    }
}

/// <summary>
/// A cmdr configuration shown in a tab of an editor host: cmdr's main window, as a child of the session's view. A save that loads a successor
/// (F4 in the window) replaces the window in the same tab. Running commands do not block the other tabs, so the session is never busy.
/// F4 opens the file's cfgedit editor in the same tab, in place of the window (see <see cref="TabConfigEditor"/>): while it is open, the session
/// is the editor's, and the window is deactivated.
/// </summary>
internal sealed class CommandEditorSession : IEditorSession, IEditorRunningWork, IEditorViewState
{
    private readonly IEditorHost _host;
    private readonly View _view;
    private readonly TabConfigEditor _editor;
    private Session _session;
    private MainController _controller;
    private long _revision;
    private bool _saving;

    internal CommandEditorSession(IEditorHost host, Session session)
    {
        _host = host;
        _session = session;
        _view = new View { Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
        _editor = new TabConfigEditor(host, _view);
        _editor.Changed += () => Changed?.Invoke();
        _controller = CreateController(session);
        _view.Add(_controller.Window);
        _controller.Start();
        session.StructureChanged += OnStructureChanged;
    }

    /// <summary>The configuration the tab shows now: the successor after a reload. For the tests of the host.</summary>
    internal Session Model => _session;

    /// <summary>The controller of the window the tab shows now. For the tests of the host.</summary>
    internal MainController Controller => _controller;

    /// <summary>The tab's editor. For the tests of the host.</summary>
    internal TabConfigEditor Editor => _editor;

    public View View => _view;
    public string Path => _session.ConfigPath;
    public string SavePath => _editor.Session?.Path ?? Path;
    public bool IsDirty => _editor.Session?.IsDirty ?? _session.IsDirty;
    public bool IsBusy => _editor.Session?.IsBusy ?? false;
    public long Revision => _revision + _editor.Revision;
    public string? LossWarning => null;
    public event Action? Changed;
    public bool PrepareToLeave() => _editor.Session?.PrepareToLeave() ?? true;

    // While the editor is shown, the tab's activation is the editor's, and the window stays deactivated until the editor has gone.
    public string CaptureViewState() => System.Text.Json.JsonSerializer.Serialize(_controller.CaptureVisualState());

    public void RestoreViewState(string state)
    {
        try
        {
            var saved = System.Text.Json.JsonSerializer.Deserialize<MainController.VisualState>(state);
            if (saved is not null) _controller.RestoreVisualState(saved);
        }
        catch (System.Text.Json.JsonException) { }
        catch (ArgumentException) { }
    }

    public void Activate()
    {
        if (_editor.Session is { } editor)
        {
            editor.Activate();
            editor.View.SetFocus();
            return;
        }

        _controller.Activate();
        if (_editor.Session is null) _controller.RestoreVisualFocus();
    }

    public void Deactivate()
    {
        if (_editor.Session is { } editor)
        {
            editor.Deactivate();
            return;
        }

        _controller.Deactivate();
    }

    public void Save(Action<bool> completed)
    {
        ArgumentNullException.ThrowIfNull(completed);
        if (_editor.Session is { } editor)
        {
            editor.Save(completed);
            return;
        }

        bool saved = false;
        _saving = true;
        try
        {
            saved = _controller.Save();
        }
        finally
        {
            _saving = false;
            completed(saved);
        }
    }

    public bool AskToClose(string title) => _controller.AskToClose(title);
    public bool FinishClose() => _controller.FinishClose();
    public void CancelClose() => _controller.CancelClose();

    public void Dispose()
    {
        _editor.Dispose();
        _session.StructureChanged -= OnStructureChanged;
        _controller.Dispose();
        _view.Remove(_controller.Window);
        _controller.Window.Dispose();
        _session.Dispose();
        _view.Dispose();
    }

    private MainController CreateController(Session session)
    {
        var controller = new MainController(_host.App, session, _host, OpenEditor, done: Replace);
        controller.Build();
        return controller;
    }

    // F4 opens the editor in the tab, in place of the window, which is deactivated meanwhile. When the editor has gone, the window is activated, and
    // the controller's callback gets the save. The window is deactivated after the editor is open, so a file that does not load leaves it running.
    private void OpenEditor(string path, TabConfigEditorOptions options, Action<bool> closed)
    {
        MainController controller = _controller;
        _editor.Open(path, options, controller.Window, saved =>
        {
            controller.Activate();
            closed(saved);
        });
        controller.Deactivate();
    }

    // The window is done with a successor (see MainController.FinishEdit): the successor takes its place in the tab, with the focused row
    // selected again. The old window is still handling the key that stopped it, so it and its session are disposed after that key (as
    // logvu's detail view is).
    private void Replace()
    {
        Session next = _controller.Successor!;
        MainController.RowPath? selection = _controller.SuccessorSelection;
        MainController old = _controller;
        Window oldWindow = old.Window;
        Session oldSession = _session;

        oldSession.StructureChanged -= OnStructureChanged;
        MainController controller = CreateController(next);
        if (selection is not null)
        {
            controller.SelectPath(selection);
        }

        _view.Remove(oldWindow);
        _view.Add(controller.Window);
        old.Dispose();
        _controller = controller;
        _session = next;
        next.StructureChanged += OnStructureChanged;
        _host.App.Invoke(() =>
        {
            oldWindow.Dispose();
            oldSession.Dispose();
        });

        controller.Start();
        controller.Activate();
        RaiseChanged();
    }

    // A change of the configuration: an edit, a save or a reload. Edits and saves also change the dirty flag, which the host reads with it. The host's
    // save changes that flag alone, so it is not counted: a host that saves on closing would take it for a later edit.
    private void OnStructureChanged()
    {
        if (_saving) Changed?.Invoke();
        else RaiseChanged();
    }

    // Counts the changes of the window. Those of the editor shown in its place are counted by the editor.
    private void RaiseChanged()
    {
        _revision++;
        Changed?.Invoke();
    }
}
