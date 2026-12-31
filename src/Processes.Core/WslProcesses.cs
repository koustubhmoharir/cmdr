namespace Processes.Core;

public enum WslState
{
    /// <summary>Not read yet.</summary>
    Reading,

    Current,

    /// <summary>The last read failed. It is tried again later.</summary>
    Failed,

    /// <summary>Only the distro's own processes ran, so it is left alone, so that WSL can stop it.</summary>
    Idle,
}

/// <summary>A running distro, as it was last read.</summary>
/// <param name="Snapshot">Its processes when it is <see cref="WslState.Current"/>, else null.</param>
/// <param name="Error">Why it is <see cref="WslState.Failed"/>, else null.</param>
public sealed record WslDistro(string Name, WslState State, ProcessSnapshot? Snapshot = null, string? Error = null);

/// <summary>The processes of the running WSL distros. Its user polls it, and it reads in the background.</summary>
public interface IWslProcesses : IDisposable
{
    /// <summary>The distros, in the order of wsl.exe.</summary>
    IReadOnlyList<WslDistro> Latest { get; }

    /// <summary>
    /// <see cref="Latest"/> changed. It is raised on any thread, and no more once <see cref="Pause"/> or Dispose returned. A handler
    /// must not wait for the thread that calls those.
    /// </summary>
    event Action? Changed;

    /// <summary>
    /// The time now on the clock of <see cref="ProcessSnapshot.At"/> of the distros, which is when a read started. A snapshot with a
    /// later time shows what was so after this moment.
    /// </summary>
    TimeSpan Now { get; }

    /// <summary>Starts in the background what is due. It never waits.</summary>
    /// <param name="everything">List the distros and read all of them now.</param>
    /// <param name="vmPresent">
    /// Whether Windows lists a virtual machine, see <see cref="WslRules.IsVirtualMachine"/>. Without one wsl.exe is not called, and
    /// there are no distros.
    /// </param>
    void Poll(bool everything, bool vmPresent);

    /// <summary>Ends all readers and drops what is under way. The next <see cref="Poll"/> starts again.</summary>
    void Pause();

    /// <summary>
    /// The details of a process of a distro, or null when it has ended or its distro is not listed. It blocks, so it is called on
    /// a background thread.
    /// </summary>
    /// <exception cref="IOException">The distro cannot be read.</exception>
    ProcessDetails? ReadDetails(ProcessKey key, CancellationToken ct);
}

/// <summary>
/// Reads each running distro through a <see cref="ScriptProcesses"/> of its own, one read at a time, so that a slow one holds up
/// no other. A reader is started only for a distro that a later list still has than the one that made the read due, as
/// starting it would start a stopped distro.
/// </summary>
public sealed class WslProcesses(Wsl wsl) : IWslProcesses
{
    private static readonly TimeSpan ListInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan IdleInterval = TimeSpan.FromSeconds(60);

    // Held for all that follows it, and never while the event is raised.
    private readonly Lock _state = new();
    private readonly Lock _raising = new();
    private readonly List<Task> _work = [];
    private List<Distro> _distros = [];
    private IReadOnlyList<WslDistro> _latest = [];

    // Lists are numbered, so that a read can wait for one that started after it became due.
    private long _listsStarted, _listsDone;
    private long? _listedAt;
    private CancellationTokenSource? _list;

    // Goes up when what is under way is dropped, so that it raises nothing.
    private int _epoch;
    private bool _paused, _disposed;

    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>How long an answer of a reader may take.</summary>
    internal TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>How long a new reader may take to start, which includes wsl.exe.</summary>
    internal TimeSpan GreetingTimeout { get; init; } = TimeSpan.FromSeconds(20);

    private sealed class Reader(ScriptProcesses source)
    {
        public ScriptProcesses Source => source;
        public int Users;
    }

    private sealed class Distro(string name)
    {
        public string Name => name;
        public WslState State;
        public ProcessSnapshot? Snapshot;
        public string? Error;

        /// <summary>The reader that the next read uses.</summary>
        public Reader? Current;

        /// <summary>All readers that are not disposed, <see cref="Current"/> and those still in use.</summary>
        public readonly List<Reader> Open = [];

        /// <summary>
        /// It is no longer in the list, and nothing changes it any more. <see cref="Life"/> is cancelled a moment later, away from
        /// the lock, as what waits for it can go on at once.
        /// </summary>
        public bool Dropped;

        public readonly CancellationTokenSource Life = new();

        public bool Reading, Everything;

        /// <summary>When a new reader is due, and the number of lists that had started then.</summary>
        public long DueAt, AfterList;
    }

    public IReadOnlyList<WslDistro> Latest
    {
        get
        {
            lock (_state)
                return _latest;
        }
    }

