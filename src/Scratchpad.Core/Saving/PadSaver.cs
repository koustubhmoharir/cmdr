using System.Text;
using Shared.Core;

namespace Scratchpad.Core.Saving;

/// <summary>
/// The automatic saving of one open scratchpad. It is given the newest <see cref="Pad"/> after every change and writes it in
/// the background; while a write runs, only the newest state waits. It also checks the file for changes from outside.
/// </summary>
/// <remarks>
/// <para>
/// <b>Threads.</b> All members are used on one thread, the owner's. The saver alone uses the <see cref="TextFile"/>, in one
/// background job at a time, and takes the result back through <see cref="IPadSaveScheduler.Post"/>.
/// </para>
/// <para>
/// <b>Before a write</b> the new text is read back as a scratchpad with the same header and blocks, and the file must be the
/// one last read or written. The file keeps its encoding and byte order mark; the line breaks are those of the pad.
/// </para>
/// <para>
/// <b>Changes from outside.</b> With nothing waiting to be written, a changed file that is a scratchpad is given to
/// <see cref="TookOver"/>. Otherwise saving pauses until <see cref="KeepMine"/> or <see cref="Reload"/>. A change that looks
/// like one of our own writes is not one from outside.
/// </para>
/// </remarks>
public sealed class PadSaver : IDisposable
{
    /// <summary>The time after which a failed write is tried again.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(5);

    /// <summary>The age of an unwritten change from which the scratchpad counts as unsaved.</summary>
    public static readonly TimeSpan SlowAfter = TimeSpan.FromSeconds(2);

    // The largest file that is read: far above the limit of a scratchpad, which its text has in characters.
    private const int MaxFileBytes = 16 * 1024 * 1024;

    private readonly IPadSaveScheduler _scheduler;
    private readonly TextFile _file;
    private readonly Decoder _decoder;
    private readonly List<Action<bool>> _flushes = [];

    // The encoding and byte order mark that are written, from the file as last read.
    private SourceText _format;

    // The text of the file as last read or written, or null when a write of the newest state must not be skipped.
    private string? _written;

    // The text of a write that was started and whose success is not known: a file that holds it was not changed from outside. Null
    // once the write has succeeded or another state of the file is known, since the same text can then only come from outside.
    private string? _attempted;

    // The newest state that is not written, and the time of the oldest change in it.
    private Pad? _waiting;
    private TimeSpan? _waitingSince;

    private Job? _running;
    private bool _checkWanted;
    private bool _reloadWanted;

    // Set for the next write after Keep for a deleted file: the file is then expected to be missing.
    private bool _forgetFile;

    // True after a failed write, until the next change or retry: the waiting state is then not written.
    private bool _held;

    // The text the file had before saving paused, for a file that comes back after it was deleted.
    private string? _beforePause;

    private Action? _retryCancel;
    private Action? _slowCancel;
    private bool _disposed;

    private PadSaver(IPadSaveScheduler scheduler, TextFile file, Decoder decoder, SourceText format, string? written)
    {
        _scheduler = scheduler;
        _file = file;
        _decoder = decoder;
        _format = format;
        _written = written;
    }

    /// <summary>For tests: runs in the background job between the check of the file and the write.</summary>
    internal Action? BeforeSave { get; set; }

    /// <summary>The full path of the file.</summary>
    public string Path => _file.Path;

    /// <summary>Where saving stands.</summary>
    public PadSaveState State => Pause != PadPause.None ? PadSaveState.Paused
        : Failure is not null ? PadSaveState.Failed
        : _waiting is not null || _running is { Writes: true } ? PadSaveState.Saving
        : PadSaveState.Saved;

    /// <summary>Why saving is paused.</summary>
    public PadPause Pause { get; private set; }

    /// <summary>Why the last write failed, or null when the last write succeeded.</summary>
    public string? Failure { get; private set; }

    /// <summary>For <see cref="PadPause.NotAScratchpad"/>, why the file is none.</summary>
    public PadFormatError? PauseError { get; private set; }

    /// <summary>Whether there are changes that the file does not hold.</summary>
    public bool HasUnwritten => _waiting is not null || _running is { Writes: true };

