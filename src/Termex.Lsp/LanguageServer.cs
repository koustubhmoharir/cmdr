using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Termex.Lsp;

public sealed class LanguageServer : IAsyncDisposable
{
    private readonly string executable, root;
    private readonly string[] arguments;
    private readonly JsonElement settings;
    private readonly ServerUser? user;
    private readonly SemaphoreSlim writer = new(1, 1);
    private readonly object gate = new();
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> pending = new();
    private Process? process;
    private Task? start, reader;
    private long nextId;
    private readonly TaskCompletionSource<bool> projectReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal Task<bool> ProjectReady => projectReady.Task;
    internal bool IsRoslyn { get; private set; }
    private volatile bool disposed, initialized, failed;
    private string lastError = "";
    public string LastError => lastError;
    internal event Action? Disconnected;
    public bool IsRunning => initialized && process is { HasExited: false };
    public JsonElement Capabilities { get; private set; }

    /// <param name="executable">The full path of the server.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="root">The project folder.</param>
    /// <param name="settings">The settings the server is given.</param>
    /// <param name="user">The user to run it as, or null for the user of this process.</param>
    public LanguageServer(string executable, string[] arguments, string root, JsonElement settings, ServerUser? user = null)
    {
        this.user = user;
        this.executable = executable;
        this.arguments = arguments;
        this.root = Path.GetFullPath(root);
        this.settings = settings.ValueKind == JsonValueKind.Undefined ? JsonSerializer.SerializeToElement(new { }) : settings.Clone();
    }

