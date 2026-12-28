using System.Text.Json;
using Termex.Lsp;

namespace Termex.Tests;

public sealed class LanguageServerTests
{
    [Fact]
    public async Task InitializeConcurrentRequestsCancellationAndShutdown()
    {
        if (OperatingSystem.IsWindows()) return; // The fixture uses the system Python executable.
        string directory = Path.Combine(Path.GetTempPath(), "termex-lsp-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        string script = Path.Combine(directory, "server.py");
        string exited = Path.Combine(directory, "exited");
        await File.WriteAllTextAsync(script, """
import sys, json
out = sys.stdout.buffer
inp = sys.stdin.buffer
def send(message):
    data = json.dumps(message).encode()
    out.write(('Content-Length: %d\r\n\r\n' % len(data)).encode() + data)
    out.flush()
def read():
    headers = {}
    while True:
        line = inp.readline()
        if not line: return None
        if line == b'\r\n': break
        k,v = line.decode().split(':', 1)
        headers[k.lower()] = v.strip()
    return json.loads(inp.read(int(headers['content-length'])))
held = []
while True:
    m = read()
    if m is None: break
    method = m.get('method')
    if method == 'initialize':
        assert m['params']['capabilities']['general']['positionEncodings'] == ['utf-16']
        send({'jsonrpc':'2.0','id':m['id'],'result':{'capabilities':{'positionEncoding':'utf-16','definitionProvider':True}}})
    elif method == 'initialized':
        send({'jsonrpc':'2.0','id':'config','method':'workspace/configuration','params':{'items':[{'section':'example'}]}})
    elif m.get('id') == 'config':
        assert m['result'] == [42]
    elif method == 'test/echo':
        held.append(m)
        if len(held) == 2:
            for item in reversed(held): send({'jsonrpc':'2.0','id':item['id'],'result':item['params']})
    elif method == 'shutdown':
        send({'jsonrpc':'2.0','id':m['id'],'result':None})
    elif method == 'exit':
        open(sys.argv[1], 'w').write('exited')
        break
""");
        try
        {
            var server = new LanguageServer("python3", [script, exited], directory, JsonSerializer.SerializeToElement(new { example = 42 }));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await server.StartAsync(timeout.Token);
            Assert.True(server.IsRunning);
            Assert.True(server.Capabilities.GetProperty("definitionProvider").GetBoolean());
            var first = server.RequestAsync("test/echo", new { value = 1 }, timeout.Token);
            var second = server.RequestAsync("test/echo", new { value = 2 }, timeout.Token);
            Assert.Equal(1, (await first).GetProperty("value").GetInt32());
            Assert.Equal(2, (await second).GetProperty("value").GetInt32());
            using var cancel = new CancellationTokenSource();
            var waiting = server.RequestAsync("test/wait", new { }, cancel.Token);
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
            await server.DisposeAsync();
            Assert.True(File.Exists(exited));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task ServerOfRootRunsAsTheUser()
    {
        // Runs only as root by sudo, so an ordinary test run returns here.
        if (!OperatingSystem.IsLinux() || !Environment.IsPrivilegedProcess || Environment.GetEnvironmentVariable("SUDO_UID") is not { } uid) return;
        string directory = Path.Combine(Path.GetTempPath(), "termex-user-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        File.SetUnixFileMode(directory, (UnixFileMode)0x1FF);
        string script = Path.Combine(directory, "server.py");
        await File.WriteAllTextAsync(script, """
import sys, json, os
out, inp = sys.stdout.buffer, sys.stdin.buffer
while True:
    size = 0
    while True:
        line = inp.readline()
        if not line: sys.exit()
        if line == b'\r\n': break
        if line.lower().startswith(b'content-length'): size = int(line.split(b':')[1])
    m = json.loads(inp.read(size))
    if m.get('method') == 'initialize':
        seen = {'uid': os.getuid(), 'gid': os.getgid(), 'home': os.environ['HOME'], 'user': os.environ['USER'], 'named': 'processId' in m['params'], 'process': m['params'].get('processId')}
        json.dump(seen, open('seen', 'w'))
    if 'id' in m:
        data = json.dumps({'jsonrpc':'2.0','id':m['id'],'result':{'capabilities':{}}}).encode()
        out.write(b'Content-Length: %d\r\n\r\n' % len(data) + data); out.flush()
    if m.get('method') == 'exit': break
""");
        try
        {
            var user = LanguageController.UserFor(directory);
            Assert.NotNull(user);
            await using (var server = new LanguageServer("python3", [script], directory, default, user))
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await server.StartAsync(timeout.Token);
            }

            var seen = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(directory, "seen"))).RootElement;
            Assert.Equal(uid, seen.GetProperty("uid").GetInt32().ToString());
            Assert.NotEqual(0, seen.GetProperty("gid").GetInt32());
            Assert.Equal(user.Home, seen.GetProperty("home").GetString());
            Assert.Equal(user.Name, seen.GetProperty("user").GetString());
            // The server could not signal this process and would take it for ended.
            Assert.True(seen.GetProperty("named").GetBoolean());
            Assert.Equal(JsonValueKind.Null, seen.GetProperty("process").ValueKind);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void ToolsFolderIsInTheUsersReach()
    {
        string home = Path.GetTempPath();
        string own = Path.Combine(home, ".local", "share", "termex", "tools");
        string elsewhere = Path.Combine(Path.GetPathRoot(home)!, "root", "termex", "settings.json");
        Assert.Equal(own, LanguageController.ToolsFolder(elsewhere, home));
        Assert.Null(LanguageController.ToolsFolder(Path.Combine(home, "data", "termex", "settings.json"), home));
        Assert.Null(LanguageController.ToolsFolder(elsewhere, null));
        Assert.Null(LanguageController.ToolsFolder(null, home));
        Assert.Null(LanguageController.ToolsFolder(elsewhere, Path.Combine(home, "missing-" + Guid.NewGuid())));
    }

    [Theory]
    [InlineData("ready")]
    [InlineData("disconnect")]
    [InlineData("other")]
    [InlineData("loose")]
    public async Task ProjectInitializationReadiness(string mode)
    {
        if (OperatingSystem.IsWindows()) return;
        string directory = Path.Combine(Path.GetTempPath(), "termex-ready-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        string script = Path.Combine(directory, "server.py");
        if (mode != "loose") await File.WriteAllTextAsync(Path.Combine(directory, "test.csproj"), "<Project />");
        await File.WriteAllTextAsync(script, """
import sys, json, os, time
out, inp = sys.stdout.buffer, sys.stdin.buffer
root = os.getcwd()
mode = sys.argv[2]
def send(m):
    data = json.dumps(m).encode()
    out.write(('Content-Length: %d\r\n\r\n' % len(data)).encode() + data)
    out.flush()
def read():
    headers = {}
    while True:
        line = inp.readline()
        if not line: return None
        if line == b'\r\n': break
        k, v = line.decode().split(':', 1)
        headers[k.lower()] = v.strip()
    return json.loads(inp.read(int(headers['content-length'])))
while True:
    m = read()
    if m is None: break
    method = m.get('method')
    if method == 'initialize':
        name = 'OtherServer' if mode == 'other' else 'CSharpVisualBasicLanguageServerFactory'
        result = {'capabilities':{'definitionProvider':True},'serverInfo':{'name':name}}
        if mode != 'other': result['_roslyn_processId'] = os.getpid()
        send({'jsonrpc':'2.0','id':m['id'],'result':result})
    elif method == 'initialized':
        if mode not in ('other', 'loose'): send({'jsonrpc':'2.0','id':'config','method':'workspace/configuration','params':{'items':[{'section':'example'}]}})
    elif m.get('id') == 'config':
        assert m['result'] == [42]
        open(os.path.join(root, 'configured'), 'w').close()
        if mode == 'disconnect': break
        while not os.path.exists(os.path.join(root, 'release')): time.sleep(0.01)
        send({'jsonrpc':'2.0','method':'workspace/projectInitializationComplete','params':{}})
    elif method == 'textDocument/definition':
        send({'jsonrpc':'2.0','id':m['id'],'result':{'uri':'file:///definition.cs','range':{'start':{'line':0,'character':0},'end':{'line':0,'character':1}}}})
    elif method == 'shutdown': send({'jsonrpc':'2.0','id':m['id'],'result':None})
    elif method == 'exit': break
""");
        var profile = new ServerProfile("csharp", directory, "python3", [script, "--autoLoadProjects", mode],
            JsonSerializer.SerializeToElement(new { example = 42 }), null);
        try
        {
            await using var session = new LanguageSession(profile);
            Task start = session.StartAsync();
            if (mode is not ("other" or "loose"))
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                while (!File.Exists(Path.Combine(directory, "configured")))
                    await Task.Delay(10, timeout.Token);
                if (mode == "disconnect")
                {
                    await Assert.ThrowsAnyAsync<Exception>(async () => await start.WaitAsync(TimeSpan.FromSeconds(5)));
                    Assert.True(start.IsFaulted || start.IsCanceled);
                    return;
                }
                Assert.False(start.IsCompleted);
                Assert.False(session.Running);
                await File.WriteAllTextAsync(Path.Combine(directory, "release"), "");
            }
            await start.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(session.Running);
            using var requestTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var definition = await session.Request(Feature.Definition, "file:///test.cs", new Position(0, 0), requestTimeout.Token);
            Assert.Equal("file:///definition.cs", definition.GetProperty("uri").GetString());
        }
        finally { Directory.Delete(directory, true); }
    }
}
