using Logvu.Core.Config;
using Logvu.Core.Store;
using Shared.Tui;
using Terminal.Gui.ViewBase;

namespace Logvu.Tui;

/// <summary>A live, bounded journal timeline in an editor host.</summary>
public sealed class JournalSession : IEditorSession
{
    private readonly JournalSource _source;
    private readonly TimelineController _controller;
    private readonly View _view;
    private long _count;
    private bool _disposed;
    private const int Capacity = 10000;

    public JournalSession(IEditorHost host, string label) : this(host, label, null) { }

    internal JournalSession(IEditorHost host, string label, Action<Action>? post)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(label);
        Path = label;
        _source = new JournalSource(label, Capacity);
        _view = new View { Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
        _controller = new TimelineController(host.App, null, new JournalDetails(_source), LogvuConfig.ForJournal(label), host,
            post: post, source: _source, compare: (a, b) => a.Offset.CompareTo(b.Offset));
        _controller.LoadOlder = RequestOlder;
        _view.Add(_controller.Window);
        _controller.Start();
    }

    public void Append(string jsonLine) => AppendBatch([jsonLine]);
    public void AppendBatch(IReadOnlyList<string> jsonLines)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var rows = _source.AppendBatch(jsonLines);
        bool evicted = _count + rows.Count > Capacity;
        _count = Math.Min(Capacity, _count + rows.Count);
        _controller.JournalArrive(rows, evicted ? _source.Oldest?.Key : null);
    }
    /// <summary>Raised on F5 with the cursor at the beginning of retained history.</summary>
    public event Action<string>? OlderRequested;

    private void RequestOlder()
    {
        if (_count >= Capacity) Status($"Already retaining {Capacity:N0} entries.", false);
        else if (_source.Oldest?.Cursor is { Length: > 0 } cursor) OlderRequested?.Invoke(cursor);
        else Status("No journal cursor available.", false);
    }

    /// <summary>Adds older records in oldest-first order, up to the available capacity.</summary>
    public void PrependBatch(IReadOnlyList<string> jsonLines)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var rows = _source.PrependBatch(jsonLines);
        _count += rows.Count;
        if (rows.Count > 0) _controller.JournalPrepend();
        Status(rows.Count == 0 ? "No older entries." : $"Loaded {rows.Count} older entries.", false);
    }

    public void Status(string message, bool error)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!_disposed) _controller.JournalStatus(new string(message.Select(c => char.IsControl(c) ? ' ' : c).ToArray()), error);
    }
    /// <summary>Commands of the host, which the palette lists after those of the journal.</summary>
    public Func<IEnumerable<PaletteCommand>>? HostCommands
    {
        get => _controller.HostCommands;
        set => _controller.HostCommands = value;
    }

    internal TimelineController Timeline => _controller;
    public View View => _view;
    public string Path { get; }
    public string SavePath => Path;
    public bool IsDirty => false;
    public bool IsBusy => false;
    public long Revision => 0;
    public string? LossWarning => null;
    public event Action? Changed { add { } remove { } }
    public bool PrepareToLeave() => true;
    public void Activate() => _controller.Activate();
    public void Deactivate() => _controller.Deactivate();
    public void Save(Action<bool> completed) => completed(true);
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _controller.Dispose();
        _view.Remove(_controller.Window);
        _controller.Window.Dispose();
        _view.Dispose();
    }
    private sealed class JournalDetails(JournalSource source) : IDetailSource
    {
        public Task<EventDetail> ReadDetailAsync(RowKey key, CancellationToken ct) => source.ReadDetailAsync(key, ct);
    }
}
