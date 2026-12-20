using System.Diagnostics;
using System.Text.Json;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Termex.Lsp;

namespace Termex.Tests;

public sealed class CodeWorkspaceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Trusted_server_starts_on_command_and_automatic_completion_is_undoable(bool csharp)
    {
        if (OperatingSystem.IsWindows()) return;
        string folder = Directory.CreateTempSubdirectory("termex-trust").FullName;
        string file = Path.Combine(folder, csharp ? "main.cs" : "main.go");
        string nested = Path.Combine(folder, "nested");
        string nestedFile = Path.Combine(nested, "nested.cs");
        if (csharp)
        {
            Directory.CreateDirectory(nested);
            File.WriteAllText(nestedFile, "abc");
            File.WriteAllText(Path.Combine(nested, ".git"), "gitdir: elsewhere");
            File.WriteAllText(Path.Combine(nested, "nested.csproj"), "");
            File.WriteAllText(Path.Combine(nested, "nested.slnx"), "<Solution><Project Path=\"nested.csproj\" /></Solution>");
            File.WriteAllText(Path.Combine(folder, "parent.csproj"), "");
            File.WriteAllText(Path.Combine(folder, "parent.slnx"), "<Solution><Project Path=\"parent.csproj\" /><Project Path=\"nested/nested.csproj\" /></Solution>");
        }
        string script = Path.Combine(folder, "server.py");
        string marker = Path.Combine(folder, "started");
        File.WriteAllText(file, "");
        File.WriteAllText(Path.Combine(folder, "settings.json"), JsonSerializer.Serialize(new
        {
            languageServers = csharp
                ? (object)new { csharp = new { executable = "python3", arguments = new[] { script, marker, "--autoLoadProjects" } } }
                : new { go = new { executable = "python3", arguments = new[] { script, marker }, root = folder } }
        }));
        File.WriteAllText(script, """
import json, sys
open(sys.argv[1], 'w').close()
i, o = sys.stdin.buffer, sys.stdout.buffer
pending = None
text = ''
while True:
    headers = {}
    while True:
        line = i.readline()
        if not line: sys.exit(0)
        if line == b'\r\n': break
        k, v = line.decode().split(':', 1)
        headers[k.lower()] = v.strip()
    msg = json.loads(i.read(int(headers['content-length'])))
    method = msg.get('method')
    if method == 'initialize':
        result = {'capabilities': {'textDocumentSync': {'openClose': True, 'change': 1, 'save': {'includeText': True}},
                  'completionProvider': {'resolveProvider': True}, 'documentSymbolProvider': True, 'referencesProvider': True}}
    elif method == 'textDocument/didChange':
        assert 'range' not in msg['params']['contentChanges'][0]
        text = msg['params']['contentChanges'][0]['text']
        continue
    elif method == 'textDocument/didSave':
        assert msg['params']['text'] == text == 'x'
        continue
    elif method == 'textDocument/documentSymbol':
        result = [{'name':'Example','selectionRange':{'start':{'line':0,'character':0}}}]
    elif method == 'textDocument/references':
        assert not msg['params']['context']['includeDeclaration']
        result = [{'uri':msg['params']['textDocument']['uri'],'range':{'start':{'line':0,'character':1}}}]
    elif method == 'textDocument/completion':
        result = [{'label': 'xy', 'data': 1}, {'label': 'xyz', 'data': 2}]
    elif method == 'completionItem/resolve':
        if text == 'x' and msg['params']['data'] == 1:
            pending = msg['id']
            open(sys.argv[1] + '.pending', 'w').close()
            continue
        result = dict(msg['params'], documentation='Docs for ' + msg['params']['label'])
    elif method == '$/cancelRequest' and msg['params']['id'] == pending:
        msg['id'] = pending
        pending = None
        open(sys.argv[1] + '.cancelled', 'w').close()
        result = {'label': 'xy', 'documentation': 'Stale description'}
    elif 'id' in msg: result = None
    else: continue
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
                Assert.True(workspace.Open(file));
                var session = Assert.IsType<TextEditorSession>(workspace.Active);
                var view = Assert.IsType<TextEditorView>(session.View);
                yield return true;
                Assert.False(File.Exists(marker));
                app.Keyboard.RaiseKeyDownEvent(Key.Space.WithCtrl);
                foreach (bool tick in UiScenario.Until(() => DialogScope.Of(view)?.TopDialog != null, "Trust prompt")) yield return tick;
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                foreach (bool tick in UiScenario.Until(() => DialogScope.Of(view)?.TopDialog == null, "Dismissed trust prompt")) yield return tick;
                Assert.False(File.Exists(marker));
                app.Keyboard.RaiseKeyDownEvent(Key.Space.WithCtrl);
                foreach (bool tick in UiScenario.Until(() => DialogScope.Of(view)?.TopDialog != null, "Second trust prompt")) yield return tick;
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                foreach (bool tick in UiScenario.Until(() => session.Code?.Server?.Running == true, "Language server")) yield return tick;
                Assert.True(File.Exists(marker));
                // Allow the explicit completion request to finish before typing.
                foreach (bool tick in UiScenario.Until(() => session.Code!.CompletionVisible, "Initial completion")) yield return tick;
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                app.Keyboard.RaiseKeyDownEvent(Key.X);
                Assert.Equal("x", view.Area.Text);
                foreach (bool tick in UiScenario.Until(() => session.Code!.CompletionVisible, "Automatic completion")) yield return tick;
                foreach (bool tick in UiScenario.Until(() => File.Exists(marker + ".pending"), "Pending resolve")) yield return tick;
                app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
                foreach (bool tick in UiScenario.Until(() => File.Exists(marker + ".cancelled"), "Cancelled resolve")) yield return tick;
                foreach (bool tick in UiScenario.Until(() => Enumerable.Range(0, app.Screen.Height)
                    .Any(y => UiScenario.Row(app, y).Contains("Docs for xyz")), "Resolved documentation")) yield return tick;
                Assert.Equal("x", view.Area.Text);
                app.Keyboard.RaiseKeyDownEvent(Key.Tab);
                // Acceptance uses the result already returned for the selected item.
                Assert.Equal("xyz", view.Area.Text);
                app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl);
                Assert.Equal("x", view.Area.Text);
                app.Keyboard.RaiseKeyDownEvent(Key.S.WithCtrl);
                Assert.False(session.IsDirty);

                app.Keyboard.RaiseKeyDownEvent(Key.O.WithAlt);
                foreach (bool tick in UiScenario.Until(() => DialogScope.Of(view)?.TopDialog is FilterListDialog, "Outline")) yield return tick;
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                foreach (bool tick in UiScenario.Until(() => view.Area.CaretOffset == 0, "Outline jump")) yield return tick;
                app.Keyboard.RaiseKeyDownEvent(Key.F12.WithShift);
                foreach (bool tick in UiScenario.Until(() => workspace.DockedReferences is { HasFocus: true }, "References")) yield return tick;
                var references = workspace.DockedReferences!;
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                foreach (bool tick in UiScenario.Until(() => view.Area.CaretOffset == 1, "Reference jump")) yield return tick;
                Assert.Same(references, workspace.DockedReferences);
                app.Keyboard.RaiseKeyDownEvent(Key.F6);
                Assert.True(references.HasFocus);
                app.Keyboard.RaiseKeyDownEvent(Key.T.WithCtrl);
                Assert.Null(workspace.DockedReferences);
                var referenceTab = workspace.Active!;
                Assert.Same(references, referenceTab.View);
                Assert.True(references.Detached);
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                foreach (bool tick in UiScenario.Until(() => workspace.Active == session, "Reference tab jump")) yield return tick;
                workspace.Close(referenceTab);
                if (!csharp) yield break;
                var server = session.Code!.Server;
                Assert.True(workspace.Open(nestedFile));
                var nestedSession = Assert.IsType<TextEditorSession>(workspace.Active);
                var nestedView = Assert.IsType<TextEditorView>(nestedSession.View);
                foreach (bool tick in UiScenario.Until(() => nestedSession.Code?.Server != null, "Reused server")) yield return tick;
                Assert.Same(server, nestedSession.Code!.Server);
                Assert.Null(DialogScope.Of(nestedView)?.TopDialog);
                app.Keyboard.RaiseKeyDownEvent(Key.F12.WithShift);
                foreach (bool tick in UiScenario.Until(() => workspace.DockedReferences is { HasFocus: true }, "Nested references")) yield return tick;
                Assert.Null(DialogScope.Of(nestedView)?.TopDialog);
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                foreach (bool tick in UiScenario.Until(() => nestedView.Area.CaretOffset == 1, "Nested reference jump")) yield return tick;
                app.Keyboard.RaiseKeyDownEvent(Key.F6);
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                Assert.Null(workspace.DockedReferences);
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Definition_flushes_hidden_dirty_buffer_before_request_and_jumps_to_it()
    {
        if (OperatingSystem.IsWindows()) return;
        string folder = Directory.CreateTempSubdirectory("termex-code").FullName;
        string first = Path.Combine(folder, "first.go");
        string second = Path.Combine(folder, "second.go");
        string script = Path.Combine(folder, "server.py");
        string log = Path.Combine(folder, "messages.jsonl");
        File.WriteAllText(first, "😀a\r\nb");
        File.WriteAllText(second, "use");
        File.WriteAllText(script, """
import json, sys
log, target = sys.argv[1:]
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
    with open(log, 'a', encoding='utf-8') as f: f.write(json.dumps(msg) + '\n')
    method = msg.get('method')
    if method == 'initialize': result = {'capabilities': {'textDocumentSync': 2, 'definitionProvider': True}}
    elif method == 'textDocument/definition':
        result = {'uri': target, 'range': {'start': {'line': 1, 'character': 1}, 'end': {'line': 1, 'character': 1}}}
    elif 'id' in msg: result = None
    else: continue
    data = json.dumps({'jsonrpc': '2.0', 'id': msg['id'], 'result': result}).encode()
    o.write(('Content-Length: %d\r\n\r\n' % len(data)).encode() + data)
    o.flush()
""");
        try
        {
            using var settings = JsonDocument.Parse("{}");
            var profile = new ServerProfile("go", folder, "python3", [script, log, new Uri(first).AbsoluteUri], settings.RootElement.Clone(), null);
            await using var server = new LanguageSession(profile);
            await server.StartAsync();
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, null);
            Exception? error = null;
            TextEditorSession? original = null;
            var timer = Stopwatch.StartNew();
            int phase = 0;
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                try
                {
                    if (phase == 0)
                    {
                        Assert.True(workspace.Open(first));
                        original = Assert.IsType<TextEditorSession>(workspace.Active);
                        original.Code!.Connect(server, "go");
                        var view = Assert.IsType<TextEditorView>(original.View);
                        view.Area.CaretOffset = 2;
                        app.Keyboard.RaiseKeyDownEvent(Key.X);
                        Assert.True(original.IsDirty);
                        Assert.True(workspace.Open(second));
                        var other = Assert.IsType<TextEditorSession>(workspace.Active);
                        other.Code!.Connect(server, "go");
                        app.Keyboard.RaiseKeyDownEvent(Key.F12);
                        phase = 1;
                    }
                    else if (workspace.Active == original)
                    {
                        var view = Assert.IsType<TextEditorView>(original!.View);
                        Assert.Equal(7, view.Area.CaretOffset);
                        var messages = File.ReadAllLines(log).Select(line => JsonDocument.Parse(line)).ToArray();
                        try
                        {
                            int change = Array.FindIndex(messages, m => m.RootElement.GetProperty("method").GetString() == "textDocument/didChange");
                            int definition = Array.FindIndex(messages, m => m.RootElement.GetProperty("method").GetString() == "textDocument/definition");
                            Assert.True(change >= 0 && definition > change);
                            var edit = messages[change].RootElement.GetProperty("params").GetProperty("contentChanges")[0];
                            Assert.Equal("x", edit.GetProperty("text").GetString());
                            Assert.Equal(2, edit.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32());
                        }
                        finally { foreach (var message in messages) message.Dispose(); }
                        app.RequestStop(workspace);
                        return false;
                    }
                    Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), "Timed out waiting for definition navigation.");
                }
                catch (Exception ex) { error = ex; app.RequestStop(workspace); return false; }
                return true;
            });
            app.Run(workspace);
            if (error is not null) throw error;
        }
        finally { Directory.Delete(folder, true); }
    }
}