    public Task StartAsync(CancellationToken token)
    {
        lock (gate) { ObjectDisposedException.ThrowIf(disposed, this); return start ??= StartCoreAsync(token); }
    }
    private async Task StartCoreAsync(CancellationToken token)
    {
        try
        {
            var info = new ProcessStartInfo(executable)
            {
                WorkingDirectory = root,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var arg in arguments) info.ArgumentList.Add(arg);
            user?.Apply(info);
            process = Process.Start(info) ?? throw new InvalidOperationException("Could not start language server.");
            _ = DrainErrorAsync(process);
            reader = ReadAsync(new BufferedStream(process.StandardOutput.BaseStream));
            var uri = RootUri;
            var result = await RequestAsync("initialize", new
            {
                // Servers watch this process and exit when they cannot signal it. Another user may not signal it, so it is not named then. Such a
                // server ends when its input closes.
                processId = user == null ? Environment.ProcessId : (int?)null,
                rootUri = uri,
                workspaceFolders = new[] { new { uri, name = Path.GetFileName(root) } },
                capabilities = new
                {
                    general = new { positionEncodings = new[] { "utf-16" } },
                    workspace = new { configuration = true, workspaceFolders = true },
                    window = new { workDoneProgress = true },
                    textDocument = new
                    {
                        definition = new { linkSupport = true },
                        references = new { },
                        documentSymbol = new { hierarchicalDocumentSymbolSupport = true },
                        foldingRange = new { lineFoldingOnly = true },
                        completion = new { completionItem = new
                        {
                            snippetSupport = false,
                            documentationFormat = new[] { "plaintext", "markdown" },
                            labelDetailsSupport = true,
                            resolveSupport = new { properties = new[] { "additionalTextEdits", "detail", "documentation" } }
                        } }
                    }
                },
                initializationOptions = settings
            }, token);
            IsRoslyn = result.Field("_roslyn_processId").ValueKind == JsonValueKind.Number;
            Capabilities = result.GetProperty("capabilities").Clone();
            if (Capabilities.TryGetProperty("positionEncoding", out var encoding) && encoding.GetString() is string value && value != "utf-16") throw new InvalidOperationException("Server selected unsupported position encoding: " + value);
            await NotifyAsync("initialized", new { });
            if (disposed || failed) throw new InvalidOperationException("Server stopped during initialization.");
            initialized = true;
        }
        catch (Exception ex)
        {
            lastError = ex.Message;
            Kill();
            throw;
        }
    }
    public async Task<JsonElement> RequestAsync(string method, object parameters, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var id = Interlocked.Increment(ref nextId);
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id] = completion;
        try
        {
            await SendAsync(new { jsonrpc = "2.0", id, method, @params = parameters }, token);
            using var registration = token.Register(() =>
            {
                if (!pending.TryRemove(id, out var request)) return;
                request.TrySetCanceled(token);
                _ = CancelAsync(id);
            });
            return await completion.Task;
        }
        finally { pending.TryRemove(id, out _); }
    }
    private async Task CancelAsync(long id) { try { await NotifyAsync("$/cancelRequest", new { id }); } catch { } }
    public Task NotifyAsync(string method, object parameters) => SendAsync(new { jsonrpc = "2.0", method, @params = parameters }, CancellationToken.None);
    private async Task SendAsync(object message, CancellationToken token)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        var header = Encoding.ASCII.GetBytes($"Content-Length: {bytes.Length}\r\n\r\n");
        await writer.WaitAsync(token);
        try
        {
            if (failed) throw new InvalidOperationException("Language server transport has failed.");
            var stream = process?.StandardInput.BaseStream
                ?? throw new InvalidOperationException("Server is not running.");
            // A cancelled request must never leave half a frame in the pipe.
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await stream.WriteAsync(header, deadline.Token);
            await stream.WriteAsync(bytes, deadline.Token);
            await stream.FlushAsync(deadline.Token);
        }
        catch { Kill(); throw; }
        finally { writer.Release(); }
    }

    private static async Task<int> ReadLength(Stream stream)
    {
        var header = new List<byte>();
        var one = new byte[1];
        while (true)
        {
            if (await stream.ReadAsync(one) == 0) throw new EndOfStreamException("Language server closed its output.");
            header.Add(one[0]);
            if (header.Count > 8192) throw new InvalidDataException("LSP header too long.");
            if (header is [.., 13, 10, 13, 10]) break;
        }
        foreach (var line in Encoding.ASCII.GetString(header.ToArray()).Split("\r\n"))
        {
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(line.AsSpan(15), out int length) && length is >= 0 and <= 64 * 1024 * 1024)
                return length;
        }
        throw new InvalidDataException("Invalid LSP content length.");
    }

    private async Task ReadAsync(Stream stream)
    {
        try
        {
            while (true)
            {
                var body = new byte[await ReadLength(stream)];
                await stream.ReadExactlyAsync(body);
                using var document = JsonDocument.Parse(body);
                Dispatch(document.RootElement);
            }
        }
        catch (Exception ex)
        {
            failed = true;
            projectReady.TrySetResult(false);
            initialized = false;
            if (!disposed)
            {
                lastError = ex.Message;
                Kill();
                Disconnected?.Invoke();
            }
            foreach (var entry in pending)
                if (pending.TryRemove(entry.Key, out var request)) request.TrySetException(ex);
        }
    }

    private void Dispatch(JsonElement message)
    {
        if (!message.TryGetProperty("id", out var id))
        {
            if (message.Field("method") is { ValueKind: JsonValueKind.String } notification
                && notification.GetString() == "workspace/projectInitializationComplete")
                projectReady.TrySetResult(true);
            return;
        }
        if (message.TryGetProperty("method", out var method))
        {
            _ = RespondAsync(id.Clone(), method.GetString()!, message.TryGetProperty("params", out var args) ? args.Clone() : default);
            return;
        }
        if (id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out var number)
            || !pending.TryRemove(number, out var request)) return;
        if (message.TryGetProperty("error", out var error))
            request.TrySetException(new InvalidOperationException(error.ToString()));
        else if (message.TryGetProperty("result", out var result))
            request.TrySetResult(result.Clone());
        else request.TrySetException(new InvalidDataException("Missing JSON-RPC result."));
    }

    private async Task RespondAsync(JsonElement id, string method, JsonElement parameters)
    {
        try
        {
            object? result;
            switch (method)
            {
                case "workspace/configuration":
                    var items = parameters.Field("items");
                    result = items.ValueKind == JsonValueKind.Array
                        ? items.EnumerateArray().Select(Configuration).ToArray() : Array.Empty<object?>();
                    break;
                case "workspace/workspaceFolders":
                    result = new[] { new { uri = RootUri, name = Path.GetFileName(root) } };
                    break;
                case "window/workDoneProgress/create":
                    result = null;
                    break;
                case "workspace/applyEdit":
                    result = new { applied = false, failureReason = "Workspace edits are not supported." };
                    break;
                default:
                    var error = new { code = -32601, message = "Method not found" };
                    await SendAsync(new { jsonrpc = "2.0", id, error }, CancellationToken.None);
                    return;
            }
            await SendAsync(new { jsonrpc = "2.0", id, result }, CancellationToken.None);
        }
        catch (Exception ex) { if (!disposed) lastError = ex.Message; }
    }

    private string RootUri => new Uri(root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar).AbsoluteUri;

    private object? Configuration(JsonElement item)
    {
        var value = settings;
        if (item.Field("section") is { ValueKind: JsonValueKind.String } section)
        {
            foreach (var part in section.GetString()!.Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
                value = value.Field(part);
                if (value.ValueKind == JsonValueKind.Undefined) return null;
            }
        }
        return value;
    }

    private async Task DrainErrorAsync(Process child)
    {
        var buffer = new char[1024];
        try
        {
            int n;
            while ((n = await child.StandardError.ReadAsync(buffer)) > 0)
            {
                var text = lastError + new string(buffer, 0, n);
                lastError = text.Length > 8192 ? text[^8192..] : text;
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        { if (!disposed) lastError = ex.Message; }
    }

    private void Kill()
    {
        try { if (process is { HasExited: false }) process.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
        { lastError = ex.Message; }
    }

    public async ValueTask DisposeAsync()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            projectReady.TrySetResult(false);
        }
        if (IsRunning)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                await RequestAsync("shutdown", null!, timeout.Token).WaitAsync(timeout.Token);
                await NotifyAsync("exit", null!).WaitAsync(timeout.Token);
                if (process != null) await process.WaitForExitAsync(timeout.Token);
            }
            catch (Exception ex) { lastError = ex.Message; }
        }
        initialized = false;
        Kill();
        if (start != null) await Task.WhenAny(start, Task.Delay(500));
        if (reader != null) await Task.WhenAny(reader, Task.Delay(500));
        process?.Dispose();
    }
}
