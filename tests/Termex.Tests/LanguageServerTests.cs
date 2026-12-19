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
}
