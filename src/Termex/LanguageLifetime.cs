using Shared.Tui;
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
    }

    private static string Label(ServerProfile profile)
    {
        string language = profile.Family switch { "csharp" => "C#", "go" => "Go", _ => "TypeScript" };
        return $"{language}  {profile.Root}";
    }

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
            return $"{Label(project.Server.Profile)}  ({tabs} {(tabs == 1 ? "tab" : "tabs")})";
        }).ToArray();
        using var dialog = new LanguageServersDialog(workspace.App, rows);
        workspace.App.Run(dialog);
        if (dialog.Result is not { } action) return;
        var selected = projects[action.Index];
        if (!_projects.Contains(selected)) return;
        Stop(selected.Server);
        if (action.Restart) Launch(selected.Server.Profile, null);
    }
}
