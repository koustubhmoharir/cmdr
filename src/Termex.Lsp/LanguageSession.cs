using System.Text.Json;

namespace Termex.Lsp;

public readonly record struct Position(int Line, int Character)
{
    internal object Wire => new { line = Line, character = Character };
}

public sealed record Change(Position Start, Position End, string Text);

public enum Feature { Definition, References, Outline, Completion, Resolve, Folds }

/// <summary>
/// One project. The UI thread enqueues immutable edits and requests in document order.
/// Only writing a request is ordered against later edits. A slow reply never blocks typing.
/// </summary>
/// <param name="profile">The server and its project.</param>
/// <param name="user">The user to run the server as, or null for the user of this process.</param>
public sealed class LanguageSession(ServerProfile profile, ServerUser? user = null) : IAsyncDisposable
{
    private readonly LanguageServer _server = new(profile.Executable, profile.Arguments, profile.Root, profile.Settings, user);
    private Task _written = Task.CompletedTask;
    private readonly CancellationTokenSource _lifetime = new();
    public ServerProfile Profile => profile;
    public event Action? Disconnected
    {
        add => _server.Disconnected += value;
        remove => _server.Disconnected -= value;
    }
    private volatile bool _ready;
    public bool Running => _ready && _server.IsRunning && !_written.IsFaulted;
    public string Error => _written.Exception?.GetBaseException().Message ?? _server.LastError;
    private JsonElement Sync => _server.Capabilities.Field("textDocumentSync");
    public bool Incremental => (Sync.ValueKind == JsonValueKind.Number ? Sync : Sync.Field("change")).ToString() == "2";

    public async Task StartAsync()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        await _server.StartAsync(timeout.Token).ConfigureAwait(false);
        if (profile.ExplicitRoslyn && _server.IsRoslyn && profile.Solution is not null)
            await _server.NotifyAsync("solution/open", new { solution = new Uri(profile.Solution).AbsoluteUri }).ConfigureAwait(false);
        // Roslyn answers initialize before loading the solution. A loose file has no
        // project to load, so in that case there is no completion notification.
        if ((profile.ExplicitRoslyn || profile.AutoLoadsCSharpProjects && Directory.EnumerateFiles(profile.Root)
            .Any(path => Path.GetExtension(path).ToLowerInvariant() is ".csproj" or ".sln" or ".slnx")) && _server.IsRoslyn)
        {
            bool loaded;
            try
            {
                loaded = await _server.ProjectReady.WaitAsync(TimeSpan.FromMinutes(3), _lifetime.Token).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                throw new TimeoutException("C# projects did not finish loading within 3 minutes. Check the project root and try again.");
            }
            if (!loaded) throw new InvalidOperationException("Language server disconnected while loading C# projects.");
        }
        _ready = true;
    }

    public bool Supports(Feature feature)
    {
        JsonElement capability = _server.Capabilities.Field(feature switch
        {
            Feature.Definition => "definitionProvider",
            Feature.References => "referencesProvider",
            Feature.Outline => "documentSymbolProvider",
            Feature.Folds => "foldingRangeProvider",
            _ => "completionProvider"
        });
        return feature == Feature.Resolve
            ? capability.Field("resolveProvider").ValueKind == JsonValueKind.True
            : capability.ValueKind is JsonValueKind.True or JsonValueKind.Object;
    }

    public bool IsTrigger(string text)
    {
        var triggers = _server.Capabilities.Field("completionProvider").Field("triggerCharacters");
        return triggers.ValueKind == JsonValueKind.Array && triggers.EnumerateArray().Any(t => t.GetString() == text);
    }

    private void Enqueue(Func<Task> write)
    {
        Task previous = _written;
        _written = Task.Run(async () =>
        {
            await previous.ConfigureAwait(false);
            _lifetime.Token.ThrowIfCancellationRequested();
            await write().ConfigureAwait(false);
        });
    }

    public void Open(string uri, string languageId, Func<string> snapshot) =>
        Enqueue(() => _server.NotifyAsync("textDocument/didOpen", new
        {
            textDocument = new { uri, languageId, version = 1, text = snapshot() }
        }));

    public void Changed(string uri, int version, Change[] changes, Func<string> snapshot)
    {
        bool incremental = Incremental;
        Enqueue(() => _server.NotifyAsync("textDocument/didChange", new
        {
            textDocument = new { uri, version },
            contentChanges = incremental
                ? changes.Select(c => (object)new { range = new { start = c.Start.Wire, end = c.End.Wire }, text = c.Text }).ToArray()
                : [new { text = snapshot() }]
        }));
    }

    public void Saved(string uri, Func<string> snapshot)
    {
        var save = Sync.Field("save");
        if (save.ValueKind is not (JsonValueKind.True or JsonValueKind.Object)) return;
        bool include = save.Field("includeText").ValueKind == JsonValueKind.True;
        Enqueue(() => _server.NotifyAsync("textDocument/didSave", include
            ? new { textDocument = new { uri }, text = snapshot() }
            : new { textDocument = new { uri } }));
    }

    public void Close(string uri) =>
        Enqueue(() => _server.NotifyAsync("textDocument/didClose", new { textDocument = new { uri } }));

    public Task<JsonElement> Request(Feature feature, string uri, Position caret, CancellationToken token,
        bool includeDeclaration = false, JsonElement item = default, string? trigger = null)
    {
        if (!Supports(feature)) return Task.FromException<JsonElement>(new NotSupportedException($"Server does not support {feature}."));
        var textDocument = new { uri };
        object position = caret.Wire;
        (string method, object parameters) = feature switch
        {
            Feature.Definition => ("textDocument/definition", (object)new { textDocument, position }),
            Feature.References => ("textDocument/references", new { textDocument, position, context = new { includeDeclaration } }),
            Feature.Outline => ("textDocument/documentSymbol", new { textDocument }),
            Feature.Folds => ("textDocument/foldingRange", new { textDocument }),
            Feature.Completion => ("textDocument/completion", new
            {
                textDocument, position,
                context = trigger is null ? (object)new { triggerKind = 1 } : new { triggerKind = 2, triggerCharacter = trigger }
            }),
            Feature.Resolve => ("completionItem/resolve", item),
            _ => throw new ArgumentOutOfRangeException(nameof(feature))
        };
        Task<JsonElement>? reply = null;
        Enqueue(() =>
        {
            // RequestAsync joins the transport's write queue before it first yields.
            reply = _server.RequestAsync(method, parameters, token);
            return Task.CompletedTask;
        });
        return AwaitReply(_written);

        async Task<JsonElement> AwaitReply(Task sent)
        {
            await sent.ConfigureAwait(false);
            return await reply!.ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try { await _written.WaitAsync(TimeSpan.FromMilliseconds(300)).ConfigureAwait(false); }
        catch (TimeoutException) { }
        catch (Exception) when (_written.IsFaulted || _written.IsCanceled) { }
        _lifetime.Cancel();
        await _server.DisposeAsync().ConfigureAwait(false);
    }
}

internal static class JsonFields
{
    internal static JsonElement Field(this JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var field) ? field : default;
}
