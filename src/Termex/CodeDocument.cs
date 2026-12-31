using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Shared.Tui;
using Termex.Lsp;
using Terminal.Gui.Editor.Document;
using Terminal.Gui.Input;
using Terminal.Gui.Views;
using Position = Termex.Lsp.Position;

namespace Termex;

/// <summary>One live Text buffer, including when its tab is hidden. All methods except Receive run on the UI thread.</summary>
internal sealed class CodeDocument : IDisposable
{
    private readonly LanguageController _owner;
    private readonly string _uri;
    private readonly CodeCompletion _completion;
    private readonly List<Change> _changes = [];
    private readonly CodeFolds _folds;
    private CancellationTokenSource? _request;
    private CancellationTokenSource? _details;
    private (JsonElement Item, JsonElement Result)? _resolved;
    private CancellationTokenSource? _refresh;
    private bool _disposed, _dirty, _flushScheduled;
    private int _version, _typing, _foldUpdate;
    private int? _contextOffset;
    private readonly Line _contextSeparator;
    private readonly MenuItem _definitionItem, _referencesItem;
    private string? _typed;
    private Position _start, _end;
    private TextArea Area => Editor.Editor.Area;
    private TextDocument Buffer => Area.Document!;
    private Workspace Host => _owner.Workspace;
    internal TextEditorSession Editor { get; }
    internal LanguageSession? Server { get; private set; }
    internal string? RootOverride { get; set; }
    internal int Interaction => _typing;
    internal bool CompletionVisible => _completion.Visible;
    internal bool Active => !_disposed && Host.Active == Editor;
    private bool Focused => Active && Area.HasFocus && Host.App.TopRunnableView == Host &&
        DialogScope.Of(Editor.View)?.HasOpenDialog != true;

    internal CodeDocument(LanguageController owner, TextEditorSession editor)
    {
        _owner = owner;
        Editor = editor;
        _uri = new Uri(editor.Path).AbsoluteUri;
        _completion = new CodeCompletion(Area, editor.View);
        _completion.SelectionChanged += RequestDetails;
        _completion.Dismissed += CancelDetails;
        _contextSeparator = new Line();
        _definitionItem = new MenuItem("Go to definition", Key.F12, () => RunContext(Feature.Definition));
        _referencesItem = new MenuItem("Find all references", Key.F12.WithShift, () => RunContext(Feature.References));
        Area.ContextMenu!.Root!.Add(_contextSeparator, _definitionItem, _referencesItem);
        Host.App.Mouse.MouseEvent += ContextMouse;
        _folds = new CodeFolds(Area);
        _folds.UpdateLocal(Editor.Path);
        Buffer.Changing += Changing;
        Buffer.Changed += Changed;
        Area.CaretChanged += Moved;
        Area.HasFocusChanged += (_, _) => { if (!Area.HasFocus) _completion.Dismiss(); };
    }

    private void RunContext(Feature feature)
    {
        // Let the editor dismiss its popover before a project trust dialog takes focus.
        int? offset = _contextOffset;
        long revision = Editor.Revision;
        Host.App.AddTimeout(TimeSpan.FromMilliseconds(1), () =>
        {
            if (!_disposed && Active && Editor.Revision == revision) Run(feature, offset: offset);
            return false;
        });
    }

    // As in Dbx's QueryEditor, use the pinned editor's hit test for gutters, tabs and wide glyphs.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "MousePositionToOffset")]
    private static extern int MouseOffset(Terminal.Gui.Editor.Editor editor, System.Drawing.Point position);

    private void ContextMouse(object? sender, Mouse mouse)
    {
        if (Active && mouse.Flags.HasFlag(MouseFlags.RightButtonClicked) && mouse.View == Area)
            _contextOffset = MouseOffset(Area, Area.ScreenToViewport(mouse.ScreenPosition));
    }

    private Position At(int offset)
    {
        var point = Buffer.GetLocation(offset);
        return new(point.Line - 1, point.Column - 1);
    }

    private Func<string> Snapshot()
    {
        var source = Buffer.CreateSnapshot();
        return () => source.Text;
    }

