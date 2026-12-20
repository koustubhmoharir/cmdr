using System.Text.Json;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Termex.Tests;

public sealed class LanguageTrustTests
{
    private static void WriteServer(string script) =>
        File.WriteAllText(script, """
import json, sys
i, o = sys.stdin.buffer, sys.stdout.buffer
while True:
    headers = {}
    while True:
        line = i.readline()
        if not line: sys.exit(0)
        if line == b'\r\n': break
        k, v = line.decode().split(':', 1)
        headers[k.lower()] = v.strip()
    msg = json.loads(i.read(int(headers['content-length'])))
    if msg.get('method') == 'exit': break
    if 'id' not in msg: continue
    result = {'capabilities': {}} if msg.get('method') == 'initialize' else None
    data = json.dumps({'jsonrpc': '2.0', 'id': msg['id'], 'result': result}).encode()
    o.write(('Content-Length: %d\r\n\r\n' % len(data)).encode() + data)
    o.flush()
""");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Starting_a_server_observes_and_saves_folder_trust(bool alreadyTrusted)
    {
        if (OperatingSystem.IsWindows()) return;
        string folder = Directory.CreateTempSubdirectory("termex-language-trust").FullName;
        string file = Path.Combine(folder, "main.cs");
        string script = Path.Combine(folder, "server.py");
        string store = Path.Combine(folder, "trusted.json");
        File.WriteAllText(file, "");
        File.WriteAllText(Path.Combine(folder, "app.csproj"), "");
        File.WriteAllText(Path.Combine(folder, "app.slnx"), "<Solution><Project Path=\"app.csproj\" /></Solution>");
        File.WriteAllText(Path.Combine(folder, "settings.json"), JsonSerializer.Serialize(new { languageServers = new { csharp = new { executable = "python3", arguments = new[] { script } } } }));
        WriteServer(script);
        try
        {
            var trusted = new TrustedFolders(store);
            if (alreadyTrusted) Assert.True(trusted.TryTrust(folder));
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder,
                RecentFiles.Load(Path.Combine(folder, "recent.json")), trusted: trusted);
            UiScenario.Run(app, workspace, Steps);
            IEnumerable<bool> Steps()
            {
                Assert.True(workspace.Open(file));
                var session = Assert.IsType<TextEditorSession>(workspace.Active);
                var view = Assert.IsType<TextEditorView>(session.View);
                app.Keyboard.RaiseKeyDownEvent(Key.Space.WithCtrl);
                if (!alreadyTrusted)
                {
                    foreach (bool tick in UiScenario.Until(() => DialogScope.Of(view)?.TopDialog != null, "Trust prompt")) yield return tick;
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                }
                foreach (bool tick in UiScenario.Until(() => session.Code?.Server?.Running == true, "Language server")) yield return tick;
                Assert.Null(DialogScope.Of(view)?.TopDialog);
                Assert.True(new TrustedFolders(store).IsDirectoryTrusted(folder));
                if (alreadyTrusted) yield break;

                string child = Directory.CreateDirectory(Path.Combine(folder, "child")).FullName;
                Assert.True(trusted.TryTrust(child));
                workspace.StopPrompt = (title, _, _) => title == "Remove trust" ? 0 : null;
                int step = 0;
                app.AddTimeout(TimeSpan.FromMilliseconds(80), () =>
                {
                    switch (step++)
                    {
                        case 0: app.Keyboard.RaiseKeyDownEvent(Key.M.WithAlt); return true;
                        case 1: app.Keyboard.RaiseKeyDownEvent(Key.R.WithAlt); return true;
                        default: app.Keyboard.RaiseKeyDownEvent(Key.Esc); return false;
                    }
                });
                app.Keyboard.RaiseKeyDownEvent(Key.L.WithCtrl.WithShift);
                Assert.Null(session.Code!.Server);
                Assert.False(trusted.IsDirectoryTrusted(folder));
                Assert.True(trusted.IsDirectoryTrusted(child));
            }
        }
        finally { Directory.Delete(folder, true); }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Solution_selection_defaults_to_outer_and_is_remembered_in_workspace(bool chooseInner)
    {
        if (OperatingSystem.IsWindows()) return;
        string folder = Directory.CreateTempSubdirectory("termex-solutions").FullName;
        string inner = Path.Combine(folder, "inner");
        Directory.CreateDirectory(inner);
        string file = Path.Combine(inner, "main.cs");
        string project = Path.Combine(inner, "app.csproj");
        string outerSolution = Path.Combine(folder, "outer.slnx");
        string innerSolution = Path.Combine(inner, "inner.slnx");
        string script = Path.Combine(folder, "server.py");
        File.WriteAllText(file, "");
        string secondFile = Path.Combine(inner, "second.cs");
        File.WriteAllText(secondFile, "");
        File.WriteAllText(project, "");
        File.WriteAllText(outerSolution, "<Solution><Project Path=\"inner/app.csproj\" /></Solution>");
        File.WriteAllText(innerSolution, "<Solution><Project Path=\"app.csproj\" /></Solution>");
        File.WriteAllText(Path.Combine(folder, "settings.json"), JsonSerializer.Serialize(new { languageServers = new { csharp = new { executable = "python3", arguments = new[] { script } } } }));
        WriteServer(script);
        try
        {
            string store = Path.Combine(folder, "trusted.json");
            var trusted = new TrustedFolders(store);
            Assert.True(trusted.TryTrust(folder));
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(100, 30);
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder,
                RecentFiles.Load(Path.Combine(folder, "recent.json")), trusted: trusted);
            UiScenario.Run(app, workspace, Steps);
            IEnumerable<bool> Steps()
            {
                Assert.True(workspace.Open(file));
                var session = Assert.IsType<TextEditorSession>(workspace.Active);
                var view = Assert.IsType<TextEditorView>(session.View);
                app.Keyboard.RaiseKeyDownEvent(Key.Space.WithCtrl);
                foreach (bool tick in UiScenario.Until(() => DialogScope.Of(view)?.TopDialog is LanguageStartDialog, "Solution choice")) yield return tick;
                var dialog = Assert.IsType<LanguageStartDialog>(DialogScope.Of(view)!.TopDialog);
                var list = Assert.Single(dialog.SubViews.OfType<Terminal.Gui.Views.ListView>());
                Assert.Equal(0, list.SelectedItem);
                if (chooseInner)
                {
                    Assert.True(list.HasFocus);
                    app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
                    Assert.Equal(1, list.SelectedItem);
                }
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                foreach (bool tick in UiScenario.Until(() => session.Code?.Server?.Running == true, "Selected server")) yield return tick;
                var server = session.Code!.Server!;
                Assert.Equal(chooseInner ? innerSolution : outerSolution, server.Profile.Solution);
                app.AddTimeout(TimeSpan.FromMilliseconds(60), () =>
                {
                    app.Keyboard.RaiseKeyDownEvent(Key.S.WithAlt);
                    return false;
                });
                app.Keyboard.RaiseKeyDownEvent(Key.L.WithCtrl.WithShift);
                Assert.Null(session.Code.Server);
                session.Code.Start();
                foreach (bool tick in UiScenario.Until(() => session.Code.Server is { Running: true } current && current != server, "Restarted server")) yield return tick;
                Assert.Null(DialogScope.Of(view)?.TopDialog);
                Assert.Equal(chooseInner ? innerSolution : outerSolution, session.Code.Server!.Profile.Solution);
                var restarted = session.Code.Server;
                Assert.True(workspace.Open(secondFile));
                var second = Assert.IsType<TextEditorSession>(workspace.Active);
                foreach (bool tick in UiScenario.Until(() => second.Code?.Server != null, "Reused server")) yield return tick;
                Assert.Same(restarted, second.Code!.Server);
            }
        }
        finally { Directory.Delete(folder, true); }
    }

}
