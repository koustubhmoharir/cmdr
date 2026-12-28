using Shared.Core;
using Shared.Tui;
using Termex.Lsp;

namespace Termex;

/// <summary>Workspace ownership and trust. All lists and editor state belong to the UI thread.</summary>
internal sealed partial class LanguageController(Workspace workspace, string? settingsPath, TrustedFolders? trusted) : IDisposable
{
    private sealed class Project(ServerProfile profile)
    {
        public readonly LanguageSession Server = new(profile, UserFor(profile.Root));
        public readonly List<Action> Ready = [];
        public bool Starting = true;
        public bool KeepOnStart;
    }

    private readonly List<CodeDocument> _documents = [];
    private readonly List<Project> _projects = [];
    // The solution choice lasts for this workspace. Folder trust is shared with Logvu across launches.
    private readonly Dictionary<string, string> _solutions = new(PathComparison.Comparer);
    private readonly List<Task> _stopping = [];
    private readonly string? _toolsFolder = ToolsFolder(settingsPath, FolderUser.BySudo()?.Home);
    private volatile bool _disposed;
    internal Workspace Workspace => workspace;

    // Run by sudo, a server still runs as the user, so that its caches and build output are not left to root. Null when termex is not root, or
    // everything here is root's own.
    internal static ServerUser? UserFor(string root) =>
        FolderUser.ForWorkIn(root) is { } user ? new ServerUser(user.Name, user.Home) : null;

    // Where sudo makes root's home folder the home, the installed servers beside the settings would be out of the user's reach, so the user's own
    // ones are used. Null for the folder beside the settings.
    internal static string? ToolsFolder(string? settingsPath, string? home) =>
        settingsPath == null || home == null || !Directory.Exists(home) || RecentTree.IsUnder(settingsPath, home)
            ? null
            : Path.Combine(home, ".local", "share", "termex", "tools");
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
        PathComparison.Comparer.Equals(a.Root, b.Root) && PathComparison.Comparer.Equals(a.Solution, b.Solution)
        && a.CompatibleWith(b);

    private static string ProjectKey(CodeDocument doc, ServerProfile profile) => profile.ProjectPath ?? doc.Editor.Path;

    private bool NeedsChoice(CodeDocument doc, ServerProfile profile)
    {
        if (profile.Solutions.Length <= 1) return false;
        if (_solutions.TryGetValue(ProjectKey(doc, profile), out var selected)
            && profile.Solutions.Contains(selected, PathComparison.Comparer)) return false;
        return _projects.Count(p => (p.Starting || p.Server.Running) && p.Server.Profile.CompatibleWith(profile)
            && p.Server.Profile.Solution is { } solution && profile.Solutions.Contains(solution, PathComparison.Comparer)) != 1;
    }

    // A definition or reference jump knows which solution supplied the target.
    internal void Follow(CodeDocument target, LanguageSession origin)
    {
        if (origin.Profile.Solution is not { } solution || !origin.Running || target.Server == origin
            || Resolve(target, false) is not { } profile || !profile.CompatibleWith(origin.Profile)
            || !profile.Solutions.Contains(solution, PathComparison.Comparer)) return;
        target.Disconnect();
        target.Connect(origin, profile.LanguageId);
    }

