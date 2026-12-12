using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests;

public sealed class OpenFileBrowserTests
{
    [Fact]
    public void Empty_full_screen_browser_shows_f10_menu_and_resizes()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"browser-empty-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 24);
            var browser = new Shared.Tui.FileBrowser(folder, "test");
            Exception? error = null;
            int stage = 0, ticks = 0;
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                try
                {
                    if (++ticks > 250) throw new TimeoutException("Browser resize timed out");
                    if (app.TopRunnableView is not OpenDialog dialog) return true;
                    if (stage == 0)
                    {
                        Assert.Equal(80, dialog.Frame.Width);
                        Assert.Equal(24, dialog.Frame.Height);
                        Assert.Equal(80, dialog.Viewport.Width);
                        // The button row is the dialog's padding below the content, so it is the only part of the screen the viewport leaves out.
                        Assert.Equal(Thickness.Empty, dialog.Border.Thickness);
                        Assert.Equal(Thickness.Empty, dialog.Margin.Thickness);
                        Assert.Equal(24 - dialog.Padding.Thickness.Bottom, dialog.Viewport.Height);
                        app.Keyboard.RaiseKeyDownEvent(Key.F10);
                        Assert.True(app.Popovers?.GetActivePopover()?.Visible);
                        app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                        app.Driver!.SetScreenSize(40, 12);
                        stage = 1;
                    }
                    else if (dialog.Frame.Width == 40 && dialog.Frame.Height == 12)
                    {
                        Assert.Equal(40, dialog.Viewport.Width);
                        Assert.Equal(12 - dialog.Padding.Thickness.Bottom, dialog.Viewport.Height);
                        stage = 2;
                        app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                        return false;
                    }
                }
                catch (Exception ex) { error = ex; if (app.TopRunnable is { } top) app.RequestStop(top); return false; }
                return true;
            });
            browser.Show(app, [new AllowedTypeAny()]);
            if (error is not null) throw error;
            Assert.Equal(2, stage);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Missing_saved_directory_falls_back_to_existing_parent_and_clamps_selection()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"browser-missing-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        string missing = Path.Combine(folder, "deleted");
        var current = new FileDialogFolderView(missing, "gone.txt", 999, 999);
        var saved = new FileDialogBrowserState(missing, missing, "", 0, 99, true,
            "list", [current], [], [], current);
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(40, 12);
            using var dialog = new OpenDialog { OpenMode = OpenMode.File, MustExist = true };
            dialog.RestoreBrowserState(saved);
            FileDialogBrowserState? restored = null;
            int ticks = 0;
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (app.TopRunnable != dialog && ++ticks < 250) return true;
                if (app.TopRunnable == dialog) restored = dialog.CaptureBrowserState();
                app.RequestStop(dialog);
                return false;
            });
            app.Run(dialog);
            Assert.NotNull(restored);
            Assert.Equal(folder, restored.Directory);
            Assert.InRange(restored.Current.Index, 0, 1);
            Assert.InRange(restored.Current.ViewportY, 0, 1);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Refresh_restarts_search_and_finds_new_files()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"browser-refresh-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        string first = Path.Combine(folder, "needle-one.txt");
        string second = Path.Combine(folder, "needle-two.txt");
        File.WriteAllText(first, "");
        var current = new FileDialogFolderView(folder, "needle-one.txt", 0, 0);
        var saved = new FileDialogBrowserState(folder, folder, "needle", 0, 0, true,
            "search", [], [], [], current);
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 24);
            using var dialog = new OpenDialog { OpenMode = OpenMode.File, MustExist = true };
            dialog.RestoreBrowserState(saved);
            int stage = 0, ticks = 0;
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (++ticks > 250) { app.RequestStop(dialog); return false; }
                if (app.TopRunnable != dialog) return true;
                if (stage == 0 && dialog.BrowserSelectedPath == first)
                {
                    File.Delete(first);
                    File.WriteAllText(second, "");
                    dialog.RefreshBrowser();
                    stage = 1;
                }
                else if (stage == 1 && dialog.BrowserSelectedPath == second)
                {
                    stage = 2;
                    app.RequestStop(dialog);
                    return false;
                }
                return true;
            });
            app.Run(dialog);
            Assert.Equal(2, stage);
        }
        finally { Directory.Delete(folder, true); }
    }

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
