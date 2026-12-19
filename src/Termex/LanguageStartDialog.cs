using System.Collections.ObjectModel;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Termex.Lsp;

namespace Termex;

internal sealed class LanguageStartDialog : Dialog<ServerProfile?>, IScopedDialog
{
    internal string? TrustFolder { get; private set; }

    internal LanguageStartDialog(IApplication app, ServerProfile profile, bool chooseSolution, TrustedFolders? trusted)
    {
        App = app;
        Title = "Start language server";
        Width = Dim.Func(_ => Math.Max(1, Math.Min(90, app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(chooseSolution ? Math.Clamp(profile.Solutions.Length + 11, 14, 22) : 10, app.Screen.Height)));
        ServerProfile selected = profile;
        string language = profile.LanguageId switch { "csharp" => "C#", "go" => "Go", "typescript" => "TypeScript", "typescriptreact" => "TypeScript React", _ => profile.LanguageId };
        Add(new Label { X = 0, Y = 0, Width = Dim.Fill(), Height = 1, Text = $"{language}: {ServerName(profile)}" });
        var root = new Label { X = 0, Y = 1, Width = Dim.Fill(), Height = 1 };
        var solution = new Label { X = 0, Y = 2, Width = Dim.Fill(), Height = 1 };
        var trust = new Label { X = 0, Y = 3, Width = Dim.Fill(), Height = 1 };
        var explanation = new Label { X = 0, Y = 4, Width = Dim.Fill(), Height = 2, Text = "Trust includes subfolders and is shared with Logvu.\nProject files and language servers may execute code." };
        Add(root, solution, trust, explanation);
        var start = new Button { Text = "_Start" };
        void Refresh()
        {
            int width = Math.Max(1, Math.Min(90, app.Screen.Width) - 19);
            root.Text = $"Directory: {FilePaths.CutMiddle(selected.Root, width)}";
            solution.Text = selected.Solution is { } s ? $"Solution: {Path.GetFileName(s)}" : selected.ProjectPath is { } p ? $"Project: {Path.GetFileName(p)}" : "";
            bool needsTrust = trusted?.IsDirectoryTrusted(selected.Root) != true;
            try
            {
                TrustFolder = needsTrust ? TrustedFolders.RepositoryOrFolder(selected.Root) : null;
                start.Enabled = true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                TrustFolder = null;
                start.Enabled = false;
                trust.Text = "Unable to resolve the trust folder.";
                explanation.Visible = false;
                return;
            }
            trust.Text = TrustFolder == null ? "Folder is trusted." : $"Trust folder: {FilePaths.CutMiddle(TrustFolder, width)}";
            explanation.Visible = needsTrust;
            start.Text = needsTrust ? "_Trust and start" : "_Start";
        }
        if (chooseSolution && profile.Solutions.Length > 0)
        {
            var paths = profile.Solutions;
            string baseDirectory = Path.GetDirectoryName(paths[0])!;
            var names = paths.Select(path => Path.GetRelativePath(baseDirectory, path));
            var list = new ListView { X = 0, Y = 7, Width = Dim.Fill(), Height = Dim.Fill() };
            list.Source = new ListWrapper<string>(new ObservableCollection<string>(names));
            int index = Array.FindIndex(paths, path => PathComparison.Comparer.Equals(path, profile.Solution));
            list.SelectedItem = Math.Max(0, index);
            selected = profile.SelectSolution(paths[list.SelectedItem ?? 0]);
            list.ValueChanged += (_, _) =>
            {
                if (list.SelectedItem is not int i || i < 0 || i >= paths.Length) return;
                selected = profile.SelectSolution(paths[i]);
                Refresh();
            };
            Add(new Label { X = 0, Y = 6, Width = Dim.Fill(), Height = 1, Text = "Choose a solution:" }, list);
        }
        Refresh();
        start.Accepting += (_, e) => { e.Handled = true; Result = selected; RequestStop(); };
        var cancel = new Button { Text = "_Cancel" };
        cancel.Accepting += (_, e) => { e.Handled = true; RequestStop(); };
        var details = new Button { Text = "_Details" };
        details.Accepting += (_, e) =>
        {
            e.Handled = true;
            string command = string.Join(" ", new[] { selected.Executable }.Concat(selected.Arguments)
                .Select(a => System.Text.Json.JsonSerializer.Serialize(a)));
            Confirm.Choose(app, this, "Language server details",
                $"{selected.Solution ?? selected.Root}\n{TrustFolder}\n{command}", ["OK"], _ => { });
        };
        AddButton(start);
        AddButton(details);
        AddButton(cancel);
        DefaultButtonIndex = 0;

        TabRing.Attach(this);
    }

    internal static string ServerName(ServerProfile profile)
    {
        string name = Path.GetFileNameWithoutExtension(profile.Executable);
        if (profile.Family == "typescript")
        {
            if (profile.Arguments.Contains("--lsp")) return "TypeScript native language server";
            if (profile.Arguments.Any(a => a.Contains("typescript-language-server"))) return "TypeScript language server";
        }
        return name.ToLowerInvariant() switch { "roslyn-language-server" => "Roslyn", "gopls" => "gopls", "typescript-language-server" => "TypeScript language server", _ => $"Custom server ({name})" };
    }

    public override void RequestStop() { if (!DialogScope.Stop(this)) base.RequestStop(); }
    protected override bool OnKeyDown(Key key) { if (key == Key.Esc) { RequestStop(); return true; } return base.OnKeyDown(key); }
}
