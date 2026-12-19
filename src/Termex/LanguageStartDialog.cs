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
        Height = Dim.Func(_ => Math.Max(1, Math.Min(chooseSolution ? Math.Clamp(profile.Solutions.Length + 13, 16, 23) : 12, app.Screen.Height)));
        ServerProfile selected = profile;
        string language = profile.LanguageId switch { "csharp" => "C#", "go" => "Go", "typescript" => "TypeScript", "typescriptreact" => "TypeScript React", _ => profile.LanguageId };
        FieldRow Row(int y, DialogField field)
        {
            var row = new FieldRow(Math.Max(14, TextWidth.Columns(language) + 2), field) { X = 0, Y = y, Width = Dim.Fill(), Height = 1 };
            Add(row);
            return row;
        }

        Row(0, new(language, ServerName(profile)));
        var root = Row(1, new("", ""));
        var solution = Row(2, new("", ""));
        var trust = Row(3, new("", ""));
        var warning = Row(5, new("", "Projects can execute code during startup.", FieldKind.Warning));
        var explanation = Row(6, new("", "Trust covers subfolders and is shared with Logvu."));
        var start = new Button { Text = "_Start" };
        void Refresh()
        {
            root.Field = new("Directory", selected.Root, FieldKind.Folder);
            solution.Field = selected.Solution is { } s ? new("Solution", Path.GetFileName(s), FieldKind.File)
                : selected.ProjectPath is { } p ? new("Project", Path.GetFileName(p), FieldKind.File) : new("", "");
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
                trust.Field = new("Trust folder", "Unable to resolve this directory.", FieldKind.Warning);
                warning.Visible = explanation.Visible = false;
                return;
            }
            trust.Field = TrustFolder == null ? new("Trust", "Folder is trusted.") : new("Trust folder", TrustFolder, FieldKind.Folder);
            warning.Visible = explanation.Visible = needsTrust;
            start.Text = needsTrust ? "_Trust and start" : "_Start";
        }
        if (chooseSolution && profile.Solutions.Length > 0)
        {
            var paths = profile.Solutions;
            string baseDirectory = Path.GetDirectoryName(paths[0])!;
            var names = paths.Select(path => Path.GetRelativePath(baseDirectory, path));
            var list = new ListView { X = 0, Y = 9, Width = Dim.Fill(), Height = Dim.Fill() };
            list.Source = DialogField.List(names.Select(name => new DialogField("", name, FieldKind.File)).ToArray());
            int index = Array.FindIndex(paths, path => PathComparison.Comparer.Equals(path, profile.Solution));
            list.SelectedItem = Math.Max(0, index);
            selected = profile.SelectSolution(paths[list.SelectedItem ?? 0]);
            list.ValueChanged += (_, _) =>
            {
                if (list.SelectedItem is not int i || i < 0 || i >= paths.Length) return;
                selected = profile.SelectSolution(paths[i]);
                Refresh();
            };
            Row(8, new("", "Choose a solution", FieldKind.Heading));
            Add(list);
        }
        Refresh();
        start.Accepting += (_, e) => { e.Handled = true; Result = selected; RequestStop(); };
        var cancel = new Button { Text = "_Cancel" };
        cancel.Accepting += (_, e) => { e.Handled = true; RequestStop(); };
        var details = new Button { Text = "_Details" };
        details.Accepting += (_, e) =>
        {
            e.Handled = true;
            var fields = new List<DialogField> { new("Directory", selected.Root, FieldKind.Folder) };
            if (selected.Solution is { } path) fields.Add(new("Solution", path, FieldKind.File));
            else if (selected.ProjectPath is { } project) fields.Add(new("Project", project, FieldKind.File));
            if (TrustFolder != null) fields.Add(new("Trust folder", TrustFolder, FieldKind.Folder));
            fields.Add(new("Executable", selected.Executable, FieldKind.File));
            foreach (string argument in selected.Arguments)
                fields.Add(new("Argument", argument, Path.IsPathFullyQualified(argument) ? FieldKind.File : FieldKind.Text));
            DialogScope.Show(app, this, new LanguageInfoDialog(app, "Language server details", fields, ["_OK"]), _ => { });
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
