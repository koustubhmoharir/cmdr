using Terminal.Gui.App;
using Terminal.Gui.ViewBase;

namespace Shared.Tui;

/// <summary>Optional: a host that offers the file path menu of the shown document, for a hosted editor's palette and context menu.</summary>
public interface IEditorHostFilePath
{
    /// <summary>The name of the command in an editor's palette and context menu.</summary>
    public const string CommandName = "Copy file path…";

    /// <summary>The palette's command, which runs the editor's way to the menu (nothing when it has none).</summary>
    public static PaletteCommand Command(Action? show) => new(CommandName, show ?? (() => { }));

    /// <summary>Shows the menu that copies a path of the shown document's file.</summary>
    void ShowFilePathMenu();
}

/// <summary>A document and its owned view. The host removes the view before disposing the session.</summary>
/// <remarks>All members and callbacks run on the UI thread. Changed reports document, dirty, busy and loss-warning changes;
/// Revision changes whenever the document changes, including undo and reload.</remarks>
public interface IEditorSession : IDisposable
{
    View View { get; }
    string Path { get; }
    /// <summary>The file that Save writes. It differs from <see cref="Path"/> while a tab edits another file of its document.</summary>
    string SavePath => Path;
    bool IsDirty { get; }
    bool IsBusy { get; }
    long Revision { get; }
    string? LossWarning { get; }
    event Action? Changed;
    /// <summary>Finish pending edits, or return false if they cannot be finished.</summary>
    bool PrepareToLeave();
    /// <summary>Resume the session and safely check for external disk changes.</summary>
    void Activate();
    void Deactivate();
    /// <summary>Save and invoke completed exactly once on the UI thread; true means the save succeeded.</summary>
    void Save(Action<bool> completed);
}

/// <summary>
/// Optional: a session that has running work which must end before it is closed. Unsaved changes are not part of it: the host
/// asks about them through <see cref="IEditorSession.IsDirty"/> and <see cref="IEditorSession.Save"/>.
/// </summary>
/// <remarks>The host asks all sessions first, then finishes all of them, or cancels all of them when one keeps its session open.</remarks>
public interface IEditorRunningWork
{
    /// <summary>Asks the user about the running work, with a dialog titled <paramref name="title"/>. Nothing is stopped yet. Returns false when the user keeps the session open; after true the host calls exactly one of <see cref="FinishClose"/> and <see cref="CancelClose"/>, or disposes the session.</summary>
    bool AskToClose(string title);

    /// <summary>Ends the running work, as the user chose. Returns false when the user stopped waiting; the session then stays open.</summary>
    bool FinishClose();

    /// <summary>Abandons the close, because another session kept the host open. Nothing was stopped.</summary>
    void CancelClose();
}

/// <summary>Workspace actions available to embedded editors.</summary>
public interface IEditorHost
{
    IApplication App { get; }
    void Browse();
    void Quit();
    void Close(IEditorSession session);
    void Navigate(string path, string? fragment);
    void History(bool forward);
}

/// <summary>Recognizes paths and opens editor sessions.</summary>
public interface IEditorFactory
{
    string Id { get; }
    string Name { get; }
    bool Matches(string path);
    /// <summary>
    /// Open a path, returning null on cancellation and throwing IOException for expected load errors. A missing file is handled as
    /// <paramref name="creation"/> says (see <see cref="FileCreation"/>).
    /// </summary>
    IEditorSession? Open(IEditorHost host, string path, FileCreation creation);
}

/// <summary>
/// Optional: workspace facts and actions for an editor that works on the workspace's files, such as the cleanup. The host passed to
/// <see cref="IEditorFactory.Open"/> implements it when it has the files.
/// </summary>
public interface IEditorHostFiles
{
    /// <summary>The paths of the documents open in the workspace, the caller's own included.</summary>
    IReadOnlyList<string> OpenFiles { get; }

    /// <summary>Shows the path in the browser the document goes to. A question about an open find applies, as for Reveal.</summary>
    void Reveal(string path);
}

/// <summary>Captures a position for workspace Back and Forward.</summary>
public interface IEditorHistory
{
    Action CapturePosition();
}

/// <summary>Optional document navigation for links and history.</summary>
public interface IEditorNavigation : IEditorHistory
{
    void GoToFragment(string fragment);
}

/// <summary>
/// Optional: a host that can close a document and open its file in another editor, for an editor whose file has stopped being one
/// of its kind.
/// </summary>
public interface IEditorHostReopen
{
    /// <summary>Closes the session, as <see cref="IEditorHost.Close"/> does, and opens its file in the editor with the id.</summary>
    void Reopen(IEditorSession session, string editorId);
}

/// <summary>
/// Optional: a factory that can say why it does not take a file that it would be expected to take. The host asks when it opens the
/// file in an editor that comes later.
/// </summary>
public interface IEditorFactoryRefusal
{
    /// <summary>A message for the user, or null when the file is none that the factory would be expected to take.</summary>
    string? Refusal(string path);
}
