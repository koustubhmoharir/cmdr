using Cfgedit.Core;
using Cfgedit.Core.Files;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.ViewBase;

namespace Cfgedit.Tui;

/// <summary>Opens configuration files in a shared editor host.</summary>
public sealed class ConfigEditorFactory(IReadOnlyList<IConfigCheck> checks) : IEditorFactory
{
    private CfgeditSettings? _settings;
    public string Id => "cfg";
    public string Name => "Configuration";
    public bool Matches(string path) => Formats.ForPath(path) is not null;

    public IEditorSession? Open(IEditorHost host, string path, FileCreation creation)
    {
        ArgumentNullException.ThrowIfNull(host);
        try
        {
            OpenedFile file;
            if (creation != FileCreation.None && !File.Exists(path))
            {
                NewFileChoice? choice = creation == FileCreation.Ask
                    ? CfgeditHost.AskNewFile(host.App, path, null)
                    : CfgeditHost.AskNewFileDetails(host.App, path, null);
                if (choice is null) return null;
                file = new OpenedFile(path, DocumentFile.CreateNew(path, choice.Format, choice.RootName));
            }
            else
            {
                file = CfgeditHost.Load(path, null);
            }

            SchemaCache? cache = SchemaSession.DefaultCache();
            var schema = new SchemaSession(new SchemaOptions(), _settings ??= CfgeditSettings.LoadDefault(), SchemaSession.DefaultSources(cache), checks);
            SchemaFetcher? fetcher = cache is null ? null : new SchemaFetcher();
            try
            {
                var window = new MainWindow(file, host, schema: schema, fetcher: fetcher, cache: cache);
                window.SharedSettings = () => _settings!;
                window.SettingsChanged = settings => _settings = settings;
                return new ConfigEditorSession(path, window, fetcher);
            }
            catch
            {
                fetcher?.Dispose();
                throw;
            }
        }
        catch (CfgeditException ex)
        {
            throw new IOException(CfgeditHost.Describe(ex), ex);
        }
    }
}

internal sealed class ConfigEditorSession : IEditorSession, IEditorViewState
{
    private readonly MainWindow _window;
    private readonly SchemaFetcher? _fetcher;
    public ConfigEditorSession(string path, MainWindow window, SchemaFetcher? fetcher)
    {
        Path = path;
        _window = window;
        _fetcher = fetcher;
        window.EditorSession = this;
        window.InitializeSessionState();
        window.SessionChanged += OnChanged;
    }
    public View View => _window;
    public string Path { get; }
    public bool IsDirty => _window.Controller.IsDirty;
    public bool IsBusy => _window.SessionBusy;
    public long Revision => _window.SessionRevision;
    public string? LossWarning => null;
    public event Action? Changed;
    private void OnChanged() => Changed?.Invoke();
    public bool PrepareToLeave() => _window.PrepareSession();
    public void Activate() => _window.ActivateSession();
    public void Deactivate() => _window.DeactivateSession();
    public string CaptureViewState() => _window.CaptureViewState();
    public void RestoreViewState(string state) => _window.RestoreViewState(state);
    public void Save(Action<bool> completed)
    {
        ArgumentNullException.ThrowIfNull(completed);

        // The save may end later (after a question of the window's tab is answered), so completed is called once, when it ends, or here when the
        // save throws.
        bool called = false;
        void Once(bool success)
        {
            if (called)
            {
                return;
            }

            called = true;
            completed(success);
        }

        try
        {
            _window.SaveSession(Once);
        }
        catch
        {
            Once(false);
            throw;
        }
    }
    public void Dispose()
    {
        _window.SessionChanged -= OnChanged;
        _window.Dispose();
        _fetcher?.Dispose();
    }
}
