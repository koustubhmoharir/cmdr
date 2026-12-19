using Shared.Core;
using Shared.Tui;
using Termex.Lsp;

namespace Termex;

/// <summary>Workspace ownership and trust. All lists and editor state belong to the UI thread.</summary>
internal sealed partial class LanguageController(Workspace workspace, string? settingsPath) : IDisposable
{
    private sealed class Project(ServerProfile profile)
    {
        public readonly LanguageSession Server = new(profile);
        public readonly List<Action> Ready = [];
        public bool Starting = true;
        public bool KeepOnStart;
    }

    private readonly List<CodeDocument> _documents = [];
    private readonly List<Project> _projects = [];
    private readonly List<Task> _stopping = [];
    private volatile bool _disposed;
    internal Workspace Workspace => workspace;
    internal long Epoch { get; private set; }
    internal void Edited() => Epoch++;

    internal void Register(TextEditorSession editor)
    {
        if (!ServerProfile.Supports(editor.Path)) return;
        var doc = new CodeDocument(this, editor);
        editor.Code = doc;
        _documents.Add(doc);
        if (_projects.Count != 0) Attach(doc);
    }

    private static bool Same(ServerProfile a, ServerProfile b) =>
        PathComparison.Comparer.Equals(a.Root, b.Root) && a.CompatibleWith(b);

    private ServerProfile? Resolve(CodeDocument doc, bool report, Action? retry = null)
    {
        try
        {
            var profile = ServerProfile.Resolve(doc.Editor.Path, settingsPath, doc.RootOverride,
                _projects.Where(p => p.Starting || p.Server.Running).Select(p => p.Server.Profile));
            if (profile is null && report) { doc.Cancel(); doc.Message("Language server disabled in settings.", true); }
            return profile;
        }
        catch (MissingServerException missing)
        {
            if (report) OfferInstall(doc, missing.Plan, retry ?? doc.Start);
            return null;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException
            or System.Text.Json.JsonException or System.Xml.XmlException or NotSupportedException)
        {
            if (report) { doc.Cancel(); doc.Message(ex.Message, true); }
            return null;
        }
    }

    private void Attach(CodeDocument doc)
    {
        if (doc.Server != null || Resolve(doc, false) is not { } profile) return;
        var project = _projects.Find(p => !p.Starting && p.Server.Running && Same(p.Server.Profile, profile));
        if (project != null) doc.Connect(project.Server, profile.LanguageId);
    }

    internal void ClearFailedServer(CodeDocument doc)
    {
        if (doc.Server is { Running: false } server) Stop(server);
    }

    internal void Use(CodeDocument doc, Action ready)
    {
        if (doc.Server is { Running: true }) { ready(); return; }
        if (doc.Server is { } dead) Stop(dead);
        if (Resolve(doc, true, () => Use(doc, ready)) is not { } profile) return;
        var project = _projects.Find(p => Same(p.Server.Profile, profile));
        if (project != null)
        {
            if (project.Starting)
            {
                project.Ready.Add(ready);
                if (profile.AutoLoadsCSharpProjects) doc.Message("Loading C# projects…");
            }
            else if (project.Server.Running) { doc.Connect(project.Server, profile.LanguageId); ready(); }
            else { Stop(project.Server); Use(doc, ready); }
            return;
        }

        ConfirmStart(doc, profile, ready);
    }

    private void ConfirmStart(CodeDocument doc, ServerProfile profile, Action ready)
    {
        string question = $"{profile.Executable} {string.Join(' ', profile.Arguments)}\n{profile.Root}\n{profile.Warning}\n" +
            "Loading a project can run code. Trust this server and project for this session?";
        Confirm.Choose(workspace.App, doc.Editor.View, "Start language server", question, ["Trust and start", "Cancel"], choice =>
        {
            if (choice != 0 || !doc.Active) { doc.Cancel(); return; }
            if (_projects.Any(p => Same(p.Server.Profile, profile))) { Use(doc, ready); return; }
            doc.Message(profile.AutoLoadsCSharpProjects
                ? "Starting language server and loading C# projects…" : "Starting language server…");
            Launch(profile, doc, ready);
        });
    }

    private void Launch(ServerProfile profile, CodeDocument? origin, Action? ready = null)
    {
        var project = new Project(profile) { KeepOnStart = origin == null };
        project.Server.Disconnected += () => Post(RefreshCounts);
        _projects.Add(project);
        if (ready != null) project.Ready.Add(ready);
        _ = Start(project, origin);
    }

