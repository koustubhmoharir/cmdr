namespace Shared.Core;

/// <summary>
/// A host for a job that must not stop to ask: removing the temporary folder of an extract. Nothing is refused, and a conflict is skipped,
/// which a delete never reaches.
/// </summary>
internal sealed class NoQuestionsHost : IFileJobHost
{
    public ConflictAnswer Resolve(FileConflict conflict) => new(ConflictChoice.Skip, ForAll: false);

    public string? Guard(string operation, string path) => null;

    public bool DeletePermanently(IReadOnlyList<FileJobError> setAside) => false;
}
