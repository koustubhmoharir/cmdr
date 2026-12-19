using System.Text.Json;
using Shared.Tui;
using Shared.Core;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Termex.Tests;

public sealed class LanguageLifetimeTests
{
    [Fact]
    public void Server_dialog_actions_apply_to_selected_row()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 25);
        using var window = new Window();
        UiScenario.Run(app, window, Steps);

        IEnumerable<bool> Steps()
        {
            using var dialog = new LanguageServersDialog(app, [new("Go", "/first", FieldKind.Folder), new("Go", "/second", FieldKind.Folder)]);
            app.AddTimeout(TimeSpan.FromMilliseconds(40), () =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
                app.Keyboard.RaiseKeyDownEvent(Key.R.WithAlt);
                return false;
            });
            app.Run(dialog);
            Assert.Equal((1, true), dialog.Result);
            yield break;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Shared_server_can_be_kept_cancelled_and_stopped_when_last_tab_closes(bool usePopup)
    {
        if (OperatingSystem.IsWindows()) return;
        string folder = Directory.CreateTempSubdirectory("termex-lifetime").FullName;
        string first = Path.Combine(folder, "first.go");
        string second = Path.Combine(folder, "second.go");
        string script = Path.Combine(folder, "server.py");
        string starts = Path.Combine(folder, "starts");
        File.WriteAllText(first, "");
        File.WriteAllText(second, "");
        File.WriteAllText(Path.Combine(folder, "settings.json"), JsonSerializer.Serialize(new
        {
            languageServers = new { go = new { executable = "python3", arguments = new[] { script, starts }, root = folder } }
        }));
        File.WriteAllText(script, """
import json, sys
with open(sys.argv[1], 'a') as f: f.write('start\n')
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
    if msg.get('method') == 'textDocument/didOpen':
        with open(sys.argv[1] + '.opened', 'a') as f: f.write(msg['params']['textDocument']['text'] + '\n')
    if 'id' not in msg: continue
    result = {'capabilities': {'textDocumentSync': 1, 'completionProvider': {}}} if msg.get('method') == 'initialize' else None
    data = json.dumps({'jsonrpc': '2.0', 'id': msg['id'], 'result': result}).encode()
    o.write(('Content-Length: %d\r\n\r\n' % len(data)).encode() + data)
    o.flush()
""");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            var recent = RecentFiles.Load(Path.Combine(folder, "recent.json"));
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, recent);
            UiScenario.Run(app, workspace, Steps);

            IEnumerable<bool> Steps()
            {
                int prompts = 0;
                int choice = 2;
                workspace.StopPrompt = (_, _, _) => { prompts++; return choice; };
                Assert.True(workspace.Open(first));
                var firstSession = Assert.IsType<TextEditorSession>(workspace.Active);
                var view = Assert.IsType<TextEditorView>(firstSession.View);
                app.Keyboard.RaiseKeyDownEvent(Key.Space.WithCtrl);
                foreach (bool tick in UiScenario.Until(() => DialogScope.Of(view)?.TopDialog != null, "Trust prompt")) yield return tick;
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                foreach (bool tick in UiScenario.Until(() => firstSession.Code?.Server?.Running == true, "Server start")) yield return tick;
                var server = firstSession.Code!.Server!;
                Assert.True(workspace.Open(second));
                var secondSession = Assert.IsType<TextEditorSession>(workspace.Active);
                Assert.Same(server, secondSession.Code!.Server);
                workspace.Close(firstSession);
                Assert.Equal(0, prompts);
                Assert.True(server.Running);
                workspace.Close(secondSession);
                Assert.Equal(1, prompts);
                Assert.Same(secondSession, workspace.Active);
                Assert.Same(server, secondSession.Code.Server);
                Assert.True(server.Running);
                choice = 1;
                workspace.Close(secondSession);
                Assert.Equal(2, prompts);
                Assert.True(server.Running);
                yield return true;
                Assert.Contains("⇧F12 Lang Serv (1)", UiScenario.Row(app, 24));
                app.AddTimeout(TimeSpan.FromMilliseconds(40), () =>
                {
                    Assert.IsType<LanguageServersDialog>(app.TopRunnableView);
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                    return false;
                });
                app.Keyboard.RaiseKeyDownEvent(Key.L.WithCtrl.WithShift);
                Assert.True(server.Running);
                if (usePopup)
                {
                    ClickServerAction(restart: true);
                    foreach (bool tick in UiScenario.Until(() => !server.Running && UiScenario.Row(app, 24).Contains("Lang Serv (1)"),
                        "Restart without a tab")) yield return tick;
                    Assert.Equal(2, File.ReadAllLines(starts).Length);
                    ClickServerAction(restart: false);
                    yield return true;
                    Assert.Contains("⇧F12 Lang Serv (0)", UiScenario.Row(app, 24));
                    Assert.Equal(2, prompts);
                    yield break;
                }
                Assert.True(workspace.Open(first));
                var reopened = Assert.IsType<TextEditorSession>(workspace.Active);
                Assert.Same(server, reopened.Code!.Server);
                Assert.Single(File.ReadAllLines(starts));
                reopened.Editor.Area.Document!.Insert(0, "unsaved");
                workspace.Browse();
                yield return true;
                ClickServerAction(restart: true);
                foreach (bool tick in UiScenario.Until(() => reopened.Code.Server?.Running == true &&
                    File.ReadAllLines(starts + ".opened").Contains("unsaved"), "Restart replayed the unsaved buffer")) yield return tick;
                Assert.NotSame(server, reopened.Code.Server);
                Assert.Equal("", File.ReadAllText(first));
                server = reopened.Code.Server!;
                choice = 0;
                workspace.ClosePrompt = _ => 1;
                workspace.Close(reopened);
                Assert.Equal(3, prompts);
                foreach (bool tick in UiScenario.Until(() => !server.Running, "Server stop")) yield return tick;
                yield return true;
                Assert.Contains("⇧F12 Lang Serv (0)", UiScenario.Row(app, 24));
            }

            void ClickServerAction(bool restart)
            {
                int column = UiScenario.Row(app, 24).IndexOf("Lang Serv", StringComparison.Ordinal);
                Assert.True(column >= 0);
                bool shown = false;
                app.AddTimeout(TimeSpan.FromMilliseconds(40), () =>
                {
                    shown = app.TopRunnableView is LanguageServersDialog;
                    app.Keyboard.RaiseKeyDownEvent(restart ? Key.R.WithAlt : Key.S.WithAlt);
                    return false;
                });
                app.Mouse.RaiseMouseEvent(new Mouse
                {
                    Flags = MouseFlags.LeftButtonClicked,
                    ScreenPosition = new System.Drawing.Point(column + 2, 24)
                });
                Assert.True(shown);
            }
        }
        finally { Directory.Delete(folder, true); }
    }
}
