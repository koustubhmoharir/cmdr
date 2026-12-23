using System.Security.Cryptography;
using Csvedit.Core.Csv;
using Csvedit.Core.Formulas;
using Shared.Core;

namespace Csvedit.Core.Document;

public sealed partial class CsvDocument
{
    /// <summary>
    /// Writes the document to a new temp file and makes that the base of a new generation, indexed completely before it becomes current.
    /// The edits so far stay in the old generation, which is kept for undo (in memory, up to the memory budget). Use it when
    /// <see cref="NeedsConsolidation"/> is true, or before a bulk operation.
    /// </summary>
    /// <remarks>
    /// The work runs on a background task; <see cref="IsBusy"/> is true until it completes, and the returned task completes on the UI thread after
    /// the swap. A failed or cancelled consolidation deletes its temp file and changes nothing. Redo steps of the replaced overlay are dropped, and
    /// the newer generations (from undo) are dropped with their files.
    /// </remarks>
    /// <param name="cancellation">
    /// Cancels the write until its result is applied: a cancel before the swap leaves the document unchanged, and the task is then cancelled.
    /// </param>
    /// <exception cref="InvalidOperationException">
    /// The file is still being read (the index is not complete), it could not be read, a save or generation write is running, or the document is disposed.
    /// </exception>
    /// <exception cref="FileChangedException">The file changed on disk before the snapshot for the write could be taken.</exception>
    public Task ConsolidateAsync(CancellationToken cancellation = default)
    {
        PrepareGeneration();
        Generation state = _current;
        OverlayCapture capture = Overlay.Capture();
        CsvLayout layout = WrittenLayout(state, Layout, capture);
        int baseRows = state.Index.RowCount;
        TempFolder folder = Folder();

        return RunGeneration<bool>(token =>
        {
            string target = folder.NewFilePath("generation");
            try
            {
                WriteDocument(state, layout, capture, baseRows, target, token);
                token.ThrowIfCancellationRequested();
                return (true, IndexWritten(target, layout));
            }
            catch
            {
                DeleteFile(target);
                throw;
            }
        }, transformed: false, cancellation);
    }

    /// <summary>
    /// A bulk operation as a generation: the transform reads the document's rows as they are (the base, or the document written to a
    /// temp file when the overlay has edits) and writes its result to a new temp file, which becomes the current generation. The previous
    /// generation, with its edits and undo log, is kept: one <see cref="Undo"/> returns to exactly the state before the transform.
    /// </summary>
    /// <typeparam name="T">The transform's result, returned to the caller.</typeparam>
    /// <param name="transform">
    /// Reads the source stream (the whole file, with its skipped lines and header, from the start) and writes the complete new file to the target
    /// stream. The arguments are the source, the target, the layout and where the data rows of the source start. It runs on a background thread
    /// and must not touch the document.
    /// </param>
    /// <param name="cancellation">
    /// Cancels the operation until its result is applied: a cancel before the completion runs on the UI thread leaves the document unchanged, and
    /// the task is then cancelled. Once the result is applied, the cancel has no effect.
    /// </param>
    /// <exception cref="InvalidOperationException">As for <see cref="ConsolidateAsync"/>.</exception>
    /// <exception cref="FileChangedException">As for <see cref="ConsolidateAsync"/>.</exception>
    public Task<T> TransformAsync<T>(Func<Stream, Stream, CsvLayout, DataStart, T> transform, CancellationToken cancellation = default) =>
        TransformAsync(transform, cancellation, rewriteFormulas: null);

    /// <summary>Runs the transform with an optional formula rewrite at the generation swap.</summary>
    private Task<T> TransformAsync<T>(Func<Stream, Stream, CsvLayout, DataStart, T> transform, CancellationToken cancellation,
        Func<FormulaSet, FormulaSet>? rewriteFormulas)
    {
        ArgumentNullException.ThrowIfNull(transform);
        PrepareGeneration();
        Generation state = _current;
        OverlayCapture? capture = Overlay.IsDirty ? Overlay.Capture() : null;
        CsvLayout layout = WrittenLayout(state, Layout, capture);
        int baseRows = state.Index.RowCount;
        TempFolder folder = Folder();

        return RunGeneration<T>(token =>
        {
            string? intermediate = null;
            string output = folder.NewFilePath("generation");
            try
            {
                DataStart start = state.Start;
                if (capture is not null)
                {
                    intermediate = folder.NewFilePath("written");
                    WriteDocument(state, layout, capture, baseRows, intermediate, token);
                    using Stream probe = new FileStream(intermediate, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    start = DataStart.Find(probe, layout);
                }

                token.ThrowIfCancellationRequested();
                T value;
                using (Stream input = intermediate is null ? state.Source.OpenRead() : new FileStream(intermediate, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var target = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    value = transform(input, target, layout, start);
                }

                token.ThrowIfCancellationRequested();
                return (value, IndexWritten(output, layout));
            }
            catch
            {
                DeleteFile(output);
                throw;
            }
            finally
            {
                if (intermediate is not null) DeleteFile(intermediate);
            }
        }, transformed: true, cancellation, rewriteFormulas);
    }

    /// <summary>The checks shared by the generation operations, and the snapshot of the file when its base is still the file.</summary>
    private void PrepareGeneration()
    {
        ThrowIfUnusable();
        if (!Index.Complete) throw new InvalidOperationException("The file is still being read.");
        if (Index.Failure is not null) throw new InvalidOperationException("The document cannot be written: it could not be read.");
        if (_current.Source is FileSource) TakeSnapshot();
    }

    /// <summary>
    /// Runs a generation's background work and completes on the UI thread with its result: the work returns the value and the written file
    /// (indexed); the swap then makes the file the current generation. A failure is posted as such, and a cancellation (of the work, or before the
    /// swap, see <see cref="CompleteGeneration{T}"/>) completes the task as cancelled. Either way the work's files are deleted.
    /// </summary>
    private Task<T> RunGeneration<T>(Func<CancellationToken, (T Value, Written Written)> work, bool transformed, CancellationToken cancellation,
        Func<FormulaSet, FormulaSet>? rewriteFormulas = null)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _lifetime.Token);
        _busy = true;
        _ = Task.Run(() =>
        {
            (T Value, Written Written) result;
            try
            {
                result = work(linked.Token);
            }
            catch (Exception exception)
            {
                _post(() => FailGeneration(completion, linked, exception));
                return;
            }

            _post(() => CompleteGeneration(result.Value, result.Written, transformed, completion, linked, rewriteFormulas));
        });
        return completion.Task;
    }