    internal void Connect(LanguageSession server, string language)
    {
        Server = server;
        _version = 1;
        server.Open(_uri, language, Snapshot());
        _owner.Edited();
        ScheduleFolds();
    }

    internal void Disconnect()
    {
        Cancel();
        _refresh?.Cancel();
        _foldUpdate++;
        _folds.UpdateLocal(Editor.Path);
        if (Server is { Running: true } server) server.Close(_uri);
        Server = null;
        _dirty = false;
        _changes.Clear();
        _owner.Edited();
    }

    private void Changing(object? sender, DocumentChangeEventArgs e)
    {
        if (Server is not { Running: true, Incremental: true }) return;
        _start = At(e.Offset);
        _end = At(e.Offset + e.RemovalLength);
    }

    private void Changed(object? sender, DocumentChangeEventArgs e)
    {
        var typed = _typed;
        _typed = null;
        Cancel();
        ScheduleFolds();
        if (Server is not { Running: true } server) return;
        _owner.Edited();
        _dirty = true;
        if (server.Incremental) _changes.Add(new(_start, _end, e.InsertedText.Text));
        if (!_flushScheduled)
        {
            _flushScheduled = true;
            Host.App.AddTimeout(TimeSpan.FromMilliseconds(70), () =>
            {
                _flushScheduled = false;
                if (!_disposed) Flush();
                return false;
            });
        }
        if (typed is null || e.InsertionLength != typed.Length || e.InsertedText.Text != typed || e.RemovalLength != 0 || !server.Supports(Feature.Completion)) return;
        bool trigger = server.IsTrigger(typed);
        if (!trigger && typed != "_" && !Rune.IsLetterOrDigit(Rune.GetRuneAt(typed, 0))) return;
        int ticket = ++_typing;
        int expected = e.Offset + e.InsertionLength;
        Host.App.AddTimeout(TimeSpan.FromMilliseconds(trigger ? 35 : 175), () =>
        {
            if (Focused && ticket == _typing && Area.CaretOffset == expected && Server == server && server.Running)
                Run(Feature.Completion, automatic: true, trigger: trigger ? typed : null);
            return false;
        });
    }

    internal void Flush()
    {
        if (!_dirty || Server is not { Running: true } server) return;
        server.Changed(_uri, ++_version, _changes.ToArray(), Snapshot());
        _changes.Clear();
        _dirty = false;
    }

    internal void Saved()
    {
        Flush();
        if (Server is { Running: true } server) server.Saved(_uri, Snapshot());
    }

    private void Moved(object? sender, EventArgs e)
    {
        _completion.Dismiss();
        if (_request != null) Cancel();
        Reveal(At(Area.CaretOffset).Line + 1);
    }

    internal void Reveal(int line) => _folds.Reveal(line);
    internal void CancelPendingFolds() => _folds.CancelPending();
    internal int[] CaptureFoldLines() => _folds.CaptureLines();
    internal void RestoreFoldLines(int[] lines) => _folds.RestoreLines(lines);

    internal IReadOnlyList<PaletteCommand> Commands =>
    [
        new("Go to definition", () => Run(Feature.Definition), "F12"),
        new("Find references", () => Run(Feature.References), "⇧F12"),
        new("Find references including declaration", () => Run(Feature.References, include: true)),
        new("Reopen last references", () => _owner.Reopen(this)),
        new("Complete", () => Run(Feature.Completion), "^Space"),
        new("Document outline", () => Run(Feature.Outline), "Alt+O"),
        new("Toggle fold", ToggleFold, "Alt+Z"),
        new("Toggle all folds", _folds.ToggleAll, "Alt+0"),
        new("Expand all folds", _folds.ExpandAll),
        new("Back", () => Host.History(false), "Alt+Left"),
        new("Forward", () => Host.History(true), "Alt+Right"),
        new("Language server", () => _owner.Manage(this)),
        .. TextEditorHints.Commands(Editor.Editor.CopyFilePath, Editor.Editor.ChooseLanguage)
    ];

