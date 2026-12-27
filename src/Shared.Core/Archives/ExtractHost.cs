namespace Shared.Core;

/// <summary>
/// The host the move of an extract is given. It answers for the caller's host, but it names the archive where the move names the temporary
/// folder, and it lets the move touch the temporary folder's own entries without asking. A move's other questions go to the caller as they
/// are, so an open document is still refused.
/// </summary>
internal class ExtractHost(IFileJobHost inner, ExtractPaths paths) : IFileJobHost
{
    public ConflictAnswer Resolve(FileConflict conflict) => inner.Resolve(paths.ToArchive(conflict));

    public string? Guard(string operation, string path) =>
        operation == "move" && paths.IsStaged(path) ? null : inner.Guard(operation, path);

    public bool DeletePermanently(IReadOnlyList<FileJobError> setAside) => inner.DeletePermanently(setAside);
}

/// <summary>The same host for a caller that reviews conflicts in batches: the batch names the archive, is of the extract kind, and its decisions come back keyed by the temporary folder.</summary>
internal sealed class ExtractBatchHost : ExtractHost, IConflictBatchHost
{
    private readonly IConflictBatchHost _batch;
    private readonly ExtractPaths _paths;

    public ExtractBatchHost(IConflictBatchHost inner, ExtractPaths paths) : base(inner, paths)
    {
        _batch = inner;
        _paths = paths;
    }

    public ConflictResolution ResolveBatch(ConflictBatch batch)
    {
        IReadOnlyList<FileConflict> items = batch.Items.Select(item => _paths.ToArchive(item)).ToArray();
        ConflictResolution answer = _batch.ResolveBatch(batch with { Kind = FileJobKind.Extract, Items = items });
        var decisions = answer.Decisions.ToDictionary(pair => _paths.ToStaging(pair.Key), pair => pair.Value);
        return new ConflictResolution(decisions, answer.Cancel);
    }
}