    /// <summary>
    /// The generation's write finished, on the UI thread: it becomes current; the old one is kept for undo; the newer ones are dropped. A cancellation
    /// that arrived before this swap (the caller's token, or the document's disposal) wins: the written file is deleted, the task is cancelled, and
    /// the document is unchanged. Because the cancel and this completion both run on the UI thread, a cancel made before the swap is always honoured.
    /// </summary>
    private void CompleteGeneration<T>(T value, Written written, bool transformed, TaskCompletionSource<T> completion,
        CancellationTokenSource linked, Func<FormulaSet, FormulaSet>? rewriteFormulas)
    {
        bool cancelled = linked.IsCancellationRequested;
        linked.Dispose();
        _busy = false;
        if (_disposed || cancelled)
        {
            DeleteFile(written.Path);
            completion.TrySetCanceled();
            return;
        }

        Generation next;
        try
        {
            FormulaSet initialFormulas = rewriteFormulas?.Invoke(Formulas) ?? Formulas;
            next = new Generation(new TempFileSource(written.Path), written.Start, written.SkipLines, written.Index, new CancellationTokenSource(),
                false, Layout.Format, _options, initialFormulas, transformed) { Place = transformed ? Cursor?.Invoke() : null };
        }
        catch (Exception exception)
        {
            DeleteFile(written.Path);
            completion.TrySetException(exception);
            return;
        }

        Generation retired = _current;
        retired.ForgetCollapsedStructure();
        retired.Overlay?.DropRedo();
        retired.Deactivate();
        _past.Add(retired);
        _current = next;
        TrackStructure();
        if (transformed) StructureVersion++;
        if (Formulas != retired.Overlay?.Formulas) LastCommittedFormulas = null;
        DropFuture();
        LastNote = null;
        _baseVersion++;
        EnforceMemory();
        EnforceDisk();
        completion.TrySetResult(value);
    }

    /// <summary>The generation's work failed or was cancelled: the document is unchanged.</summary>
    private void FailGeneration<T>(TaskCompletionSource<T> completion, CancellationTokenSource linked, Exception exception)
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

    /// <summary>Writes the document (the captured overlay over the base) to a new file. Uses only the capture and the base streams.</summary>
    private static void WriteDocument(Generation state, CsvLayout layout, OverlayCapture capture, int baseRows, string target, CancellationToken cancellation)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using Stream baseStream = state.Source.OpenRead();
        using var baseRecords = new BaseReader(state.Source, layout.Format, state.Index);
        using var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var hashing = new HashingStream(destination, hash, cancellation);
        DocumentWriter.Write(baseStream, hashing, layout, state.Start, capture, baseRows, baseRecords.Record);
        hashing.Flush();
    }

    /// <summary>Reads a written file's data start and builds its complete index (on the calling, background, thread).</summary>
    private static Written IndexWritten(string path, CsvLayout layout)
    {
        DataStart start;
        using (Stream probe = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            start = DataStart.Find(probe, layout);
        }

        RecordIndex index;
        using (Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            index = RecordIndex.Build(stream, layout.Format, start);
        }

        if (index.Failure is { } failure) throw new IOException("The written file could not be read.", failure);
        return new Written(path, start, layout.SkipLines, index);
    }

    private static void DeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Left behind: the file is in the temp folder of this document, which is deleted on disposal.
        }
        catch (UnauthorizedAccessException)
        {
            // Left behind, as for IOException.
        }
    }

    /// <summary>A file written for a generation, with its data start and its complete index.</summary>
    private sealed record Written(string Path, DataStart Start, int SkipLines, RecordIndex Index);
}