    /// <summary>
    /// False while saving works: true when it failed or is paused, or a change has not been written for
    /// <see cref="SlowAfter"/>.
    /// </summary>
    public bool IsDirty => State is PadSaveState.Failed or PadSaveState.Paused
        || (Oldest is { } since && _scheduler.Now - since > SlowAfter);

    private TimeSpan? Oldest => _running is { Writes: true, Since: { } running }
        ? _waitingSince is { } waiting && waiting < running ? waiting : running
        : _waitingSince;

    /// <summary>Raised after anything that can change <see cref="State"/>, <see cref="IsDirty"/> or <see cref="Pause"/>.</summary>
    public event Action? StateChanged;

    /// <summary>Raised with the pad of a file changed from outside, which is to be shown in place of the current one.</summary>
    public event Action<Pad>? TookOver;

    /// <summary>Raised with the reason when a check of the file fails, with nothing to write.</summary>
    public event Action<string>? CheckFailed;

    /// <summary>Opens the saver of an existing scratchpad. An empty file becomes a new one, which is written at once.</summary>
    /// <exception cref="IOException">The file cannot be read or is no scratchpad.</exception>
    public static PadSaver Open(string path, IPadSaveScheduler scheduler, out Pad pad)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        var decoder = new Decoder();
        TextFile file;
        try
        {
            file = TextFile.Open(path, decoder.Decode, MaxFileBytes);
        }
        catch (TextFileException ex)
        {
            throw new IOException($"{ex.Path ?? path}: {ex.Message}", ex);
        }

        if (decoder.Error is { } error)
        {
            throw new IOException($"{file.Path}: {error}");
        }

        if (file.Text.Text.Length == 0)
        {
            pad = Pad.Empty(Environment.NewLine);
            var empty = new PadSaver(scheduler, file, decoder, file.Text, written: null);
            empty.Changed(pad);
            return empty;
        }

        PadReadResult read = PadReader.Read(file.Text.Text);
        if (!read.Success)
        {
            throw new IOException($"{file.Path}: Not a scratchpad: line {read.Error.Line}: {read.Error.Message}");
        }

