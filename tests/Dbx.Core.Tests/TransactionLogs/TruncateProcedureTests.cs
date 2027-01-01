using System.Data.Common;
using Dbx.Core.TransactionLogs;

namespace Dbx.Core.Tests.TransactionLogs;

/// <summary>The order of the truncation steps and what happens when one fails or is cancelled, with a fake server.</summary>
public sealed class TruncateProcedureTests
{
    private const string Statement = "ALTER DATABASE [a]]b] SET RECOVERY FULL;";

    [Fact]
    public async Task A_chain_is_broken_and_the_model_set_back_when_allowed()
    {
        var server = new FakeServer();

        TruncateOutcome outcome = await RunAsync(server);

        Assert.Equal(new TruncateOutcome(TruncateKind.Truncated, 1000, 100, ChainBroken: true), outcome);
        Assert.Equal(["state", "simple", "shrink", "size", "shrink", "size", "shrink", "size", "model", "restore Full", "model"], server.Calls);
        Assert.Equal(RecoveryModel.Full, server.Model);
    }

    [Fact]
    public async Task A_bulk_logged_database_is_set_back_to_bulk_logged()
    {
        var server = new FakeServer(RecoveryModel.BulkLogged);

        await RunAsync(server);

        Assert.Contains("restore BulkLogged", server.Calls);
        Assert.Equal(RecoveryModel.BulkLogged, server.Model);
    }

    [Theory]
    [InlineData(LogBackupChain.InUse)]
    [InlineData(LogBackupChain.Unknown)]
    public async Task A_chain_that_may_not_be_broken_changes_nothing(LogBackupChain chain)
    {
        var server = new FakeServer(chain: chain);

        TruncateOutcome outcome = await RunAsync(server, mayBreakChain: false);

        Assert.Equal(new TruncateOutcome(TruncateKind.ChainInUse, 1000), outcome);
        Assert.Equal(["state"], server.Calls);
    }

    [Theory]
    [InlineData(RecoveryModel.Simple)]
    [InlineData(RecoveryModel.Full)]
    public async Task Without_a_chain_the_model_is_never_touched(RecoveryModel model)
    {
        var server = new FakeServer(model, LogBackupChain.None);

        TruncateOutcome outcome = await RunAsync(server);

        Assert.Equal(TruncateKind.Truncated, outcome.Kind);
        Assert.False(outcome.ChainBroken);
        Assert.Equal(["state", "shrink", "size", "shrink", "size", "shrink", "size"], server.Calls);
    }

    [Fact]
    public async Task A_database_that_is_gone_or_has_a_reason_is_not_truncated()
    {
        var gone = new FakeServer { Gone = true };
        var refused = new FakeServer { Reason = "mirrored" };

        Assert.Equal(new TruncateOutcome(TruncateKind.NotTruncated, Message: "there is no such database"), await RunAsync(gone));
        Assert.Equal(new TruncateOutcome(TruncateKind.NotTruncated, 1000, Message: "mirrored"), await RunAsync(refused));
        Assert.Equal(["state"], refused.Calls);
    }

    [Theory]
    [InlineData(new long[] { 500, 300, 200, 100, 50 }, 4, 100L)]
    [InlineData(new long[] { 500, 500 }, 3, 500L)]
    [InlineData(new long[] { 1000 }, 2, 1000L)]
    [InlineData(new long[] { 1000, 100 }, 4, 100L)]
    public async Task Passes_stop_after_two_without_progress_and_after_four(long[] sizes, int passes, long after)
    {
        var server = new FakeServer(chain: LogBackupChain.None) { Sizes = sizes };

        TruncateOutcome outcome = await RunAsync(server);

        Assert.Equal(passes, server.Calls.Count(call => call == "shrink"));
        Assert.Equal(after, outcome.AfterBytes);
        Assert.Equal(after < 1000 ? TruncateKind.Truncated : TruncateKind.NotTruncated, outcome.Kind);
    }

