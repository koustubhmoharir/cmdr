using Cleanup.Core.Config;

namespace Cleanup.Core.Categories;

/// <summary>The logs of worker agents: each file in <c>/tmp/worker-agent-logs-*</c>. They cannot be rebuilt.</summary>
public sealed class WorkerLogsCategory : CleanupCategory
{
    public override string Id => "workerLogs";

    public override string Title => "Worker agent logs";

    public override string Why => "Logs of worker agents that finished more than a week ago.";

    public override string Cost => "The logs are lost; they cannot be rebuilt.";

    public override bool Rebuildable => false;

    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Linux];

    public override TimeSpan DefaultIdle => TimeSpan.FromDays(7);

    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment) =>
        [Path.Join(environment.Platform.TempFolder, "worker-agent-logs-*")];

    internal override bool AcceptsFolder(string folder) => CategoryHelpers.NameOf(folder).StartsWith("worker-agent-logs-", StringComparison.Ordinal);

    internal override string ExpectedFolder => "a folder named worker-agent-logs-…";

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        folders.SelectMany(CategoryHelpers.FilesBelow);

    internal override bool ConditionHolds(string path, CleanupEnvironment environment) => CategoryHelpers.IsFile(path);
}
