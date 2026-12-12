using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests;

public sealed class OpenFileBrowserTests
{
    [Fact]
    public void Restores_selection_by_name_after_directory_changes()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"browser-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "b.txt"), "");
            File.WriteAllText(Path.Combine(folder, "c.txt"), "");
            string previous = Path.Combine(folder, "previous");
            Directory.CreateDirectory(previous);
            var current = new FileDialogFolderView(folder, "c.txt", 0, 0);
            var saved = new FileDialogBrowserState(folder, Path.Combine(folder, "c.txt"), "", 0, 0, true,
                "list", [current], [new FileDialogHistoryEntry(previous, previous)], [], current);
            File.WriteAllText(Path.Combine(folder, "a.txt"), "");
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 24);
            using var dialog = new OpenDialog { OpenMode = OpenMode.File, MustExist = true };
            dialog.RestoreBrowserState(saved);
            FileDialogBrowserState? restored = null;
            string? afterBack = null;
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (app.TopRunnable != dialog) return true;
                restored = dialog.CaptureBrowserState();
                dialog.NewKeyDownEvent(Key.CursorLeft.WithAlt);
                afterBack = dialog.BrowserDirectory;
                app.RequestStop(dialog);
                return false;
            });
            app.Run(dialog);
            Assert.NotNull(restored);
            Assert.Equal("c.txt", restored.Current.Name);
            Assert.Equal(previous, afterBack);
            Assert.Single(restored.Back);
        }
        finally { Directory.Delete(folder, true); }
    }
    [Fact]
    public void Restores_search_and_selected_result()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"browser-search-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "needle.txt"), "");
            var current = new FileDialogFolderView(folder, "needle.txt", 0, 0);
            var saved = new FileDialogBrowserState(folder, folder, "needle", 0, 0, true,
                "search", [], [], [], current);
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 24);
            using var dialog = new OpenDialog { OpenMode = OpenMode.File, MustExist = true };
            dialog.RestoreBrowserState(saved);
            FileDialogBrowserState? restored = null;
            int ticks = 0;
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (app.TopRunnable == dialog && (dialog.BrowserSelectedPath?.EndsWith("needle.txt") == true || ++ticks > 200))
                {
                    restored = dialog.CaptureBrowserState();
                    app.RequestStop(dialog);
                    return false;
                }
                return true;
            });
            app.Run(dialog);
            Assert.NotNull(restored);
            Assert.Equal("needle", restored.Search);
            Assert.Equal("needle.txt", restored.Current.Name);
        }
        finally { Directory.Delete(folder, true); }
    }
}
