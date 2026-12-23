using Csvedit.Core.Document;
using Shared.Tui;
using Terminal.Gui.ViewBase;

namespace Csvedit.Tui;

/// <summary>Opens CSV documents as live workspace sessions.</summary>
public sealed class CsvEditorFactory : IEditorFactory
{
    private readonly LayoutMemory _layouts;

    public CsvEditorFactory()
    {
        string? path = LayoutStore.DefaultStorePath();
        _layouts = new LayoutMemory(path is null ? null : LayoutStore.Load(path));
    }

    public string Id => "csv";
    public string Name => "CSV";
    public bool Matches(string path) => new[] { ".csv", ".tsv", ".tab" }.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public IEditorSession? Open(IEditorHost host, string path, FileCreation creation)
    {
        ArgumentNullException.ThrowIfNull(host);
        string full = System.IO.Path.GetFullPath(path);
        OpenedCsv file;
        if (creation != FileCreation.None)
        {
            if (!Directory.Exists(System.IO.Path.GetDirectoryName(full))) throw new IOException($"{full}: directory does not exist");
            if (creation == FileCreation.Ask && !CsveditHost.AskNewFile(host.App, full)) return null;
            file = CsveditHost.NewFile(full);
        }
        else
        {
            var loaded = CsveditHost.TryLoad(full);
            if (loaded.Value is null) throw new IOException(loaded.Error);
            file = loaded.Value;
        }
        var opening = CsveditHost.ResolveOpening(host.App, file, _layouts, throwOnError: true);
        if (opening is null) return null;
        try
        {
            var window = new MainWindow(file, host, opening.Layout, opening.FrozenColumns, _layouts, action => host.App.Invoke(action));
            return new CsvEditorSession(window, full);
        }
        catch (UnauthorizedAccessException ex) { throw new IOException(ex.Message, ex); }
    }
}

internal sealed class CsvEditorSession : IEditorSession, IEditorViewState
{
    private readonly MainWindow _window;
    internal CsvEditorSession(MainWindow window, string path)
    {
        _window = window;
        Path = path;
        window.Session = this;
        window.SessionChanged += OnChanged;
    }
    public View View => _window;
    public string Path { get; }
    public bool IsDirty => _window.Document.IsDirty;
    public bool IsBusy => _window.SessionBusy;
    public long Revision => _window.SessionRevision;
    public string? LossWarning => _window.SessionLossWarning;
    public event Action? Changed;
    private void OnChanged() => Changed?.Invoke();
    public bool PrepareToLeave() => _window.PrepareSessionLeave();
    public void Activate() => _window.ActivateSession();
    public void Deactivate() => _window.DeactivateSession();
    public void Save(Action<bool> completed) => _window.SaveSession(completed);
    public string CaptureViewState() => _window.CaptureViewState();
    public void RestoreViewState(string state) => _window.RestoreViewState(state);
    public void Dispose() { _window.SessionChanged -= OnChanged; _window.Dispose(); }
}
