namespace Shared.Core;

/// <summary>
/// The questions a <see cref="FileJob"/> asks while it runs. Both methods are called on the job's worker thread, and may block until the
/// user answers.
/// </summary>
public interface IFileJobHost
{
    /// <summary>Asks what to do when a source's target name is already taken.</summary>
    /// <returns>The answer. An answer with <see cref="ConflictAnswer.ForAll"/> applies to the later conflicts of the job.</returns>
    ConflictAnswer Resolve(FileConflict conflict);

    /// <summary>
    /// Asks whether a path may be touched. <paramref name="operation"/> is "move", "delete" or "overwrite". A top-level source is asked
    /// about before it is moved or deleted; a target is asked about before it is overwritten.
    /// </summary>
    /// <returns>Null to allow it, or the reason to refuse. A refused item is recorded as an error and left alone.</returns>
    string? Guard(string operation, string path);

    /// <summary>
    /// Asked once, at the end of a Trash job that was not cancelled, when some sources could not go to the Trash. Each item's
    /// <see cref="FileJobError.Message"/> says why.
    /// </summary>
    /// <returns>True to delete those items permanently, false to leave them where they are.</returns>
    bool DeletePermanently(IReadOnlyList<FileJobError> setAside);
}

/// <summary>A host that reviews conflicts in batches instead of through the legacy single-conflict callback.</summary>
public interface IConflictBatchHost : IFileJobHost
{
    /// <summary>Reviews a batch; decisions are keyed by the absolute source paths.</summary>
    ConflictResolution ResolveBatch(ConflictBatch batch);
}
