using System.Globalization;

namespace Shared.Core;

/// <summary>
/// Extracts one archive into the destination folder, for a <see cref="FileJobKind.Extract"/> job. The archive is read twice: a scan that
/// counts what it holds, and the unpacking, which applies the same rules again to what it reads now, in case the file changed. The entries
/// are unpacked into a temporary folder in the target, already in the chosen layout. Then that folder's contents are moved into the target
/// by the move job, so that its conflicts, merges and open-document checks apply as for a move, and the messages name the archive.
/// </summary>
/// <remarks>
/// The temporary folder is removed in all cases. A failure or a cancel before the move places nothing, and the folders that this run
/// created are removed. A refused entry is reported and the rest is extracted, but a damaged archive, a wrong checksum, too much data, a
/// password or a full disk stops the whole extraction.
/// </remarks>
internal sealed partial class ArchiveExtractRun
{
    /// <summary>How many refused entries are reported one by one. The rest are counted in one message.</summary>
    private const int ErrorLimit = 100;
    private const string StagingPrefix = ".termex-";
    private const string StagingSuffix = ".tmp";
    private const int StagingHexLength = 8;

    private readonly FileJobRequest _request;
    private readonly IFileJobHost _host;
    private readonly FileJobProgress _progress;
    private readonly CancellationToken _cancel;
    private readonly bool _caseInsensitive;
    private readonly List<FileJobError> _errors = [];
    private readonly List<string> _createdFolders = [];
    private IReadOnlyList<ArchiveRefusal> _refusals = [];
    private string _archive = "";
    private string _target = "";
    private string _staging = "";

    /// <summary>The path that the temporary folder shows as: the archive, or the folder of the archive that a selection is taken from.</summary>
    private string _display = "";

    /// <summary>A selection is always placed as it is, so the layout of the options only applies to a whole archive.</summary>
    private ArchiveLayout Layout => _request.Extract!.Selection is null ? _request.Extract.Layout : ArchiveLayout.AsIs;

    /// <param name="request">The extract. Its sources hold the one archive, and its destination is the target folder.</param>
    /// <param name="host">Answers the questions of the move, as for any file job.</param>
    /// <param name="progress">Receives the progress of the unpacking.</param>
    /// <param name="cancel">Cancels the job.</param>
    /// <param name="caseInsensitive">The case rule for names. Null uses the rule of this system; a test may give another.</param>
    internal ArchiveExtractRun(FileJobRequest request, IFileJobHost host, FileJobProgress progress, CancellationToken cancel, bool? caseInsensitive = null)
    {
        _request = request;
        _host = host;
        _progress = progress;
        _cancel = cancel;
        _caseInsensitive = caseInsensitive ?? ArchivePlanner.DefaultCaseInsensitive;
    }

