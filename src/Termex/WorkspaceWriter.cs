namespace Termex;

internal sealed class WorkspaceWriter : IDisposable
{
    private readonly WorkspaceStore _store;
    private readonly object _gate = new();
    private readonly Thread _thread;
    private WorkspaceSession? _pending;
    private long _first, _due;
    private bool _closing, _disposed;
    private string? _error;

    internal WorkspaceWriter(WorkspaceStore store)
    {
        _store = store;
        _thread = new Thread(Run) { IsBackground = true, Name = "Workspace writer" };
        _thread.Start();
    }

    internal string? Error { get { lock (_gate) return _error; } }

    internal void Queue(WorkspaceSession session, TimeSpan delay)
    {
        // Copy the collection so callers can continue modifying their own list.
        var snapshot = session with { Tabs = session.Tabs.ToArray() };
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closing, this);
            long now = Environment.TickCount64;
            if (_pending == null) _first = now;
            long candidate = now + (long)Math.Clamp(delay.TotalMilliseconds, 0, 5000);
            long cap = _first + 5000;
            candidate = candidate < cap ? candidate : cap;
            // A pending immediate save must not be delayed by later edits.
            if (_pending != null && _due <= now) candidate = _due;
            _pending = snapshot;
            _due = candidate;
            Monitor.PulseAll(_gate);
        }
    }

    private void Run()
    {
        int closingFailures = 0;
        while (true)
        {
            WorkspaceSession snapshot;
            lock (_gate)
            {
                while (_pending == null && !_closing) Monitor.Wait(_gate);
                if (_pending == null) return;
                long wait = _due - Environment.TickCount64;
                if (!_closing && wait > 0) { Monitor.Wait(_gate, (int)wait); continue; }
                snapshot = _pending;
                _pending = null;
            }
            try
            {
                _store.Save(snapshot);
                lock (_gate) _error = null;
                closingFailures = 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ObjectDisposedException)
            {
                lock (_gate)
                {
                    _error = ex.Message;
                    _pending ??= snapshot;
                    _first = Environment.TickCount64;
                    _due = _first + 1000;
                    if (_closing && ++closingFailures >= 3) return;
                    if (_closing) Monitor.Wait(_gate, TimeSpan.FromMilliseconds(100));
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _closing = true;
            Monitor.PulseAll(_gate);
        }
        _thread.Join();
    }
}
