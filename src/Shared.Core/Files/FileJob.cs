namespace Shared.Core;

/// <summary>
/// Copies, moves, deletes or trashes files and folders for the file browser, on a worker thread. It has no UI: each question goes to the
/// <see cref="IFileJobHost"/>, and progress goes to a <see cref="FileJobProgress"/> that the UI polls.
/// </summary>
/// <remarks>
/// The data rules hold for every cancellation and failure. A target name is written only by an atomic rename, so it never shows a partial
/// file, and an overwritten file is intact until its replacement is complete. A source is removed only after its copy is complete in place,
/// so an item is always in one place or both. A link is never followed: it is copied, moved or deleted as a link.
/// </remarks>
public static class FileJob
{
    /// <summary>
    /// Runs the job to its end, or until it is cancelled or the disk is full. Expected failures and cancellation are reported in the
    /// result, and nothing is thrown for them.
    /// </summary>
    /// <param name="request">The work to do.</param>
    /// <param name="host">Answers the questions that come up while the job runs. Called on this thread, and may block.</param>
    /// <param name="progress">Receives the progress. It may be polled from another thread.</param>
    /// <param name="cancellation">Cancels the job. It is checked between items and at least every 64 KiB of a copied file.</param>
    /// <exception cref="ArgumentNullException">An argument or a source is null.</exception>
    /// <exception cref="ArgumentException">A copy or move has no destination, or a delete or a move to the Trash has one.</exception>
    public static FileJobResult Run(FileJobRequest request, IFileJobHost host, FileJobProgress progress, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Sources);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(progress);
        foreach (string? source in request.Sources)
        {
            ArgumentNullException.ThrowIfNull(source);
        }

        if (request.Kind == FileJobKind.Extract)
        {
            if (request.Extract is null)
            {
                throw new ArgumentException("An extract needs its layout options.", nameof(request));
            }

            if (request.Sources.Count != 1)
            {
                throw new ArgumentException("An extract takes exactly one archive.", nameof(request));
            }

            if (request.Destination is null)
            {
                throw new ArgumentException("An extract needs a destination folder.", nameof(request));
            }

            return new ArchiveExtractRun(request, host, progress, cancellation).Execute();
        }

        if (request.Extract is not null)
        {
            throw new ArgumentException("Only an extract has layout options.", nameof(request));
        }

        if (request.ByFolderHandles && request.Kind != FileJobKind.Delete)
        {
            throw new ArgumentException("Only a delete goes by folder handles.", nameof(request));
        }

        if (request.Kind is FileJobKind.Delete or FileJobKind.Trash)
        {
            if (request.Destination is not null)
            {
                throw new ArgumentException("A delete or a move to the Trash has no destination.", nameof(request));
            }
        }
        else if (request.Destination is null)
        {
            throw new ArgumentException("A copy or a move needs a destination folder.", nameof(request));
        }

        return new FileJobRun(request, host, progress, cancellation).Execute();
    }
}
