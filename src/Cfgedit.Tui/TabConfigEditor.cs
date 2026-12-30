using Cfgedit.Core.Schema;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;

namespace Cfgedit.Tui;

/// <summary>
/// Shows the cfgedit window for one file in a tab of an editor host (termex). The window fills the tab's container, in place of the host's view
/// that is hidden meanwhile; the tab row and the other tabs stay usable. F4 with no field open goes back to the tab, after the unsaved changes
/// are asked about. The host's tab (cmdr's or logvu's) owns one, and reports the editor's session and its changes.
/// </summary>
/// <remarks>
/// The window is given a host that forwards everything to the tab's host, except the close of the embedded session: cfgedit asks for it when the
/// file was deleted on disk and the user chose Close, and then the editor closes without questions and the tab stays.
/// </remarks>
public sealed class TabConfigEditor : IDisposable
{
    private readonly IEditorHost _host;
    private readonly View _container;
    private ConfigEditorSession? _editor;
    private View? _covered;
    private Action<bool>? _closed;

    /// <param name="host">The host the tab is in: the window's Quit, Browse and Close go to it.</param>
    /// <param name="container">The tab's view. The window is added to it while the editor is open.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public TabConfigEditor(IEditorHost host, View container)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(container);
        _host = host;
        _container = container;
    }

    /// <summary>The session of the editor that is shown, or null when none is open.</summary>
    public IEditorSession? Session => _editor;

    /// <summary>Raised when the shown session changes, and when the editor opens and closes.</summary>
    public event Action? Changed;

    /// <summary>
    /// Changes when a document in the editor changes, and when the editor opens and closes. It only grows. A change of the dirty state alone, as after
    /// a save, leaves it, so a host that saves on closing does not take the save for a later edit (see <see cref="IEditorSession.Revision"/>).
    /// </summary>
    public long Revision { get; private set; }

    // The revision of the shown session when it last raised its change.
    private long _sessionRevision;

    /// <summary>
    /// Loads the file, and shows the editor in place of <paramref name="covered"/>, which stays in the container and is hidden. The editor gets the
    /// focus. Nothing is shown when the file cannot be loaded.
    /// </summary>
    /// <param name="path">The file to edit. The host checks that it exists before calling.</param>
    /// <param name="options">The host's name, schema, checks, and the back place and file label of the window.</param>
    /// <param name="covered">The host's view that the editor replaces while it is open.</param>
    /// <param name="closed">
    /// Called once, after the editor has gone, with whether any save succeeded while it was open. Not called when the editor is disposed.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// The path is empty, the host name is empty, the schema is not an absolute URI, or the back place or the file label is empty.
    /// </exception>
    /// <exception cref="InvalidOperationException">An editor is already open in the tab.</exception>
    /// <exception cref="CfgeditException">
    /// The file cannot be read (missing, a folder, unreadable), or its format cannot be found. Nothing is shown, and <paramref name="covered"/>
    /// stays as it was.
    /// </exception>
    public void Open(string path, TabConfigEditorOptions options, View covered, Action<bool> closed)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(covered);
        ArgumentNullException.ThrowIfNull(closed);
        if (_editor is not null)
        {
            throw new InvalidOperationException("an editor is already open in this tab");
        }

        if (string.IsNullOrWhiteSpace(options.BackTo))
        {
            throw new ArgumentException("the back place is empty", nameof(options));
        }

        if (string.IsNullOrWhiteSpace(options.FileLabel))
        {
            throw new ArgumentException("the file label is empty", nameof(options));
        }

        // Nothing is shown before the file is loaded, so a load that fails leaves the tab as it was.
        (OpenedFile file, SchemaSession schema) = HostedSetup.Prepare(path, options.HostName, options.Schema, options.Checks);
        var host = new EmbeddedHost(this, _host);
        var window = new MainWindow(
            file,
            host,
            schema: schema,
            backTo: options.BackTo,
            fileLabel: options.FileLabel,
            browseName: options.BrowseName,
            browseHint: options.BrowseHint);
        var session = new ConfigEditorSession(path, window, fetcher: null);
        window.BackRequested += Leave;
        session.Changed += OnSessionChanged;
        window.X = 0;
        window.Y = 0;
        window.Width = Dim.Fill();
        window.Height = Dim.Fill();
        _container.Add(window);
        covered.Visible = false;
        _editor = session;
        _covered = covered;
        _closed = closed;
        _sessionRevision = session.Revision;
        session.Activate();
        window.SetFocus();
        Revision++;
        Changed?.Invoke();
    }

    /// <summary>
    /// The way back to the tab: the unsaved changes are asked about first, with Save, Discard and Cancel. Cancel, and a save that fails, keep the
    /// editor open. Nothing is done when no editor is open.
    /// </summary>
    public void Leave()
    {
        ConfigEditorSession? editor = _editor;
        if (editor is null || !editor.PrepareToLeave())
        {
            return;
        }

        if (!editor.IsDirty)
        {
            Close();
            return;
        }

        // The question is in the editor's own tab (it is asked from the editor's content), so the way back waits for the answer. The editor must
        // still be the open one when the answer comes.
        Confirm.Choose(_host.App, editor.View, "Config", Confirm.FileQuestion(editor.Path, "Save changes?", "Discard removes your unsaved edits."), ["Save", "Discard", "Cancel"], choice =>
        {
            if (choice is null or 2 || !ReferenceEquals(_editor, editor))
            {
                return;
            }

            if (choice == 1)
            {
                Close();
                return;
            }

            // A save that fails keeps the editor open, as Cancel does.
            editor.Save(saved =>
            {
                if (saved && ReferenceEquals(_editor, editor))
                {
                    Close();
                }
            });
        });
    }

    /// <summary>Disposes the editor if one is open. Its <c>closed</c> callback is not called.</summary>
    public void Dispose()
    {
        ConfigEditorSession? editor = _editor;
        if (editor is null)
        {
            return;
        }

        _editor = null;
        _covered = null;
        _closed = null;
        _container.Remove(editor.View);
        editor.Dispose();
    }

    // Closes the editor: the tab's view comes back and gets the focus, and the editor is disposed after the key that closed it, as the key is still
    // being handled by the editor's window.
    private void Close()
    {
        ConfigEditorSession editor = _editor!;
        View covered = _covered!;
        Action<bool> closed = _closed!;
        var window = (MainWindow)editor.View;
        bool saved = window.Saved;
        window.BackRequested -= Leave;
        editor.Changed -= OnSessionChanged;
        _editor = null;
        _covered = null;
        _closed = null;
        editor.Deactivate();
        _container.Remove(window);
        covered.Visible = true;
        covered.SetFocus();
        _host.App.Invoke(editor.Dispose);
        Revision++;
        Changed?.Invoke();
        closed(saved);
    }

    private void OnSessionChanged()
    {
        if (_editor is { } editor && editor.Revision != _sessionRevision)
        {
            _sessionRevision = editor.Revision;
            Revision++;
        }

        Changed?.Invoke();
    }

    // The host the window is given: everything goes to the tab's host, except the close of the embedded session, which closes the editor.
    private sealed class EmbeddedHost(TabConfigEditor owner, IEditorHost host) : IEditorHost, IEditorHostFilePath
    {
        public IApplication App => host.App;

        public void Browse() => host.Browse();

        public void Quit() => host.Quit();

        public void Close(IEditorSession session)
        {
            if (ReferenceEquals(session, owner._editor))
            {
                owner.Close();
            }
            else
            {
                host.Close(session);
            }
        }

        public void Navigate(string path, string? fragment) => host.Navigate(path, fragment);

        public void History(bool forward) => host.History(forward);

        public void ShowFilePathMenu() => (host as IEditorHostFilePath)?.ShowFilePathMenu();
    }
}