    /// <summary>Runs the extract. Expected failures and cancellation are reported in the result, and nothing is thrown for them.</summary>
    internal FileJobResult Execute()
    {
        FileJobResult? moved = null;
        bool cancelled = false;
        ArchiveSelection? selection = _request.Extract!.Selection;
        try
        {
            _archive = FullPath(_request.Sources[0]);
            _target = FullPath(_request.Destination!);

            // Messages name the archive and the selected folder, where the staging folder would otherwise show.
            _display = selection is null || selection.BaseFolder.Length == 0 ? _archive : Path.Join(_archive, selection.BaseFolder);
            if (CheckNewName())
            {
                ArchiveContents contents = selection is null
                    ? ArchiveContents.Read(_archive, _cancel, _caseInsensitive)
                    : selection.Scan(_caseInsensitive);
                if (Prepare(contents))
                {
                    Unpack(contents, selection);
                    moved = MoveIntoTarget();
                }
            }
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        catch (ArchiveException ex)
        {
            _errors.Add(new FileJobError(_archive, ex.Message));
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            _errors.Add(new FileJobError(_archive, $"Cannot extract '{Path.GetFileName(_archive)}': {ex.Message}"));
        }
        finally
        {
            selection?.Dispose();
            RemoveStaging();
            if (moved is not { Created.Count: > 0 })
            {
                RemoveCreatedFolders();
            }

            _progress.SetCurrent(null);
        }

        return BuildResult(moved, cancelled);
    }

    /// <summary>The name of a new folder is checked the way a new folder's name is, before anything is read.</summary>
    private bool CheckNewName()
    {
        ExtractOptions options = _request.Extract!;
        if (Layout != ArchiveLayout.NewFolder)
        {
            return true;
        }

        string? problem = FileOperations.CheckName(options.NewName ?? string.Empty);
        if (problem is null)
        {
            return true;
        }

        _errors.Add(new FileJobError(_target, problem));
        return false;
    }

    /// <summary>
    /// Checks the target and the space, creates the target when asked, and creates the temporary folder. Returns false, having recorded
    /// the reason, when nothing may be written.
    /// </summary>
    private bool Prepare(ArchiveContents contents)
    {
        if (!Directory.Exists(_target) && !_request.CreateDestination)
        {
            Fail(_target, $"Cannot extract into '{_target}' because it is not an existing folder.");
            return false;
        }

        // The space is checked before the target is created, so that a refusal creates nothing.
        if (contents.TotalSize > 0 && FreeSpace(_target) is { } free && contents.TotalSize > free)
        {
            Fail(_target, $"Cannot extract '{Path.GetFileName(_archive)}' because it needs {contents.TotalSize.ToString("N0", CultureInfo.InvariantCulture)} bytes, and only {free.ToString("N0", CultureInfo.InvariantCulture)} bytes are free in '{_target}'.");
            return false;
        }

        if (!Directory.Exists(_target))
        {
            CreateTarget();
        }

        _staging = Path.Join(_target, StagingPrefix + Guid.NewGuid().ToString("N")[..StagingHexLength] + StagingSuffix);
        UnixOwnership.CreateDirectory(_staging);
        return true;
    }

    /// <summary>Creates the target and its missing parents. Each folder is recorded before it is made, so that a failure removes it.</summary>
    private void CreateTarget()
    {
        var missing = new List<string>();
        for (string? folder = _target; folder is not null && !Directory.Exists(folder); folder = Path.GetDirectoryName(folder))
        {
            missing.Add(folder);
        }

        missing.Reverse();
        _createdFolders.AddRange(missing);
        UnixOwnership.CreateDirectory(_target);
    }

    /// <summary>The move of the unpacked entries into the target. It is a move job, given a host that names the archive, not the temporary folder.</summary>
    private FileJobResult? MoveIntoTarget()
    {
        List<string> children = Directory.EnumerateFileSystemEntries(_staging)
            .OrderBy(path => Path.GetFileName(path), StringComparer.Ordinal)
            .ToList();
        if (children.Count == 0)
        {
            return null;
        }

        var paths = new ExtractPaths(_staging, _display);
        var request = new FileJobRequest(FileJobKind.Move, children, _target);
        IFileJobHost host = _host is IConflictBatchHost batch ? new ExtractBatchHost(batch, paths) : new ExtractHost(_host, paths);
        return new FileJobRun(request, host, new FileJobProgress(), _cancel).Execute();
    }

    /// <summary>
    /// Removes the temporary folder with everything in it, as a delete does: links are removed, not followed. It is run without a
    /// cancellation, so that it happens after a cancel too.
    /// </summary>
    private void RemoveStaging()
    {
        if (_staging.Length == 0 || !Directory.Exists(_staging))
        {
            return;
        }

        FileJobResult removed = FileJob.Run(
            new FileJobRequest(FileJobKind.Delete, [_staging], Destination: null),
            new NoQuestionsHost(),
            new FileJobProgress(),
            CancellationToken.None);
        foreach (FileJobError error in removed.Errors)
        {
            _errors.Add(new FileJobError(error.Path, "Some of the extracted items could not be removed: " + error.Message));
        }
    }

    /// <summary>Removes the folders this run created, deepest first. A folder that is not empty is kept.</summary>
    private void RemoveCreatedFolders()
    {
        for (int i = _createdFolders.Count - 1; i >= 0; i--)
        {
            try
            {
                if (Directory.Exists(_createdFolders[i]))
                {
                    Directory.Delete(_createdFolders[i], recursive: false);
                }
            }
            catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
            {
                // Not empty, or not removable. It is left, and nothing was placed in it by this run.
            }
        }
    }

    private FileJobResult BuildResult(FileJobResult? moved, bool cancelled)
    {
        var paths = new ExtractPaths(_staging, _display);
        var errors = new List<FileJobError>();
        foreach (FileJobError error in _errors)
        {
            errors.Add(new FileJobError(paths.ToArchive(error.Path), paths.ToArchiveText(error.Message)));
        }

        for (int i = 0; i < Math.Min(_refusals.Count, ErrorLimit); i++)
        {
            errors.Add(new FileJobError(_archive, $"Left out '{_refusals[i].Name}', because it {_refusals[i].Reason}."));
        }

        if (_refusals.Count > ErrorLimit)
        {
            int more = _refusals.Count - ErrorLimit;
            errors.Add(new FileJobError(_archive, $"{more.ToString("N0", CultureInfo.InvariantCulture)} more entries were left out."));
        }

        int done = 0;
        int skipped = 0;
        IReadOnlyList<string> created = Array.Empty<string>();
        IReadOnlyList<(string From, string To)> renamed = Array.Empty<(string, string)>();
        if (moved is not null)
        {
            done = moved.Done;
            skipped = moved.Skipped;
            created = moved.Created;
            renamed = moved.Renamed;
            foreach (FileJobError error in moved.Errors)
            {
                errors.Add(new FileJobError(paths.ToArchive(error.Path), paths.ToArchiveText(error.Message)));
            }
        }

        bool wasCancelled = cancelled || (moved?.Cancelled ?? false);
        return new FileJobResult(done, skipped, errors, wasCancelled, created) { Renamed = renamed };
    }

    private void Fail(string path, string message) => _errors.Add(new FileJobError(path, message));

    /// <summary>The free space of the volume that the target is on, or the nearest folder above it that exists. Null when it is unknown.</summary>
    private static long? FreeSpace(string target)
    {
        string? folder = target;
        while (folder is not null && !Directory.Exists(folder))
        {
            folder = Path.GetDirectoryName(folder);
        }

        if (folder is null)
        {
            return null;
        }

        try
        {
            // NOT VERIFIED ON WINDOWS: a drive is asked by its root there, and by the folder itself on Unix.
            string drive = OperatingSystem.IsWindows() ? Path.GetPathRoot(folder)! : folder;
            return new DriveInfo(drive).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private static string FullPath(string path)
    {
        string full = Path.GetFullPath(path);
        string trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return trimmed.Length == 0 ? full : trimmed;
    }
}
