using Shared.Tui;
using Shared.Core;
using Termex.Lsp;

namespace Termex;

internal sealed partial class LanguageController
{
    private IEnumerable<Project> Running => _projects.Where(p => !p.Starting && p.Server.Running);
    internal int RunningCount => Running.Count();

    private void RefreshCounts()
    {
        if (_disposed) return;
        int count = RunningCount;
        foreach (var browser in workspace.Browsers) browser.ShowServerCount(count);
        workspace.TemporaryBrowser?.ShowServerCount(count);
    }

    private static string Language(ServerProfile profile) =>
        profile.Family switch { "csharp" => "C#", "go" => "Go", _ => "TypeScript" };

    private static string Label(ServerProfile profile) => $"{Language(profile)}  {profile.Solution ?? profile.Root}";

    // A server that is still initializing has not yet sent didOpen for its tabs.
    private bool BelongsTo(CodeDocument doc, Project project) =>
        doc.Server == project.Server || (project.Starting && doc.Server == null &&
            Resolve(doc, false) is { } profile && Same(profile, project.Server.Profile));

    internal bool PrepareClose(IEnumerable<IEditorSession> closing, out Action? commit)
    {
        commit = null;
        var tabs = closing.OfType<TextEditorSession>().ToHashSet();
        if (tabs.Count == 0) return true;
        var choices = new List<(Project Project, bool Keep)>();
        foreach (var project in _projects.ToArray())
        {
            if (!project.Starting && !project.Server.Running) continue;
            var attached = _documents.Where(doc => BelongsTo(doc, project)).ToArray();
            if (attached.Length == 0 || attached.Any(doc => !tabs.Contains(doc.Editor))) continue;
            int? answer = workspace.StopPrompt("Language server",
                $"{Label(project.Server.Profile)}\nLeave this server running after closing its last tab?",
                ["_Stop", "_Leave running", "_Cancel close"]);
            if (answer is not (0 or 1)) return false;
            choices.Add((project, answer == 1));
        }

        commit = () =>
        {
            foreach (var (project, keep) in choices)
            {
                if (keep) project.KeepOnStart = true;
                else Stop(project.Server);
            }
        };
        return true;
    }

    internal void ShowServers()
    {
        var projects = Running.OrderBy(p => p.Server.Profile.Family).ThenBy(p => p.Server.Profile.Root).ToArray();
        var rows = projects.Select(project =>
        {
            int tabs = _documents.Count(d => d.Server == project.Server);
            var profile = project.Server.Profile;
            return new DialogField(Language(profile), profile.Solution ?? profile.Root,
                profile.Solution == null ? FieldKind.Folder : FieldKind.File, $"  ({tabs} {(tabs == 1 ? "tab" : "tabs")})");
        }).ToArray();
        using var dialog = new LanguageServersDialog(workspace.App, rows);
        workspace.App.Run(dialog);
        if (dialog.ManageTrustRequested) { ManageTrust(); return; }
        if (dialog.Result is not { } action) return;
        var selected = projects[action.Index];
        if (!_projects.Contains(selected)) return;
        Stop(selected.Server);
        if (!action.Restart) return;
        var profile = selected.Server.Profile;
        if (trusted != null && !trusted.IsDirectoryTrusted(profile.Root))
        {
            using var approval = new LanguageStartDialog(workspace.App, profile, false, trusted);
            workspace.App.Run(approval);
            if (approval.Result == null) return;
            if (!SaveTrust(approval)) return;
        }
        Launch(profile, null);
    }
    internal void ManageTrust()
    {
        if (trusted is not { } store)
        {
            workspace.StopPrompt("Trusted folders", "The trusted folders store is unavailable.", ["_OK"]);
            return;
        }
        while (store.TryRead(out var folders))
        {
            using var dialog = new TrustedFoldersDialog(workspace.App, folders);
            workspace.App.Run(dialog);
            if (dialog.AddRequested)
            {
                TextInputDialog.Ask(workspace.App, null, "Absolute directory path", "", path =>
                {
                    if (path == null) return;
                    try
                    {
                        if (!Path.IsPathFullyQualified(path) || !Directory.Exists(path)) throw new ArgumentException();
                        string directory = PhysicalPath.ResolveExisting(path);
                        if (workspace.StopPrompt("Trust directory", $"Trust {directory} and its descendants? Logvu scripts and Termex language servers may execute code there.", ["_Trust", "_Cancel"]) == 0
                            && !store.TryTrust(directory))
                            workspace.StopPrompt("Trusted folders", "Could not save trusted folders.", ["_OK"]);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                    {
                        workspace.StopPrompt("Trusted folders", "Enter an existing absolute directory path.", ["_OK"]);
                    }
                });
                continue;
            }
            if (dialog.RemovedIndex is not int index) return;
            string folder = folders[index];
            if (workspace.StopPrompt("Remove trust", $"Remove trust for {folder}? Servers that lose trust will stop.", ["_Remove", "_Cancel"]) != 0) continue;
            var affected = _projects.Where(p => store.IsDirectoryTrusted(p.Server.Profile.Root)).ToArray();
            if (!store.TryRemove(folder))
            {
                workspace.StopPrompt("Trusted folders", "Could not save trusted folders.", ["_OK"]);
                continue;
            }
            foreach (var project in affected)
                if (!store.IsDirectoryTrusted(project.Server.Profile.Root)) Stop(project.Server);
        }
        workspace.StopPrompt("Trusted folders", "Could not read trusted folders.", ["_OK"]);
    }
}
