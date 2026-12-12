using Terminal.Gui.App;
using Terminal.Gui.ViewBase;

namespace Shared.Tui;

/// <summary>A document and its owned view. The host removes the view before disposing the session.</summary>
/// <remarks>All members and callbacks run on the UI thread. Changed reports document, dirty, busy and loss-warning changes;
/// Revision changes whenever the document changes, including undo and reload.</remarks>
public interface IEditorSession : IDisposable
{
    View View { get; }
    string Path { get; }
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
    /// <summary>Open a path, returning null on cancellation and throwing IOException for expected load errors.</summary>
    IEditorSession? Open(IEditorHost host, string path, bool create);
}

/// <summary>Optional document navigation for links and history.</summary>
public interface IEditorNavigation
{
    Action CapturePosition();
    void GoToFragment(string fragment);
}