    internal bool HandleKey(Key key)
    {
        if (!Focused) return false;
        _contextOffset = null;
        Editor.Editor.Status.ClearMessage();
        _typed = null;
        if (_completion.HandleKey(key)) return true;
        if (key == Key.Esc && _owner.CancelInstall(this)) { Cancel(); return true; }
        if (key == Key.Esc && _request != null) { Cancel(); return true; }
        if (key == Key.Z.WithAlt) ToggleFold();
        else if (key == Key.D0.WithAlt) _folds.ToggleAll();
        else if (key == Key.F12) Run(Feature.Definition);
        else if (key == Key.F12.WithShift) Run(Feature.References);
        else if (key == Key.O.WithAlt) Run(Feature.Outline);
        else if (key == Key.Space.WithCtrl) Run(Feature.Completion);
        else if (key == Key.CursorLeft.WithAlt) Host.History(false);
        else if (key == Key.CursorRight.WithAlt) Host.History(true);
        else
        {
            Cancel();
            if (!key.IsCtrl && !key.IsAlt && !Rune.IsControl(key.AsRune) && !Area.HasSelection && !Area.HasMultipleCarets)
                _typed = key.AsRune.ToString();
            return false;
        }
        return true;
    }

    private void ToggleFold() { if (!_folds.Toggle()) Message("No folding region here."); }

    internal void Cancel()
    {
        _typing++;
        _resolved = null;
        if (_request != null)
        {
            _request.Cancel();
            _request.Dispose();
            _request = null;
            Editor.Editor.Status.ClearMessage();
        }
        _completion.Dismiss();
    }

    internal void Message(string text, bool error = false) =>
        Editor.Editor.Status.ShowMessage(text.ReplaceLineEndings(" "), error);

    internal void Start() => _owner.Use(this, () => { if (Active) Message("Language server connected."); });

