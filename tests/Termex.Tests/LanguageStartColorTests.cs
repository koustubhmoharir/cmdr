using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.Views;
using Termex.Lsp;

namespace Termex.Tests;

public sealed class LanguageStartColorTests
{
    [Fact]
    public void Untrusted_csharp_project_renders_field_colors_and_warning()
    {
        string parent = Directory.CreateTempSubdirectory("termex-color-").FullName;
        string folder = Directory.CreateDirectory(Path.Combine(parent, "ColorProject")).FullName;
        string solution = Path.Combine(folder, "ColorProject.sln");
        File.WriteAllText(solution, "");
        File.WriteAllText(Path.Combine(folder, "ColorProject.csproj"), "");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(120, 30);
            using var window = new Window();
            DialogScope.Mark(window);
            var profile = new ServerProfile("csharp", folder, "roslyn-language-server", [], default, null) { Solution = solution };
            UiScenario.Run(app, window, Steps);
            IEnumerable<bool> Steps()
            {
                var dialog = new LanguageStartDialog(app, profile, false, new TrustedFolders(Path.Combine(parent, "trust.json")));
                DialogScope.Show(app, window, dialog, _ => { });
                yield return true;
                (int row, int col) Find(string text)
                {
                    for (int row = 0; row < app.Screen.Height; row++)
                    {
                        int col = UiScenario.Row(app, row).IndexOf(text, StringComparison.Ordinal);
                        if (col >= 0) return (row, col);
                    }
                    throw new Xunit.Sdk.XunitException($"Missing text: {text}");
                }
                Terminal.Gui.Drawing.Attribute Cell((int row, int col) pos) => app.Driver!.Contents![pos.row, pos.col].Attribute ?? default;
                var language = Find("C#:");
                var server = Find("Roslyn");
                var directory = Find("Directory:");
                string directoryRow = UiScenario.Row(app, directory.row);
                int leafColumn = directoryRow.IndexOf("ColorProject", StringComparison.Ordinal);
                Assert.True(leafColumn > server.col);
                var path = (directory.row, col: directory.col + "Directory:".Length);
                while (path.col < leafColumn && directoryRow[path.col] == ' ') path.col++;
                var name = (path.row, leafColumn);
                var solutionLabel = Find("Solution:");
                var file = Find("ColorProject.sln");
                var warning = Find("execute code");
                Assert.Equal(language.col, directory.col);
                Assert.Equal(directory.col, solutionLabel.col);
                Assert.Equal(server.col, path.col);
                Assert.Equal(path.col, file.col);
                Assert.Equal(Cell(directory).Foreground, Cell(language).Foreground);
                Assert.NotEqual(Cell(directory).Foreground, Cell(path).Foreground);
                Assert.NotEqual(Cell(path).Foreground, Cell(name).Foreground);
                Assert.NotEqual(Cell(name).Foreground, Cell(file).Foreground);
                Assert.NotEqual(Cell(language).Foreground, Cell(server).Foreground);
                Assert.Equal(PickerColors.Match(Cell(warning).Background), Cell(warning).Foreground);
                Assert.NotEqual(Cell(warning).Foreground, Cell(server).Foreground);
                Assert.True((Cell(name).Style & TextStyle.Bold) != 0);
                Assert.True((Cell(file).Style & TextStyle.Bold) != 0);
                app.Keyboard.RaiseKeyDownEvent(Key.D.WithAlt);
                yield return true;
                Assert.IsType<LanguageInfoDialog>(DialogScope.Of(window)!.TopDialog);
                var executable = Find("Executable:");
                var tool = Find("roslyn-language-server");
                Assert.NotEqual(Cell(executable).Foreground, Cell(tool).Foreground);
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                yield return true;
                Assert.Same(dialog, DialogScope.Of(window)!.TopDialog);
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                yield return true;
            }
        }
        finally { Directory.Delete(parent, true); }
    }
}

public sealed class LanguageFieldTests
{
    [Fact]
    public void Long_solution_rows_keep_the_name_and_selection_background()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(70, 25);
        using var window = new Window();
        DialogScope.Mark(window);
        string root = Path.GetTempPath();
        string first = Path.Combine(root, "Outer.slnx");
        string second = Path.Combine(root, new string('a', 100), "Inner.slnx");
        var profile = new ServerProfile("csharp", root, "roslyn-language-server", [], default, null)
            { Solution = first, Solutions = [first, second] };
        UiScenario.Run(app, window, Steps);
        IEnumerable<bool> Steps()
        {
            var dialog = new LanguageStartDialog(app, profile, true, null);
            DialogScope.Show(app, window, dialog, _ => { });
            yield return true;
            int row = Enumerable.Range(0, app.Screen.Height).Single(i => UiScenario.Row(app, i).Contains("Inner.slnx"));
            string text = UiScenario.Row(app, row);
            int directory = text.IndexOf('…');
            int name = text.IndexOf("Inner.slnx", StringComparison.Ordinal);
            Assert.True(directory >= 0 && directory < name);
            var normal = app.Driver!.Contents![row, name].Attribute ?? default;
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            yield return true;
            Assert.Contains("Inner.slnx", UiScenario.Row(app, row));
            var selected = app.Driver.Contents![row, name].Attribute ?? default;
            var prefix = app.Driver.Contents![row, directory].Attribute ?? default;
            Assert.NotEqual(normal.Background, selected.Background);
            Assert.Equal(prefix.Background, selected.Background);
            Assert.NotEqual(prefix.Foreground, selected.Foreground);
            Assert.True(selected.Style.HasFlag(TextStyle.Bold));
            dialog.RequestStop();
            yield return true;
        }
    }

    [Fact]
    public void Wrapped_details_keep_the_entire_path_and_start_the_filename_on_a_fresh_line()
    {
        string path = Path.Combine("directory", "sub", "Example.slnx");
        var rows = DialogField.Wrap([new("Solution", path, FieldKind.File)], 27);
        Assert.Equal(path, string.Concat(rows.Select(row => row.Value)));
        Assert.Equal("Example.slnx", rows[^1].Value);
        Assert.Equal(FieldKind.DirectoryPrefix, rows[0].Kind);
        Assert.Equal(FieldKind.File, rows[^1].Kind);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void Install_requires_an_explicit_second_choice(bool tab, int expected)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 25);
        using var window = new Window();
        DialogScope.Mark(window);
        UiScenario.Run(app, window, Steps);

        IEnumerable<bool> Steps()
        {
            int? result = null;
            var dialog = new LanguageInfoDialog(app, "Install language server",
                [new("Command", "example"), new("Destination", "/tools", FieldKind.Folder)], ["Cancel", "Install"]);
            DialogScope.Show(app, window, dialog, closed => result = closed.Result);
            yield return true;
            if (tab) app.Keyboard.RaiseKeyDownEvent(Key.Tab);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            yield return true;
            Assert.Equal(expected, result);
        }
    }
}
