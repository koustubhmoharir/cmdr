using System.Text;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.ViewBase;

namespace Mdedit.Tui;

/// <summary>
/// Opens the documents of one markup language in a workspace, in the document window. A subclass names the factory, the files it takes and the
/// language. The display choices of the run (the line numbers) are shared by all the tabs a factory opens.
/// </summary>
public abstract class DocumentEditorFactory : IEditorFactory
{
    private readonly DisplayOptions _display = new();

    private protected DocumentEditorFactory()
    {
    }

    public abstract string Id { get; }
    public abstract string Name { get; }
    public abstract bool Matches(string path);

    /// <summary>The language of the documents that the factory opens.</summary>
    private protected abstract DocumentLanguage Language { get; }

    public IEditorSession? Open(IEditorHost host, string path, FileCreation creation)
    {
        path = System.IO.Path.GetFullPath(path);
        OpenedFile file;
        try
        {
            if (creation != FileCreation.None && MdeditHost.Missing(path))
            {
                if (!Directory.Exists(System.IO.Path.GetDirectoryName(path)))
                {
                    throw new IOException("The parent directory does not exist.");
                }

                if (creation == FileCreation.Ask && !MdeditHost.AskNewFile(host.App, path)) return null;
                file = new OpenedFile(path, TextFile.CreateNew(path, SourceText.Create(string.Empty, new UTF8Encoding(false), hasBom: false)));
            }
            else file = MdeditHost.Load(path);
        }
        catch (TextFileException ex) { throw new IOException(MdeditHost.Describe(ex), ex); }
        return new DocumentEditorSession(host, file, _display, Language);
    }
}

internal sealed class DocumentEditorSession : IEditorSession, IEditorNavigation, ILineNavigation, IEditorViewState
{
    private readonly MainWindow _window;
    public DocumentEditorSession(IEditorHost host, OpenedFile file, DisplayOptions display, DocumentLanguage language)
    {
        Path = file.Path;
        _window = new MainWindow(file, host, display: display, language: language) { Session = this };
        _window.SessionChanged += OnChanged;
    }
    public View View => _window;
    public string Path { get; }
    public bool IsDirty => _window.Dirty;
    public bool IsBusy => false;
    public long Revision => _window.Revision;
    public string? LossWarning => null;
    public event Action? Changed;
    private void OnChanged() => Changed?.Invoke();
    public bool PrepareToLeave() => _window.PrepareSession();
    public void Activate() => _window.ActivateSession();
    public void Deactivate() => _window.DeactivateSession();
    public void GoToLine(int line, int column) => _window.GoToLine(line, column);
    public void GoToMatch(SearchQuery query, int line, int column) => _window.GoToMatch(query, line, column);
    public void Save(Action<bool> completed)
    {
        if (!_window.PrepareSession())
        {
            completed(false);
            return;
        }

        _window.SaveSession(completed);
    }
    public Action CapturePosition() => _window.CaptureSessionPosition();
    public string CaptureViewState() => _window.CaptureViewState();
    public void RestoreViewState(string state) => _window.RestoreViewState(state);
    public void GoToFragment(string fragment) => _window.NavigateFragment(fragment);
    public void Dispose() { _window.SessionChanged -= OnChanged; _window.Dispose(); }
}