    internal void Run(Feature feature, bool include = false, bool automatic = false, string? trigger = null, JsonElement item = default, int? offset = null)
    {
        Cancel();
        if (!Active || (feature is Feature.Completion or Feature.Resolve && (Area.HasMultipleCarets || Area.HasSelection))) return;
        _owner.ClearFailedServer(this);
        var request = new CancellationTokenSource();
        _request = request;
        int caret = Area.CaretOffset;
        int position = offset ?? caret;
        long revision = Editor.Revision;
        if (!automatic) Message("Requesting " + feature.ToString().ToLowerInvariant() + "…");
        _owner.Use(this, () =>
        {
            if (_request != request || Server is not { } server) return;
            if (!Active || caret != Area.CaretOffset || Editor.Revision != revision) { Cancel(); return; }
            request.CancelAfter(TimeSpan.FromSeconds(45));
            _owner.Flush(server);
            long epoch = _owner.Epoch;
            var at = At(position);
            var response = server.Request(feature, _uri, at, request.Token, include, item, trigger);
            _ = Receive(response, (result, error) =>
            {
                if (_request != request) return;
                Cancel();
                if (!Focused || Server != server || caret != Area.CaretOffset || revision != Editor.Revision) return;
                if (epoch != _owner.Epoch) { if (!automatic) Message("Files changed. Repeat the command."); return; }
                if (error != null) { if (!automatic) Message(error.Message, true); return; }
                try { Present(feature, result, automatic, include, at); }
                catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or JsonException or FormatException)
                { Message(ex.Message, true); }
            });
        });
    }

    private async Task Receive(Task<JsonElement> response, Action<JsonElement, Exception?> done)
    {
        JsonElement result = default;
        Exception? error = null;
        try { result = await response.ConfigureAwait(false); }
        catch (Exception ex) { error = ex; }
        _owner.Post(() => { if (!_disposed) done(result, error); });
    }

    private void CancelDetails()
    {
        _details?.Cancel();
        _details?.Dispose();
        _details = null;
    }

    // Resolving documentation must never dismiss the popup or apply edits. Only
    // acceptance may use the returned edits, and only for that exact item.
    private void RequestDetails(JsonElement item)
    {
        CancelDetails();
        _resolved = null;
        if (Server is not { Running: true } server || !server.Supports(Feature.Resolve)) return;
        if (item.TryGetProperty("documentation", out var docs) && docs.ValueKind != JsonValueKind.Null &&
            item.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String) return;

        long epoch = _owner.Epoch;
        var pending = _details = new CancellationTokenSource();
        Host.App.AddTimeout(TimeSpan.FromMilliseconds(180), () =>
        {
            if (_details != pending || !Focused || Server != server || epoch != _owner.Epoch) return false;
            pending.CancelAfter(TimeSpan.FromSeconds(5));
            _ = Receive(server.Request(Feature.Resolve, _uri, default, pending.Token, item: item), (result, error) =>
            {
                if (_details != pending) return;
                _details = null;
                pending.Dispose();
                if (error != null || !Focused || Server != server || epoch != _owner.Epoch ||
                    result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("label", out var label) ||
                    !JsonElement.DeepEquals(label, item.GetProperty("label"))) return;
                _resolved = (item, result);
                _completion.ShowDetails(result);
            });
            return false;
        });
    }

    private void Present(Feature feature, JsonElement result, bool automatic, bool include, Position at)
    {
        switch (feature)
        {
            case Feature.Completion:
                long epoch = _owner.Epoch;
                _completion.Show(result, item =>
                {
                    if (epoch != _owner.Epoch || Area.HasSelection || Area.HasMultipleCarets || !Focused) return;
                    if (_resolved is { } resolved && resolved.Item.Equals(item))
                        Apply(resolved.Result);
                    else if (Server!.Supports(Feature.Resolve) && item.TryGetProperty("data", out _))
                        Run(Feature.Resolve, item: item);
                    else Apply(item);
                });
                if (!_completion.Visible && !automatic) Message("No completions.");
                break;
            case Feature.Resolve:
                Apply(result);
                break;
            default:
                var locations = CodeLocation.Parse(result, feature == Feature.Outline ? Editor.Path : null);
                if (locations.Count == 0)
                    Message(result.ValueKind == JsonValueKind.Object && feature == Feature.Definition
                        ? "Definition is not a local file." : $"No {feature.ToString().ToLowerInvariant()} results.");
                else _owner.Show(this, feature, locations, include, at);
                break;
        }
    }

    private void Apply(JsonElement item)
    {
        if (!_completion.Apply(item)) Message("Completion requires unsupported or conflicting edits.", true);
    }

    private void ScheduleFolds()
    {
        _refresh?.Cancel();
        int ticket = ++_foldUpdate;
        Host.App.AddTimeout(TimeSpan.FromMilliseconds(500), () =>
        {
            if (_disposed || ticket != _foldUpdate) return false;
            if (Server is not { Running: true } server || !server.Supports(Feature.Folds))
            {
                _folds.UpdateLocal(Editor.Path);
                return false;
            }
            Flush();
            _refresh?.Dispose();
            _refresh = new(TimeSpan.FromSeconds(15));
            _ = Receive(server.Request(Feature.Folds, _uri, default, _refresh.Token), (result, error) =>
            {
                if (ticket != _foldUpdate) return;
                if (error == null && result.ValueKind == JsonValueKind.Array) _folds.Update(result, Editor.Path);
                else _folds.UpdateLocal(Editor.Path);
            });
            return false;
        });
    }

    public void Dispose()
    {
        _disposed = true;
        Host.App.Mouse.MouseEvent -= ContextMouse;
        Area.ContextMenu?.Root?.Remove(_contextSeparator);
        Area.ContextMenu?.Root?.Remove(_definitionItem);
        Area.ContextMenu?.Root?.Remove(_referencesItem);
        _contextSeparator.Dispose();
        _definitionItem.Dispose();
        _referencesItem.Dispose();
        _owner.Remove(this);
        Cancel();
        _refresh?.Dispose();
        Buffer.Changing -= Changing;
        Buffer.Changed -= Changed;
        Area.CaretChanged -= Moved;
        _folds.Dispose();
        _completion.Dispose();
    }
}