    private ServerProfile? Resolve(CodeDocument doc, bool report, Action? retry = null)
    {
        try
        {
            var profile = ServerProfile.Resolve(doc.Editor.Path, settingsPath, doc.RootOverride,
                _projects.Where(p => p.Starting || p.Server.Running).Select(p => p.Server.Profile), _toolsFolder);
            if (profile is null && report) { doc.Cancel(); doc.Message("Language server disabled in settings.", true); }
            if (profile is { Solutions.Length: > 1 } && _solutions.TryGetValue(ProjectKey(doc, profile), out var selected)
                && profile.Solutions.Contains(selected, PathComparison.Comparer)) return profile.SelectSolution(selected);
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
        if (doc.Server != null || Resolve(doc, false) is not { } profile || NeedsChoice(doc, profile)) return;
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
        if (NeedsChoice(doc, profile)) AskToStart(doc, profile, ready, choose: true);
        else UseProfile(doc, profile, ready);
    }

    private void UseProfile(CodeDocument doc, ServerProfile profile, Action ready, bool approved = false)
    {
        var project = _projects.Find(p => Same(p.Server.Profile, profile));
        if (project is { Starting: true })
        {
            project.Ready.Add(ready);
            if (profile.Family == "csharp") doc.Message("Loading C# projects…");
            return;
        }
        if (project != null && project.Server.Running)
        {
            if (doc.Server != project.Server) doc.Connect(project.Server, profile.LanguageId);
            ready();
            return;
        }
        if (project != null) Stop(project.Server);
        if (!approved && trusted?.IsDirectoryTrusted(profile.Root) != true)
        {
            AskToStart(doc, profile, ready, choose: false);
            return;
        }
        doc.Message(profile.Family == "csharp"
            ? "Starting language server and loading C# projects…" : "Starting language server…");
        Launch(profile, doc, ready);
    }

    private void AskToStart(CodeDocument doc, ServerProfile profile, Action ready, bool choose)
    {
        var dialog = new LanguageStartDialog(workspace.App, profile, choose, trusted);
        DialogScope.Show(workspace.App, doc.Editor.View, dialog, closed =>
        {
            if (closed.Result is not { } selected || !doc.Active || _disposed) { doc.Cancel(); return; }
            if (!SaveTrust(closed)) { doc.Cancel(); return; }
            if (choose && selected.Solution is { } solution)
                _solutions[ProjectKey(doc, selected)] = solution;
            if (doc.Server is { } previous && !Same(previous.Profile, selected))
            {
                doc.Disconnect();
                if (_documents.All(d => d.Server != previous)) Stop(previous);
            }
            UseProfile(doc, selected, ready, approved: true);
        });
    }

    private bool SaveTrust(LanguageStartDialog dialog)
    {
        if (trusted == null || dialog.Result is not { } profile || trusted.IsDirectoryTrusted(profile.Root)) return true;
        // Never persist a different folder from the one displayed, even if a link or .git changed.
        if (dialog.TrustFolder == null || !trusted.TryTrust(dialog.TrustFolder) || !trusted.IsDirectoryTrusted(profile.Root))
        {
            workspace.StopPrompt("Trust folder", "Could not confirm and save folder trust. Check the directory and trusted folders file.", ["_OK"]);
            return false;
        }
        return true;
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

    private (string Text, int Match)? Preview(CodeLocation location)
    {
        var document = _documents.FirstOrDefault(d => PathComparison.Comparer.Equals(d.Editor.Path, location.Path));
        if (document is null) return null;
        var buffer = document.Editor.Editor.Area.Document!;
        if (location.Start.Line >= buffer.LineCount) return ("", 0);
        var line = buffer.GetLineByNumber(location.Start.Line + 1);
        int offset = PreviewOffset(line.Length, location);
        return PreviewText(buffer.GetText(line.Offset + offset, Math.Min(line.Length - offset, PreviewLength)), offset, location);
    }

    internal void Manage(CodeDocument doc)
    {
        var server = doc.Server;
        if (Resolve(doc, true) is not { } available) return;
        var profile = server?.Profile ?? available;
        var choices = server is null ? new List<string> { "Start", "Close" } : ["Close", "Restart", "Stop"];
        choices.Add("Change root");
        if (available.Solutions.Length > 1) choices.Add("Change solution");
        string state = server is null ? "Stopped" : server.Running
            ? string.Join(", ", Enum.GetValues<Feature>().Where(server.Supports)) : "Disconnected";
        string details = server?.Error ?? "";
        var fields = new List<DialogField>
        {
            new("Server", LanguageStartDialog.ServerName(profile)),
            new("Directory", profile.Root, FieldKind.Folder)
        };
        if (profile.Solution != null) fields.Add(new("Solution", profile.Solution, FieldKind.File));
        fields.Add(new(server?.Running == true ? "Features" : "Status", state));
        if (details.Length > 0) fields.Add(new("Error", details[..Math.Min(300, details.Length)], FieldKind.Warning));
        Confirm.Choose(workspace.App, doc.Editor.View, "Language server", fields, choices.ToArray(), choice =>
        {
            if (choice is not int index) return;
            switch (choices[index])
            {
                case "Start": doc.Start(); break;
                case "Change root": ChangeRoot(doc, profile.Root); break;
                case "Change solution":
                    AskToStart(doc, available, () => doc.Message("Language server connected."), choose: true);
                    break;
                case "Stop": Stop(server!); break;
                case "Restart":
                    Stop(server!);
                    UseProfile(doc, profile, () => doc.Message("Language server connected."));
                    break;
            }
        });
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