    public event Action? Changed;

    public TimeSpan Now => Clock.GetElapsedTime(ProcessReading.Origin, Clock.GetTimestamp());

    public void Poll(bool everything, bool vmPresent)
    {
        List<Distro> dropped = [];
        CancellationTokenSource? list = null;
        bool changed = false;
        int epoch;
        lock (_state)
        {
            if (_disposed)
                return;
            _paused = false;
            epoch = _epoch;
            if (!vmPresent)
            {
                (list, _list) = (_list, null);
                _listedAt = null;
                dropped = Drop();
                changed = dropped.Count > 0;
                Publish();
            }
            else
            {
                long now = Clock.GetTimestamp();
                bool waiting = false;
                foreach (var distro in _distros)
                {
                    if (everything)
                    {
                        distro.Everything = true;
                        if (distro.State is WslState.Idle or WslState.Failed)
                            Expect(distro, TimeSpan.Zero);
                    }

                    if (distro.Reading)
                        continue;
                    if (distro.State == WslState.Current)
                        StartRead(distro);
                    else if (Due(distro, now))
                    {
                        if (_listsDone > distro.AfterList)
                            StartRead(distro);
                        else
                            waiting = true;
                    }
                }

                if (_list is null && (everything || waiting || _listedAt is not { } at || Clock.GetElapsedTime(at, now) >= ListInterval))
                    StartList(now);
            }
        }

        End(dropped, list);
        if (changed)
            Raise(epoch);
    }

    public void Pause()
    {
        CancellationTokenSource? list;
        List<Distro> dropped;
        lock (_state)
        {
            if (_disposed || _paused)
                return;
            _paused = true;
            _epoch++;
            (list, _list) = (_list, null);
            _listedAt = null;
            dropped = Drop();
            // The names stay, and are read again once a new list has them.
            _distros = [.. dropped.Select(distro => New(distro.Name, _listsStarted))];
            Publish();
        }

        End(dropped, list);
        AwaitHandler();
    }

    public void Dispose()
    {
        CancellationTokenSource? list;
        List<Distro> dropped;
        lock (_state)
        {
            if (_disposed)
                return;
            _disposed = true;
            _epoch++;
            (list, _list) = (_list, null);
            dropped = Drop();
            Publish();
        }

        End(dropped, list);
        AwaitHandler();
    }

    public ProcessDetails? ReadDetails(ProcessKey key, CancellationToken ct)
    {
        if (key.System.Length == 0 || key.Pid <= 0)
            return null;

        Distro? distro;
        Task<ProcessDetails?> read;
        CancellationToken life;
        lock (_state)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_paused)
                throw new ProcessReaderException("The distros are not being read.", null, "");
            distro = _distros.Find(d => d.Name == key.System);
            if (distro is null)
                return null;

