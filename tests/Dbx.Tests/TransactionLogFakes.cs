using Dbx.Core.Config;
using Dbx.Core.TransactionLogs;
using Dbx.Tui;

namespace Dbx.Tests;

/// <summary>One load of the fake loader, which ends when the test says so. The gate does not follow the token.</summary>
internal sealed class FakeLogLoad(CancellationToken token)
{
    public CancellationToken Token { get; } = token;

    public TaskCompletionSource<IReadOnlyList<TransactionLogInfo>> Gate { get; } = new();

    public void Complete(params TransactionLogInfo[] databases) => Gate.TrySetResult(databases);

    public void Fail(string message) => Gate.TrySetException(new Dbx.Core.DbxException(message));
}

/// <summary>One truncation asked of the fake loader, which ends when the test says so, as the core ends after the recovery model is set back.</summary>
internal sealed class FakeTruncation(string database, bool mayBreakChain, CancellationToken token)
{
    public string Database { get; } = database;

    public bool MayBreakChain { get; } = mayBreakChain;

    public CancellationToken Token { get; } = token;

    public TaskCompletionSource<TruncateOutcome> Gate { get; } = new();

    public void Complete(TruncateOutcome outcome) => Gate.TrySetResult(outcome);
}

/// <summary>A loader driven by gates. The truncations are asked from pool threads, so the lists are locked.</summary>
internal sealed class FakeTransactionLogLoader : ITransactionLogLoader
{
    private readonly List<FakeLogLoad> _loads = [];
    private readonly List<FakeTruncation> _truncations = [];

    public IReadOnlyList<FakeLogLoad> Loads
    {
        get
        {
            lock (_loads)
            {
                return _loads.ToArray();
            }
        }
    }

    public IReadOnlyList<FakeTruncation> Truncations
    {
        get
        {
            lock (_truncations)
            {
                return _truncations.ToArray();
            }
        }
    }

    public bool Supports(ConnectionSpec spec) => true;

    public Task<IReadOnlyList<TransactionLogInfo>> LoadAsync(ConnectionSpec spec, CancellationToken token)
    {
        var load = new FakeLogLoad(token);
        lock (_loads)
        {
            _loads.Add(load);
        }

        return load.Gate.Task;
    }

    public Task<TruncateOutcome> TruncateAsync(ConnectionSpec spec, string database, bool mayBreakChain, CancellationToken token)
    {
        var truncation = new FakeTruncation(database, mayBreakChain, token);
        lock (_truncations)
        {
            _truncations.Add(truncation);
        }

        return truncation.Gate.Task;
    }
}

/// <summary>The databases the tests use.</summary>
internal static class LogFixtures
{
    public const long MB = 1024 * 1024;

    public const long GB = 1024 * MB;

    public static TransactionLogInfo Database(
        string name,
        long? total,
        RecoveryModel model = RecoveryModel.Simple,
        LogBackupChain chain = LogBackupChain.None,
        long? used = null,
        string? wait = null,
        string? reason = null) => new(name, model, total, used, chain, wait, reason);

    // In the order of the tab: sales (FULL, chain in use), hr (SIMPLE), archive (read-only), broken (unknown size).
    public static TransactionLogInfo Sales => Database("sales", 48 * GB + 205 * MB, RecoveryModel.Full, LogBackupChain.InUse, GB, "LOG_BACKUP");

    public static TransactionLogInfo Hr => Database("hr", 6 * GB, used: 12 * MB);

    public static TransactionLogInfo Archive => Database("archive", GB, RecoveryModel.BulkLogged, LogBackupChain.Unknown, 5 * MB, reason: "read-only");

    public static TransactionLogInfo Broken => Database("broken", null, reason: "the database is OFFLINE");

    public static TransactionLogInfo[] Four => [Archive, Broken, Hr, Sales];
}
