using System.Security.Cryptography;
using Csvedit.Core.Csv;
using Shared.Core;

namespace Csvedit.Core.Document;

public sealed partial class CsvDocument
{
    /// <summary>
    /// Saves the document to the file, atomically (see <see cref="AtomicFile.WriteExact(string, Action{Stream})"/>): the untouched bytes
    /// are copied, the edited ones written with the layout's newline. The written bytes are hashed while they are written, and the saved
    /// file is read again and its hash compared (a mismatch is an IOException, and the file is the one the write left). On success the saved
    /// file is the base of a fresh state (indexed again in the background) and the overlay is empty.
    /// </summary>
    /// <remarks>
    /// The work runs on a background task; <see cref="IsBusy"/> is true until it completes, and the returned task completes on the UI thread
    /// after the swap. The background work reads the base (a snapshot, or the file itself when no edit has taken one: the first save takes
    /// the snapshot as an edit would) and the complete index through its own streams; the UI thread is not waited for. Cancellation is
    /// checked at each write, so a cancelled save stops before the file is replaced and leaves it as it was. Once the file is replaced,
    /// cancellation no longer applies: the swap still happens if the document is open.
    /// <para>
    /// The index scan of the previous base may still be reading the file it was started on (the same bytes, as the stat was checked); a later
    /// change is caught by the stat check of the next edit or of <see cref="CheckDisk"/>.
    /// </para>
    /// </remarks>
    /// <param name="cancellation">Cancels the save before the file is replaced.</param>
    /// <exception cref="InvalidOperationException">
    /// The file is still being read (the index is not complete), the file could not be read, a save is already running, or the document is disposed.
    /// </exception>
    /// <exception cref="FileChangedException">The file changed on disk before the snapshot for the save could be taken. Nothing changed.</exception>
    public Task SaveAsync(CancellationToken cancellation = default)
    {
        ThrowIfUnusable();
        if (!Index.Complete) throw new InvalidOperationException("The file is still being read.");
        if (Index.Failure is not null) throw new InvalidOperationException("The file cannot be saved: it could not be read.");

        if (_current.Source is FileSource) TakeSnapshot();

        Generation state = _current;
        OverlayCapture capture = state.Overlay!.Capture();
        CsvLayout layout = Layout;
        string path = Path;
        int baseRows = state.Index.RowCount;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _lifetime.Token);

        _busy = true;
        _ = Task.Run(() =>
        {
            SaveOutcome outcome;
            try
            {
                outcome = WriteFile(path, state, layout, capture, baseRows, linked.Token);
            }
            catch (Exception exception)
            {
                _post(() => FailSave(completion, linked, exception));
                return;
            }

            _post(() => CompleteSave(state, outcome, completion, linked));
        });
        return completion.Task;
    }

    /// <summary>What the background save produced: the stat of the saved file.</summary>
    private sealed record SaveOutcome(FileStat Stat);

    /// <summary>
    /// The save's work, on a background thread: write the plan through AtomicFile with the bytes hashed, then read the file back and compare
    /// its hash. Uses only the captured overlay, the base streams and the complete index, never the UI thread's state.
    /// </summary>
    private static SaveOutcome WriteFile(string path, Generation state, CsvLayout layout, OverlayCapture capture, int baseRows, CancellationToken cancellation)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using Stream baseStream = state.Source.OpenRead();
        using var baseRecords = new BaseReader(state.Source, layout.Format, state.Index);

        AtomicFile.WriteExact(path, target =>
        {
            using var hashing = new HashingStream(target, hash, cancellation);
            DocumentWriter.Write(baseStream, hashing, layout, state.Start, capture, baseRows, baseRecords.Record);
            hashing.Flush();
        });
        byte[] written = hash.GetHashAndReset();

        byte[] saved;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            saved = SHA256.HashData(stream);
        }

        if (!saved.AsSpan().SequenceEqual(written))
        {
            throw new IOException("The saved file does not match what was written.");
        }

        return new SaveOutcome(ReadStat(path));
    }

    /// <summary>
    /// The save finished on the UI thread: the saved file becomes the base of a fresh generation, and the old generation and the undo
    /// history (the older and the newer generations) are disposed.
    /// </summary>
    private void CompleteSave(Generation old, SaveOutcome outcome, TaskCompletionSource completion, CancellationTokenSource linked)
    {
        linked.Dispose();
        _busy = false;
        if (_disposed)
        {
            completion.TrySetCanceled();
            return;
        }

        Generation next;
        try
        {
            var source = new FileSource(Path);
            DataStart start = FindStart(source, Layout);
            next = StartGeneration(source, Layout, start, _post, _options, isFileBase: true);
        }
        catch (Exception exception)
        {
            // The file is saved, but the document keeps its state (its stat is the old one, so a disk check reports the change).
            completion.TrySetException(exception);
            return;
        }

        DropPast();
        DropFuture();
        _current = next;
        old.Dispose();
        LastNote = null;
        _stat = outcome.Stat;
        _baseVersion++;
        completion.TrySetResult();
    }

    /// <summary>The save failed (or was cancelled) on the background thread: the document is unchanged.</summary>
    private void FailSave(TaskCompletionSource completion, CancellationTokenSource linked, Exception exception)
    {
        linked.Dispose();
        _busy = false;
        if (exception is OperationCanceledException)
        {
            completion.TrySetCanceled();
        }
        else
        {
            completion.TrySetException(exception);
        }
    }
}