    private async Task Start(Project project, CodeDocument? origin)
    {
        Exception? failure = null;
        try { await Task.Run(project.Server.StartAsync).ConfigureAwait(false); }
        catch (Exception ex) { failure = ex; }
        Post(() =>
        {
            if (!_projects.Contains(project)) return;
            project.Starting = false;
            if (failure != null)
            {
                Stop(project.Server);
                if (origin != null && _documents.Contains(origin)) { origin.Cancel(); origin.Message(failure.Message, true); }
                else ((IBrowserHost)workspace).ShowInfo($"Language server failed: {failure.Message}");
                return;
            }
            foreach (var doc in _documents) Attach(doc);
            if (!project.KeepOnStart && _documents.All(d => d.Server != project.Server)) Stop(project.Server);
            else
            {
                RefreshCounts();
                foreach (var action in project.Ready) action();
                project.Ready.Clear();
            }
        });
    }

    internal void Post(Action action)
    {
        if (!_disposed) workspace.App.Invoke(() => { if (!_disposed) action(); });
    }

    internal void Flush(LanguageSession server)
    {
        foreach (var doc in _documents)
            if (doc.Server == server) doc.Flush();
    }

    internal string? Preview(CodeLocation location)
    {
        var document = _documents.FirstOrDefault(d => PathComparison.Comparer.Equals(d.Editor.Path, location.Path));
        if (document is null) return null;
        var buffer = document.Editor.Editor.Area.Document!;
        if (location.Start.Line >= buffer.LineCount) return "";
        var line = buffer.GetLineByNumber(location.Start.Line + 1);
        int offset = PreviewOffset(line.Length, location);
        return PreviewText(buffer.GetText(line.Offset + offset, Math.Min(line.Length - offset, PreviewLength)), offset);
    }

    internal void Manage(CodeDocument doc)
    {
        var server = doc.Server;
        if (server is null && Resolve(doc, true) is { } profile)
        {
            Confirm.Choose(workspace.App, doc.Editor.View, "Language server stopped",
                $"{profile.Executable}\n{profile.Root}\n{profile.Warning}", ["Start", "Close", "Change root"], choice =>
                {
                    if (choice == 0) doc.Start();
                    if (choice == 2) ChangeRoot(doc, profile.Root);
                });
        }
        else if (server != null)
        {
            var p = server.Profile;
            string state = server.Running ? string.Join(", ", Enum.GetValues<Feature>().Where(server.Supports)) : "Disconnected";
            string details = server.Error;
            Confirm.Choose(workspace.App, doc.Editor.View, "Language server",
                $"{p.Executable} {string.Join(' ', p.Arguments)}\n{p.Root}\n{state}\n{details[..Math.Min(300, details.Length)]}",
                ["Close", "Restart", "Stop", "Change root"], choice =>
                {
                    if (choice == 3) ChangeRoot(doc, p.Root);
                    else if (choice is 1 or 2)
                    {
                        Stop(server);
                        if (choice == 1 && p.Family != "csharp") doc.Start();
                        else if (choice == 1)
                        {
                            ConfirmStart(doc, p, () => { if (doc.Active) doc.Message("Language server connected."); });
                        }
                    }
                });
        }
    }

    private void ChangeRoot(CodeDocument doc, string root) =>
        TextInputDialog.Ask(workspace.App, doc.Editor.View, "Project directory", root, path =>
        {
            if (path is null) return;
            if (!Path.IsPathFullyQualified(path) || !Directory.Exists(path)) { doc.Message("Enter an existing absolute path.", true); return; }
            var previous = doc.Server;
            doc.Disconnect();
            if (previous != null && _documents.All(d => d.Server != previous)) Stop(previous);
            doc.RootOverride = path;
            doc.Start();
        });

    private void Stop(LanguageSession server)
    {
        if (_projects.RemoveAll(p => p.Server == server) == 0) return;
        foreach (var doc in _documents.Where(d => d.Server == server)) doc.Disconnect();
        RefreshCounts();
        _stopping.RemoveAll(t => t.IsCompleted);
        _stopping.Add(Task.Run(async () => await server.DisposeAsync()));
    }

    internal void Remove(CodeDocument doc)
    {
        if (doc.Server != null) doc.Disconnect();
        _documents.Remove(doc);
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var install in _installing.Values) install.Cancel();
        foreach (var project in _projects.ToArray()) Stop(project.Server);
        Task.WhenAll(_stopping).GetAwaiter().GetResult();
    }
}
