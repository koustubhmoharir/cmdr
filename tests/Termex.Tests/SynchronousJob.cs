using Shared.Core;

namespace Termex.Tests;

/// <summary>
/// Runs a file job on the calling thread, for the browser's fake hosts: a conflict is skipped, and the guard is the test's. The real job runs in the
/// workspace, on its own thread (see WorkspaceJobTests).
/// </summary>
internal static class SynchronousJob
{
    public static FileJobResult Run(FileJobRequest request, Func<string, string, string?> guard)
    {
        var host = new Answers(guard);
        return FileJob.Run(request, host, new FileJobProgress(), CancellationToken.None);
    }

    private sealed class Answers(Func<string, string, string?> guard) : IFileJobHost
    {
        public ConflictAnswer Resolve(FileConflict conflict) => new(ConflictChoice.Skip, false);

        public string? Guard(string operation, string path) => guard(operation, path);

        public bool DeletePermanently(IReadOnlyList<FileJobError> setAside) => false;
    }
}