        pad = read.Pad;
        return new PadSaver(scheduler, file, decoder, file.Text, file.Text.Text);
    }

    /// <summary>The saver of a new scratchpad, which is written at once.</summary>
    /// <exception cref="IOException">The path is not valid.</exception>
    public static PadSaver Create(string path, IPadSaveScheduler scheduler, out Pad pad)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        var decoder = new Decoder();
        SourceText format = SourceText.Create(string.Empty, new UTF8Encoding(false), hasBom: false);
        TextFile file;
        try
        {
            file = TextFile.CreateNew(path, format, decoder.Decode, MaxFileBytes);
        }
        catch (TextFileException ex)
        {
            throw new IOException($"{ex.Path ?? path}: {ex.Message}", ex);
        }

        pad = Pad.Empty(Environment.NewLine);
        var saver = new PadSaver(scheduler, file, decoder, format, written: null);
        saver.Changed(pad);
        return saver;
    }

    /// <summary>Takes the newest state, and writes it unless saving is paused.</summary>
    public void Changed(Pad pad)
    {
        ArgumentNullException.ThrowIfNull(pad);
        if (_disposed)
        {
            return;
        }

        _waiting = pad;
        _waitingSince ??= _scheduler.Now;
        _held = false;
        Pump();
        Report();
    }

    /// <summary>Checks the file for a change from outside, after the write that runs or waits.</summary>
    public void Check()
    {
        if (_disposed)
        {
            return;
        }

        _checkWanted = true;
        Pump();
    }

    /// <summary>
    /// Writes what waits, or tries again after a failure, and calls <paramref name="done"/> once: with true when everything is
    /// written, with false when a write fails or saving is paused.
    /// </summary>
    public void Flush(Action<bool> done)
    {
        ArgumentNullException.ThrowIfNull(done);
        if (_disposed || Pause != PadPause.None)
        {
            done(false);
            return;
        }

        _flushes.Add(done);
        _held = false;
        Pump();
        Report();
        Resolve();
    }

    /// <summary>The answer to a pause that keeps the editor's version: <paramref name="current"/> is written over the file.</summary>
    /// <remarks>A file that changed again since saving paused is not overwritten: saving pauses again.</remarks>
    public void KeepMine(Pad current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (_disposed || Pause == PadPause.None)
        {
            return;
        }

        if (Pause == PadPause.Deleted)
        {
            _forgetFile = true;
        }

        Unpause();
        _written = null;
        Changed(current);
    }

    /// <summary>
    /// The answer to a pause that takes the file's version: it is read again and given to <see cref="TookOver"/>, and what was
    /// not written is dropped. When the file is no scratchpad any more, saving stays paused.
    /// </summary>
    public void Reload()
    {
        if (_disposed || Pause == PadPause.None)
        {
            return;
        }

        _reloadWanted = true;
        Pump();
    }

    /// <summary>
    /// Waits for the running and the waiting write, at most for <paramref name="limit"/>. Returns false when something is not
    /// written. Results that arrive are taken at once, so events are raised during the call.
    /// </summary>
    public bool Wait(TimeSpan limit)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!_disposed && _running is { } job && (job.Writes || (_waiting is not null && Pause == PadPause.None && !_held)))
        {
            TimeSpan remaining = limit - clock.Elapsed;
            if (!job.Done.Wait(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero))
            {
                return false;
            }

            Complete(job);
        }

        return !HasUnwritten;
    }

    /// <summary>
    /// Ends saving. A change that waits while saving works is written first; after a failure or a pause the owner has asked,
    /// and what was not written is dropped. A write that runs ends by itself.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (!IsDirty && HasUnwritten)
        {
            Wait(TimeSpan.FromSeconds(3));
        }

        _disposed = true;
        _waiting = null;
        _retryCancel?.Invoke();
        _slowCancel?.Invoke();
        Complete(_flushes, false);
    }

    private static void Complete(List<Action<bool>> flushes, bool ok)
    {
        Action<bool>[] done = [.. flushes];
        flushes.Clear();
        foreach (Action<bool> callback in done)
        {
            callback(ok);
        }
    }

    // Starts the next job, when none runs: a reload, else the waiting write, else a check.
    private void Pump()
    {
        if (_disposed || _running is not null)
        {
            return;
        }

        if (_reloadWanted)
        {
            _reloadWanted = false;
            Start(new Job(JobKind.Reload));
            return;
        }

        if (_waiting is { } pad && Pause == PadPause.None && !_held)
        {
            string text = pad.Text;
            if (text == _written && Failure is null)
            {
                // Undone to what the file holds, or a pad that was just taken over from it.
                _waiting = null;
                _waitingSince = null;
            }
            else
            {
                var job = new Job(JobKind.Write)
                {
                    Pad = pad,
                    Text = text,
                    Since = _waitingSince,
                    Attempted = _attempted,
                    Format = _format,
                    ForgetFile = _forgetFile,
                };
                _forgetFile = false;
                _attempted = text;
                _waiting = null;
                _waitingSince = null;
                Start(job);
                return;
            }
        }

        if (_checkWanted)
        {
            _checkWanted = false;
            Start(new Job(JobKind.Check) { PausedDeleted = Pause == PadPause.Deleted });
        }
    }

    private void Start(Job job)
    {
        _running = job;
        _scheduler.Run(() =>
        {
            try
            {
                job.Result = Work(job);
            }
            catch (Exception ex)
            {
                // Nothing that was typed may be lost silently: any failure is one the user sees.
                job.Result = new Result(Outcome.Failed) { Reason = ex.Message };
            }

            job.Done.Set();
            _scheduler.Post(() => Complete(job));
        });
    }

    // ----- In the background -----

    private Result Work(Job job) => job.Kind switch
    {
        JobKind.Write => Write(job),
        JobKind.Check => LookForChange(job.PausedDeleted),
        _ => Look(),
    };

    private Result Write(Job job)
    {
        if (Verify(job.Pad!, job.Text!) is { } problem)
        {
            return new Result(Outcome.Failed) { Reason = problem };
        }

        if (job.ForgetFile)
        {
            _file.MarkMissing();
        }

        if (_file.ChangedOnDisk())
        {
            Result found = Look();
            bool ours = found.Outcome is Outcome.Found or Outcome.NotAPad && found.Text is not null
                && (found.Text == job.Attempted || found.Text == job.Text);
            if (!ours)
            {
                return found;
            }
        }

        BeforeSave?.Invoke();
        _file.Save(job.Format!.WithText(job.Text!));
        return new Result(Outcome.Written) { Text = job.Text };
    }

    private Result LookForChange(bool pausedDeleted)
    {
        DiskChange change = _file.PollDisk();

        // A file that comes back with the content it had is no change to PollDisk.
        if (pausedDeleted)
        {
            return File.Exists(Path) ? Look() : new Result(Outcome.Unchanged);
        }

        return change switch
        {
            DiskChange.Deleted => new Result(Outcome.Gone),
            DiskChange.Changed => Look(),
            _ => new Result(Outcome.Unchanged),
        };
    }

    // Reads the file as it is now and makes it the one that the next write is compared with.
    private Result Look()
    {
        if (!File.Exists(Path))
        {
            return new Result(Outcome.Gone);
        }

        _file.AcceptDiskState();
        if (_decoder.Error is { } error)
        {
            return new Result(Outcome.NotAPad) { Error = new PadFormatError(1, error) };
        }

        string text = _file.Text.Text;
        PadReadResult read = PadReader.Read(text);
        return read.Success
            ? new Result(Outcome.Found) { Pad = read.Pad, Text = text, Format = _file.Text }
            : new Result(Outcome.NotAPad) { Error = read.Error, Text = text, Format = _file.Text };
    }

    /// <summary>Reads the text back: null when it is a scratchpad with the header and the blocks of the pad.</summary>
    internal static string? Verify(Pad pad, string text)
    {
        PadReadResult read = PadReader.Read(text);
        if (!read.Success)
        {
            return $"The scratchpad could not be read back and was not written: line {read.Error.Line}: {read.Error.Message}";
        }

        bool same = read.Pad.Header == pad.Header && read.Pad.Blocks.Length == pad.Blocks.Length
            && read.Pad.Blocks.Zip(pad.Blocks).All(pair => Same(pair.First, pair.Second));
        return same ? null : "The scratchpad would not be read back as it is, and was not written";
    }

    private static bool Same(PadBlock read, PadBlock block)
    {
        if (read.Caption != block.Caption || read.X != block.X || read.Y != block.Y || read.Width != block.Width
            || read.Height != block.Height)
        {
            return false;
        }

        return (read, block) switch
        {
            (TextBlock a, TextBlock b) => a.Content == b.Content,
            (ListBlock a, ListBlock b) => a.Items.SequenceEqual(b.Items),
            (GridBlock a, GridBlock b) => a.HasHeader == b.HasHeader && a.ColumnWidths.SequenceEqual(b.ColumnWidths)
                && a.Rows.Length == b.Rows.Length && a.Rows.Zip(b.Rows).All(rows => rows.First.SequenceEqual(rows.Second)),
            _ => false,
        };
    }

    // ----- Back on the owner's thread -----

    private void Complete(Job job)
    {
        if (!ReferenceEquals(job, _running) || _disposed)
        {
            return;
        }

        _running = null;
        Result result = job.Result!;
        Pad? taken = null;
        string? checkFailure = null;
        string? attempted = _attempted;
        if (result.Outcome is Outcome.Found or Outcome.NotAPad or Outcome.Gone)
        {
            _attempted = null;
        }

        switch (result.Outcome)
        {
            case Outcome.Written:
                _written = result.Text;
                _attempted = null;
                Failure = null;
                _retryCancel?.Invoke();
                _retryCancel = null;
                break;

            case Outcome.Failed when job.Kind == JobKind.Write:
                Keep(job);
                Failure = result.Reason;
                _written = null;
                _held = _waiting == job.Pad;
                Retry();
                break;

            case Outcome.Failed:
                checkFailure = result.Reason;
                break;

            case Outcome.Unchanged:
                break;

            case Outcome.Found when job.Kind == JobKind.Reload:
                _waiting = null;
                _waitingSince = null;
                Unpause();
                Failure = null;
                _written = result.Text;
                _format = result.Format!;
                taken = result.Pad;
                break;

            case Outcome.Found or Outcome.NotAPad when job.Kind == JobKind.Check && result.Text is not null && result.Text == attempted:
                // Our own write, whose end was not seen.
                _written = result.Text;
                _format = result.Format!;
                if (Pause != PadPause.None)
                {
                    Unpause();
                }

                break;

            case Outcome.Found when job.Kind == JobKind.Check && Pause == PadPause.Deleted && result.Text == _beforePause:
                // The file came back as it was.
                Unpause();
                _written = result.Text;
                break;

            case Outcome.Found when job.Kind == JobKind.Check && Failure is null
                && (_waiting is null || (Pause == PadPause.None && _waiting.Text == _written)):
                // Nothing waits to be written, so the file is taken, also after a pause that left nothing to lose.
                Unpause();
                _waiting = null;
                _waitingSince = null;
                _written = result.Text;
                _format = result.Format!;
                taken = result.Pad;
                break;

            default:
                if (job.Kind == JobKind.Write)
                {
                    Keep(job);
                }

                if (Pause == PadPause.None)
                {
                    _beforePause = _written;
                }

                Pause = result.Outcome switch
                {
                    Outcome.Gone => PadPause.Deleted,
                    Outcome.NotAPad => PadPause.NotAScratchpad,
                    _ => PadPause.Changed,
                };
                PauseError = result.Error;
                _written = null;
                break;
        }

        // Taken before the next job, so that the pad that the owner gives back is the one that waits.
        if (taken is not null)
        {
            TookOver?.Invoke(taken);
        }

        Pump();
        Report();
        if (checkFailure is not null)
        {
            CheckFailed?.Invoke(checkFailure);
        }

        Resolve();
    }

    // Puts the state of a write that did not happen back to wait, unless a newer one does.
    private void Keep(Job job)
    {
        _waiting ??= job.Pad;
        _waitingSince = job.Since ?? _waitingSince;
    }

    private void Unpause()
    {
        Pause = PadPause.None;
        PauseError = null;
    }

    private void Retry()
    {
        _retryCancel?.Invoke();
        _retryCancel = _scheduler.After(RetryInterval, () =>
        {
            _retryCancel = null;
            if (_disposed || Failure is null)
            {
                return;
            }

            _held = false;
            Pump();
        });
    }

    private void Resolve()
    {
        if (_flushes.Count == 0)
        {
            return;
        }

        if (Pause != PadPause.None || (_held && _running is null))
        {
            Complete(_flushes, false);
        }
        else if (!HasUnwritten)
        {
            Complete(_flushes, true);
        }
    }

    // Raises StateChanged, and arranges to raise it again when an unwritten change becomes old.
    private void Report()
    {
        if (_disposed)
        {
            return;
        }

        StateChanged?.Invoke();
        Watch();
    }

    private void Watch()
    {
        if (_disposed || _slowCancel is not null || Oldest is not { } since || _scheduler.Now - since > SlowAfter)
        {
            return;
        }

        _slowCancel = _scheduler.After(since + SlowAfter - _scheduler.Now + TimeSpan.FromMilliseconds(10), () =>
        {
            _slowCancel = null;
            Report();
        });
    }

    private enum JobKind
    {
        Write,
        Check,
        Reload,
    }

    private enum Outcome
    {
        Written,
        Failed,
        Unchanged,
        Found,
        NotAPad,
        Gone,
    }

    private sealed class Job(JobKind kind)
    {
        public JobKind Kind { get; } = kind;
        public bool Writes => Kind == JobKind.Write;
        public Pad? Pad { get; init; }
        public string? Text { get; init; }
        public TimeSpan? Since { get; init; }
        public string? Attempted { get; init; }
        public SourceText? Format { get; init; }
        public bool ForgetFile { get; init; }
        public bool PausedDeleted { get; init; }
        public Result? Result { get; set; }
        public ManualResetEventSlim Done { get; } = new();
    }

    private sealed record Result(Outcome Outcome)
    {
        public string? Reason { get; init; }
        public string? Text { get; init; }
        public Pad? Pad { get; init; }
        public PadFormatError? Error { get; init; }
        public SourceText? Format { get; init; }
    }

    // The decoder of the file. Bytes that cannot be decoded are a state of the file like any other, so that the next write is
    // still compared with what the file holds.
    private sealed class Decoder
    {
        public string? Error { get; private set; }

        public SourceText Decode(byte[] bytes, string path)
        {
            try
            {
                SourceText text = SourceText.Decode(bytes, path);
                Error = null;
                return text;
            }
            catch (TextFileException ex)
            {
                Error = ex.Message;
                return SourceText.Create(string.Empty, new UTF8Encoding(false), hasBom: false);
            }
        }
    }
}
