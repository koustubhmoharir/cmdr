using System.Drawing;
using System.Text.Json;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Termex.Tests;

public sealed class CodeContextMenuTests
{
    [Theory]
    [InlineData("Go to definition", "textDocument/definition")]
    [InlineData("Find all references", "textDocument/references")]
    public void Menu_requests_the_right_clicked_position(string title, string method)
    {
        if (OperatingSystem.IsWindows()) return;
        string folder = Directory.CreateTempSubdirectory("termex-context").FullName;
        string file = Path.Combine(folder, "main.go");
        string script = Path.Combine(folder, "server.py");
        string result = Path.Combine(folder, "request.json");
        File.WriteAllText(file, "abcdefghij");
        File.WriteAllText(Path.Combine(folder, "settings.json"), JsonSerializer.Serialize(new
        {
            languageServers = new { go = new { executable = "python3", arguments = new[] { script, result }, root = folder } }
        }));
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
    method = msg.get('method')
    if method == 'initialize': result = {'capabilities': {'definitionProvider': True, 'referencesProvider': True}}
    elif method in ('textDocument/definition', 'textDocument/references'):
        with open(sys.argv[1], 'w') as f: json.dump(msg, f)
        result = None
    elif 'id' in msg: result = None
    else: continue
    data = json.dumps({'jsonrpc':'2.0', 'id':msg['id'], 'result':result}).encode()
    o.write(('Content-Length: %d\r\n\r\n' % len(data)).encode() + data)
    o.flush()
""");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, RecentFiles.Load(Path.Combine(folder, "recent.json")));
            UiScenario.Run(app, workspace, Steps);
            IEnumerable<bool> Steps()
            {
                Assert.True(workspace.Open(file));
                var session = Assert.IsType<TextEditorSession>(workspace.Active);
                var view = Assert.IsType<TextEditorView>(session.View);
                yield return true;
                var point = view.Area.ViewportToScreen(new Point(5, 0));
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = point });
                yield return true;
                Assert.Equal(0, view.Area.CaretOffset);
                var menu = view.Area.ContextMenu!.Root!;
                Assert.Contains(menu.SubViews.OfType<MenuItem>(), i => i.Title == "Go to definition");
                Assert.Contains(menu.SubViews.OfType<MenuItem>(), i => i.Title == "Find all references");
                var item = menu.SubViews.OfType<MenuItem>().Single(i => i.Title == title);
                point = item.ViewportToScreen(new Point(1, 0));
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonPressed, ScreenPosition = point });
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonReleased, ScreenPosition = point });
                foreach (bool tick in UiScenario.Until(() => DialogScope.Of(view)?.TopDialog != null, "Trust prompt")) yield return tick;
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                foreach (bool tick in UiScenario.Until(() => File.Exists(result), "Language request")) yield return tick;
                using var request = JsonDocument.Parse(File.ReadAllText(result));
                Assert.Equal(method, request.RootElement.GetProperty("method").GetString());
                var position = request.RootElement.GetProperty("params").GetProperty("position");
                Assert.Equal(0, position.GetProperty("line").GetInt32());
                Assert.Equal(5, position.GetProperty("character").GetInt32());
            }
        }
        finally { Directory.Delete(folder, true); }
    }
}
