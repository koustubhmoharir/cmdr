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
    private readonly Func<IApplication, string, HostedEditorOptions, HostedEditResult>? _editFile;

    public CommandEditorFactory()
        : this(editFile: null)
    {
    }

    /// <param name="editFile">The hosted editor for F4, or null for <see cref="HostedEditor.Edit"/>. Tests pass their own.</param>
    internal CommandEditorFactory(Func<IApplication, string, HostedEditorOptions, HostedEditResult>? editFile)
    {
        _editFile = editFile;
    }

    public string Id => "cmdr";
    public string Name => "Commands (cmdr)";

    public bool Matches(string path) => JsonSchemaReference.IsConfigFile(path, CmdrConfig.SchemaUri);

    /// <summary>
    /// Opens the file in run mode. With <paramref name="create"/> and no file, asks whether to create it, and then opens it in edit mode; No
    /// returns null. A file that does not load throws <see cref="IOException"/> with its message.
    /// </summary>
    public IEditorSession? Open(IEditorHost host, string path, bool create)
    {
        ArgumentNullException.ThrowIfNull(host);
        string full = System.IO.Path.GetFullPath(path);
        SessionMode mode = SessionMode.Run;
        if (create && !File.Exists(full))
        {
            if (!TuiHost.AskCreate(host.App, full))
            {
                return null;
            }

            mode = SessionMode.Edit;
        }

        try
        {
            return new CommandEditorSession(host, Session.Load(full, mode), _editFile);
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
/// </summary>
internal sealed class CommandEditorSession : IEditorSession, IEditorRunningWork
{
    private readonly IEditorHost _host;
    private readonly Func<IApplication, string, HostedEditorOptions, HostedEditResult>? _editFile;
    private readonly View _view;
    private Session _session;
    private MainController _controller;
    private long _revision;

    internal CommandEditorSession(
        IEditorHost host,
        Session session,
        Func<IApplication, string, HostedEditorOptions, HostedEditResult>? editFile)
    {
        _host = host;
        _editFile = editFile;
        _session = session;
        _view = new View { Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
        _controller = CreateController(session);
        _view.Add(_controller.Window);
        _controller.Start();
        session.StructureChanged += OnStructureChanged;
    }

    /// <summary>The configuration the tab shows now: the successor after a reload. For the tests of the host.</summary>
    internal Session Model => _session;

    public View View => _view;
    public string Path => _session.ConfigPath;
    public bool IsDirty => _session.IsDirty;
    public bool IsBusy => false;
    public long Revision => _revision;
    public string? LossWarning => null;
    public event Action? Changed;
    public bool PrepareToLeave() => true;
    public void Activate() => _controller.Activate();
    public void Deactivate() => _controller.Deactivate();

    /// <summary>
    /// Saves the configuration when it has changes. Without any the file is left as it is: a save writes it anew, which loses the comments and
    /// the layout of a file written by hand, and Ctrl+S is a habit in a host whose other tabs are editors.
    /// </summary>
    public void Save(Action<bool> completed)
    {
        ArgumentNullException.ThrowIfNull(completed);
        if (!IsDirty && File.Exists(Path))
        {
            completed(true);
            return;
        }

        bool saved = false;
        try
        {
            saved = _controller.Save();
        }
        finally
        {
            completed(saved);
        }
    }

    public bool AskToClose(string title) => _controller.AskToClose(title);
    public bool FinishClose() => _controller.FinishClose();
    public void CancelClose() => _controller.CancelClose();

    public void Dispose()
    {
        _session.StructureChanged -= OnStructureChanged;
        _controller.Dispose();
        _view.Remove(_controller.Window);
        _controller.Window.Dispose();
        _session.Dispose();
        _view.Dispose();
    }

    private MainController CreateController(Session session)
    {
        var controller = new MainController(
            _host.App,
            session,
            _editFile,
            dialogs: null,
            pickConfig: null,
            host: _host,
            done: Replace);
        controller.Build();
        return controller;
    }

    // The window is done with a successor (see MainController.EditInCfgedit): the successor takes its place in the tab, with the focused row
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

    // A change of the configuration: an edit, a save or a reload. Edits and saves also change the dirty flag, which the host reads with it.
    private void OnStructureChanged() => RaiseChanged();

    private void RaiseChanged()
    {
        _revision++;
        Changed?.Invoke();
    }
}