            var reader = Use(distro);
            var owner = distro;
            var token = life = distro.Life.Token;
            // The reader gets the distro's token only: cancelling a request ends a reader, and this one is the polling's too.
            read = Track(() =>
            {
                try { return reader.Source.ReadDetails(key, token); }
                finally
                {
                    lock (_state)
                        Release(owner, reader);
                }
            });
        }

        try
        {
            return read.WaitAsync(ct).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (life.IsCancellationRequested && ex is OperationCanceledException or ObjectDisposedException)
        {
            ct.ThrowIfCancellationRequested();
            throw new ProcessReaderException("The reader of the distro was ended.", null, "");
        }
    }

    /// <summary>Waits until nothing is under way, for tests.</summary>
    internal async Task Settle()
    {
        while (true)
        {
            Task[] running;
            lock (_state)
                running = [.. _work.Where(task => !task.IsCompleted)];
            if (running.Length == 0)
                return;
            await Task.WhenAll(running).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private Distro New(string name, long afterList) => new(name) { DueAt = Clock.GetTimestamp(), AfterList = afterList };

    private void Expect(Distro distro, TimeSpan after)
    {
        distro.DueAt = Clock.GetTimestamp() + (long)(after.TotalSeconds * Clock.TimestampFrequency);
        distro.AfterList = _listsStarted;
    }

    private bool Due(Distro distro, long now) => Clock.GetElapsedTime(distro.DueAt, now) >= TimeSpan.Zero;

    private Task<T> Track<T>(Func<T> work)
    {
        _work.RemoveAll(task => task.IsCompleted);
        var task = Task.Run(work);
        _work.Add(task);
        return task;
    }

    private void StartList(long now)
    {
        _listedAt = now;
        long number = ++_listsStarted;
        var list = _list = new CancellationTokenSource();
        var token = list.Token;
        _work.RemoveAll(task => task.IsCompleted);
        _work.Add(Task.Run(async () =>
        {
            IReadOnlyList<string>? names = null;
            try
            {
                names = await wsl.RunningAsync(token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException)
            {
                // The distros stay as they are, and the next list tries again.
            }
            finally
            {
                Listed(list, number, names);
            }
        }));
    }

    private void Listed(CancellationTokenSource list, long number, IReadOnlyList<string>? names)
    {
        List<Distro> dropped;
        bool changed;
        int epoch;
        lock (_state)
        {
            if (_list != list)
                return;
            _list = null;
            if (names is null)
                return;

            _listsDone = number;
            epoch = _epoch;
            var known = _distros.ToDictionary(distro => distro.Name);
            var next = new List<Distro>(names.Count);
            changed = false;
            foreach (string name in names)
            {
                if (!known.Remove(name, out var distro))
                {
                    distro = New(name, number - 1);
                    changed = true;
                }

                next.Add(distro);
            }

            dropped = [.. known.Values];
            foreach (var distro in dropped)
                distro.Dropped = true;
            changed |= dropped.Count > 0;
            _distros = next;

            long now = Clock.GetTimestamp();
            foreach (var distro in next)
            {
                if (!distro.Reading && distro.State != WslState.Current && number > distro.AfterList && Due(distro, now))
                    StartRead(distro);
            }

            Publish();
        }

        End(dropped);
        if (changed)
            Raise(epoch);
    }

    private Reader Use(Distro distro)
    {
        if (distro.Current is null)
        {
            string name = distro.Name;
            distro.Current = new Reader(new ScriptProcesses(() => wsl.Shell(name), name)
            {
                Clock = Clock,
                Timeout = Timeout,
                GreetingTimeout = GreetingTimeout,
            });
            distro.Open.Add(distro.Current);
        }

        distro.Current.Users++;
        return distro.Current;
    }

    // A reader that no read uses any more goes, unless the next read of its distro is to use it.
    private void Release(Distro distro, Reader reader)
    {
        if (--reader.Users > 0 || distro.Dropped)
            return;

        if (reader == distro.Current)
        {
            if (distro.Reading || distro.State is not (WslState.Idle or WslState.Failed))
                return;
            distro.Current = null;
        }

        distro.Open.Remove(reader);
        reader.Source.Dispose();
    }

    private void StartRead(Distro distro)
    {
        var reader = Use(distro);
        distro.Reading = true;
        bool everything = distro.Everything;
        distro.Everything = false;
        var token = distro.Life.Token;
        Track(() =>
        {
            ProcessSnapshot? snapshot = null;
            string error = "";
            try
            {
                snapshot = reader.Source.Read(everything, token);
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }

            Read(distro, reader, snapshot, error);
            return true;
        });
    }

    private void Read(Distro distro, Reader reader, ProcessSnapshot? snapshot, string error)
    {
        bool changed;
        int epoch;
        lock (_state)
        {
            // What a dropped distro's read gives, or fails with, is of no interest.
            if (distro.Dropped)
                return;

            epoch = _epoch;
            distro.Reading = false;
            if (snapshot is not null && !WslRules.OnlyOwn(snapshot.Processes))
            {
                changed = true;
                (distro.State, distro.Snapshot, distro.Error) = (WslState.Current, snapshot, null);
            }
            else
            {
                var state = snapshot is null ? WslState.Failed : WslState.Idle;
                string? why = snapshot is null ? error : null;
                changed = distro.State != state || distro.Error != why;
                (distro.State, distro.Snapshot, distro.Error) = (state, null, why);
                Expect(distro, state == WslState.Failed ? RetryInterval : IdleInterval);
                if (distro.Current == reader)
                    distro.Current = null;
            }

            Release(distro, reader);
            Publish();
        }

        if (changed)
            Raise(epoch);
    }

    private void Publish() => _latest = [.. _distros.Select(d => new WslDistro(d.Name, d.State, d.Snapshot, d.Error))];

    private List<Distro> Drop()
    {
        var dropped = _distros;
        _distros = [];
        foreach (var distro in dropped)
            distro.Dropped = true;
        return dropped;
    }

    // Nothing changes a dropped distro, so its readers can be gone through without the lock.
    private static void End(List<Distro> dropped, CancellationTokenSource? list = null)
    {
        list?.Cancel();
        foreach (var distro in dropped)
        {
            distro.Life.Cancel();
            foreach (var reader in distro.Open)
                reader.Source.Dispose();
        }
    }

    private void Raise(int epoch)
    {
        lock (_raising)
        {
            if (Volatile.Read(ref _epoch) == epoch)
                Changed?.Invoke();
        }
    }

    // A handler that runs now was raised before, so it is waited for.
    private void AwaitHandler()
    {
        lock (_raising) { }
    }
}
