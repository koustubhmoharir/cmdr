using Cfgedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cfgedit.Tests;

public sealed class ConfigEditorSessionTests
{
    [Fact]
    public void Mounted_session_tracks_edits_and_saves_through_the_host_contract()
    {
        string path = Path.Combine(Path.GetTempPath(), $"cfgedit-session-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{ broken");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 24);
            var host = new Host(app);
            var factory = new ConfigEditorFactory([]);
            using IEditorSession session = factory.Open(host, path, FileCreation.None)!;
            var window = (MainWindow)session.View;
            using var parent = new Window();
            window.Width = Dim.Fill();
            window.Height = Dim.Fill();
            parent.Add(window);
            int changes = 0;
            session.Changed += () => changes++;
            TerminalHarness.RunWindow(app, parent, 80, 24, () =>
            {
                session.Activate();
                window.TextView.Text = "{\"a\": 1}";
                Assert.True(session.IsDirty);
                Assert.True(session.Revision > 0);
                Assert.True(changes > 0);
                int calls = 0;
                session.Save(success => { Assert.True(success); calls++; });
                Assert.Equal(1, calls);
                Assert.False(session.IsDirty);
                session.Deactivate();
            });
            parent.Remove(window);
            Assert.Equal("{\"a\": 1}", File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Hosted_window_has_no_frame_so_the_tree_fills_the_area_and_the_format_is_on_the_detail_line()
    {
        string path = Path.Combine(Path.GetTempPath(), $"cfgedit-hosted-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{\"alpha\": 1}");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 24);
            using IEditorSession session = new ConfigEditorFactory([]).Open(new Host(app), path, FileCreation.None)!;
            var window = (MainWindow)session.View;
            using var parent = new Window { BorderStyle = LineStyle.None };
            window.Width = Dim.Fill();
            window.Height = Dim.Fill();
            parent.Add(window);
            TerminalScreen screen = TerminalHarness.RunWindow(app, parent, 80, 24, () => session.Activate())[0];

            // No title bar and no border: the root row is the first row, and the detail line (row 22) ends with the format.
            Assert.DoesNotContain("╭", screen.Text(0), StringComparison.Ordinal);
            Assert.DoesNotContain("cfgedit-hosted-", screen.Text(0));
            Assert.Contains("alpha", screen.Text(1));
            Assert.EndsWith("[jsonc]", screen.Text(22));
            parent.Remove(window);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Factory_recognizes_config_paths_and_wraps_load_errors()
    {
        using IApplication app = Application.Create();
        var factory = new ConfigEditorFactory([]);
        Assert.True(factory.Matches(".env.local"));
        Assert.False(factory.Matches("notes.txt"));
        string path = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.json");
        Assert.Contains(path, Assert.Throws<IOException>(() => factory.Open(new Host(app), path, FileCreation.None)).Message);
    }

    [Fact]
    public void A_confirmed_new_file_with_a_known_format_is_opened_without_any_question()
    {
        string path = Path.Combine(Path.GetTempPath(), $"confirmed-{Guid.NewGuid():N}.json");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");

            // A question would be a dialog of the application: it is cancelled, so a question makes the open fail.
            bool asked = false;
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (app.TopRunnable is not { } question) return true;
                asked = true;
                app.RequestStop(question);
                return false;
            });

            using IEditorSession? session = new ConfigEditorFactory([]).Open(new Host(app), path, FileCreation.Confirmed);

            Assert.False(asked);
            Assert.NotNull(session);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_confirmed_new_file_with_an_unknown_extension_still_asks_the_format()
    {
        string path = Path.Combine(Path.GetTempPath(), $"confirmed-{Guid.NewGuid():N}.unknownext");
        using IApplication app = Application.Create();
        app.Init("ansi");

        // The format question is cancelled, so no session is opened.
        bool asked = false;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnable is not { } question) return true;
            asked = true;
            app.RequestStop(question);
            return false;
        });

        IEditorSession? session = new ConfigEditorFactory([]).Open(new Host(app), path, FileCreation.Confirmed);

        Assert.True(asked);
        Assert.Null(session);
        Assert.False(File.Exists(path));
    }

    private sealed class Host(IApplication app) : IEditorHost
    {
        public IApplication App => app;
        public void Browse() { }
        public void Quit() { }
        public void Close(IEditorSession session) { }
        public void Navigate(string path, string? fragment) { }
        public void History(bool forward) { }
    }
}