    [Fact]
    public async Task The_reuse_wait_is_read_while_shrinking_and_reported()
    {
        var server = new FakeServer { Wait = "ACTIVE_TRANSACTION", Sizes = [1000] };

        TruncateOutcome outcome = await RunAsync(server);

        Assert.Equal(TruncateKind.NotTruncated, outcome.Kind);
        Assert.Equal("ACTIVE_TRANSACTION", outcome.ReuseWait);
        Assert.Equal("the log files did not get smaller", outcome.Message);
        Assert.True(outcome.ChainBroken);
    }

    [Fact]
    public async Task The_model_is_set_back_after_a_shrink_error()
    {
        var server = new FakeServer();
        server.OnShrink = () => throw new FakeDbException("shrink broke");

        TruncateOutcome outcome = await RunAsync(server);

        Assert.Equal(TruncateKind.Failed, outcome.Kind);
        Assert.Equal("shrink broke", outcome.Message);
        Assert.True(outcome.ChainBroken);
        Assert.Null(outcome.RestoreStatement);
        Assert.Equal(RecoveryModel.Full, server.Model);
    }

    [Fact]
    public async Task The_model_is_set_back_after_cancellation_during_shrink()
    {
        using var source = new CancellationTokenSource();
        var server = new FakeServer();
        server.OnShrink = () =>
        {
            source.Cancel();
            throw new FakeDbException("operation cancelled by user");
        };

        TruncateOutcome outcome = await RunAsync(server, token: source.Token);

        Assert.Equal(TruncateKind.Cancelled, outcome.Kind);
        Assert.Null(outcome.Message);
        Assert.True(outcome.ChainBroken);
        Assert.Equal(1000, outcome.AfterBytes);
        Assert.Equal(RecoveryModel.Full, server.Model);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task The_model_is_read_and_restored_after_an_error_or_cancellation_while_setting_simple(bool tookEffect, bool cancel)
    {
        using var source = new CancellationTokenSource();
        var server = new FakeServer();
        server.OnSimple = () =>
        {
            if (tookEffect)
            {
                server.Model = RecoveryModel.Simple;
            }

            if (cancel)
            {
                source.Cancel();
                throw new OperationCanceledException(source.Token);
            }

            throw new FakeDbException("alter broke");
        };

        TruncateOutcome outcome = await RunAsync(server, token: source.Token);

        Assert.Equal(cancel ? TruncateKind.Cancelled : TruncateKind.Failed, outcome.Kind);
        Assert.Equal(tookEffect, outcome.ChainBroken);
        Assert.Contains("model", server.Calls);
        // Also when the read shows FULL: the server may still be about to apply the change to SIMPLE.
        Assert.Contains("restore Full", server.Calls);
        Assert.DoesNotContain("shrink", server.Calls);
        Assert.Equal(RecoveryModel.Full, server.Model);
    }

    [Fact]
    public async Task Restoring_is_retried_on_a_new_connection()
    {
        var server = new FakeServer { RestoreFailures = 2 };

        TruncateOutcome outcome = await RunAsync(server);

        Assert.Equal(TruncateKind.Truncated, outcome.Kind);
        Assert.Null(outcome.RestoreStatement);
        Assert.Equal(
            ["model", "restore Full", "reconnect", "model", "restore Full", "reconnect", "model", "restore Full", "model"],
            server.Calls.SkipWhile(call => call != "model"));
        Assert.Equal(RecoveryModel.Full, server.Model);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_restore_that_keeps_failing_gives_the_statement_even_when_cancelled(bool cancel)
    {
        using var source = new CancellationTokenSource();
        var server = new FakeServer { RestoreFailures = int.MaxValue };
        if (cancel)
        {
            server.OnShrink = () =>
            {
                source.Cancel();
                source.Token.ThrowIfCancellationRequested();
            };
        }

        TruncateOutcome outcome = await RunAsync(server, token: source.Token);

        Assert.Equal(cancel ? TruncateKind.Cancelled : TruncateKind.Truncated, outcome.Kind);
        Assert.Equal(Statement, outcome.RestoreStatement);
        Assert.True(outcome.ChainBroken);
        Assert.Equal("the recovery model could not be set back: restore broke", outcome.Message);
        Assert.Equal(TruncateProcedure.RestoreAttempts, server.Calls.Count(call => call == "restore Full"));
    }

    [Fact]
    public async Task A_model_that_can_never_be_read_counts_as_broken_and_gives_the_statement()
    {
        var server = new FakeServer { FailReconnect = true };
        server.OnSimple = () => throw new FakeDbException("connection lost");
        server.OnReadModel = () => throw new FakeDbException("still lost");

        TruncateOutcome outcome = await RunAsync(server);

        Assert.Equal(TruncateKind.Failed, outcome.Kind);
        Assert.True(outcome.ChainBroken);
        Assert.Equal(Statement, outcome.RestoreStatement);
        Assert.StartsWith("connection lost; the recovery model could not be set back: ", outcome.Message);
    }

    [Fact]
    public async Task Cancellation_before_anything_changed_throws()
    {
        using var source = new CancellationTokenSource();
        var server = new FakeServer();
        server.OnState = source.Cancel;

        await Assert.ThrowsAsync<OperationCanceledException>(() => RunAsync(server, token: source.Token));

        Assert.Equal(["state"], server.Calls);
    }

    private static Task<TruncateOutcome> RunAsync(FakeServer server, bool mayBreakChain = true, CancellationToken token = default) =>
        TruncateProcedure.RunAsync(server, mayBreakChain, TimeSpan.Zero, token);

    private sealed class FakeDbException(string message) : DbException(message);

    private sealed class FakeServer(RecoveryModel model = RecoveryModel.Full, LogBackupChain chain = LogBackupChain.InUse) : ITruncateSteps
    {
        private readonly RecoveryModel original = model;
        private int passes;

        public List<string> Calls { get; } = [];

        public RecoveryModel Model { get; set; } = model;

        public bool Gone { get; init; }

        public string? Reason { get; init; }

        public string? Wait { get; init; }

        // The size after each pass; the last one stays.
        public long[] Sizes { get; init; } = [100];

        public int RestoreFailures { get; set; }

        public bool FailReconnect { get; init; }

        public Action? OnState { get; set; }

        public Action? OnSimple { get; set; }

        public Action? OnShrink { get; set; }

        public Action? OnReadModel { get; set; }

        public Task<TransactionLogInfo?> ReadStateAsync(CancellationToken token)
        {
            Calls.Add("state");
            OnState?.Invoke();
            return Task.FromResult(Gone ? null : new TransactionLogInfo("a]b", original, 1000, 500, chain, null, Reason));
        }

        public Task SetSimpleAsync(CancellationToken token)
        {
            Calls.Add("simple");
            OnSimple?.Invoke();
            Model = RecoveryModel.Simple;
            return Task.CompletedTask;
        }

        public Task ShrinkPassAsync(CancellationToken token)
        {
            Calls.Add("shrink");
            OnShrink?.Invoke();
            passes++;
            return Task.CompletedTask;
        }

        public Task<(long? TotalBytes, string? ReuseWait)> ReadLogAsync(CancellationToken token)
        {
            Calls.Add("size");
            long size = passes == 0 ? 1000 : Sizes[Math.Min(passes, Sizes.Length) - 1];
            return Task.FromResult<(long?, string?)>((size, Wait));
        }

        public Task<RecoveryModel> ReadRecoveryModelAsync(CancellationToken token)
        {
            Assert.False(token.CanBeCanceled);
            Calls.Add("model");
            OnReadModel?.Invoke();
            return Task.FromResult(Model);
        }

        public Task RestoreRecoveryModelAsync(RecoveryModel model, CancellationToken token)
        {
            Assert.False(token.CanBeCanceled);
            Calls.Add("restore " + model);
            if (RestoreFailures > 0)
            {
                RestoreFailures--;
                throw new FakeDbException("restore broke");
            }

            Model = model;
            return Task.CompletedTask;
        }

        public Task ReconnectAsync(CancellationToken token)
        {
            Calls.Add("reconnect");
            return FailReconnect ? throw new DbxException("cannot open") : Task.CompletedTask;
        }
    }
}
