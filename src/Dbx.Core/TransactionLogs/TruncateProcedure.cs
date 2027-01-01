namespace Dbx.Core.TransactionLogs;

/// <summary>
/// The steps of truncating one database's log on the server. The order of the steps and what happens when one fails are in
/// <see cref="TruncateProcedure"/>.
/// </summary>
internal interface ITruncateSteps
{
    /// <summary>The database's current state; null when there is no such user database.</summary>
    Task<TransactionLogInfo?> ReadStateAsync(CancellationToken token);

    /// <summary>Sets the recovery model to SIMPLE. No timeout.</summary>
    Task SetSimpleAsync(CancellationToken token);

    /// <summary>One pass: a checkpoint, then a shrink of each log file. No timeout.</summary>
    Task ShrinkPassAsync(CancellationToken token);

    /// <summary>The total size of the log files and the reuse wait (null for NOTHING).</summary>
    Task<(long? TotalBytes, string? ReuseWait)> ReadLogAsync(CancellationToken token);

    /// <summary>The recovery model as <c>sys.databases</c> has it now.</summary>
    Task<RecoveryModel> ReadRecoveryModelAsync(CancellationToken token);

    /// <summary>Sets the recovery model back, with a bounded timeout.</summary>
    Task RestoreRecoveryModelAsync(RecoveryModel model, CancellationToken token);

    /// <summary>Drops the current connection and opens another.</summary>
    Task ReconnectAsync(CancellationToken token);
}

/// <summary>
/// Truncates one database's log through <see cref="ITruncateSteps"/>. Once the recovery model may have been changed, it is always set
/// back, and from that point no exception leaves: the outcome carries what the user has to know.
/// </summary>
internal static class TruncateProcedure
{
    public const int MaxPasses = 4;

    /// <summary>
    /// The passes in a row without progress that end the shrinking. One is not enough: when the active part of the log is at the end of the
    /// file, a pass only moves it to the start, and the next one frees the space.
    /// </summary>
    public const int IdlePasses = 2;

    public const int RestoreAttempts = 5;

    /// <summary>The wait between two attempts to set the recovery model back.</summary>
    public static readonly TimeSpan RestoreDelay = TimeSpan.FromSeconds(1);

    /// <summary>Runs the truncation.</summary>
    /// <param name="steps">The steps on the server.</param>
    /// <param name="mayBreakChain">True when the user accepts that the log backup chain ends.</param>
    /// <param name="restoreDelay">The wait between restore attempts.</param>
    /// <param name="token">Cancels the work. Before anything changed this throws; afterwards the outcome says Cancelled.</param>
    public static async Task<TruncateOutcome> RunAsync(ITruncateSteps steps, bool mayBreakChain, TimeSpan restoreDelay, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        TransactionLogInfo? info = await steps.ReadStateAsync(token).ConfigureAwait(false);
        if (info is null)
        {
            return new TruncateOutcome(TruncateKind.NotTruncated, Message: "there is no such database");
        }

        if (info.Reason is not null)
        {
            return new TruncateOutcome(TruncateKind.NotTruncated, BeforeBytes: info.TotalBytes, Message: info.Reason);
        }

        bool breakChain = info.Chain != LogBackupChain.None;
        if (breakChain && !mayBreakChain)
        {
            return new TruncateOutcome(TruncateKind.ChainInUse, BeforeBytes: info.TotalBytes);
        }

        token.ThrowIfCancellationRequested();

        long? before = info.TotalBytes;
        long? after = null;
        string? wait = null;
        TruncateKind kind;
        string? message = null;
        bool changed = false;
        try
        {
            if (breakChain)
            {
                await steps.SetSimpleAsync(token).ConfigureAwait(false);
                changed = true;
            }

            long? size = before;
            int idle = 0;
            for (int pass = 0; pass < MaxPasses; pass++)
            {
                token.ThrowIfCancellationRequested();
                await steps.ShrinkPassAsync(token).ConfigureAwait(false);
                (after, wait) = await steps.ReadLogAsync(token).ConfigureAwait(false);
                if (after < size)
                {
                    size = after;
                    idle = 0;
                }
                else if (++idle == IdlePasses)
                {
                    break;
                }
            }

            kind = after < before ? TruncateKind.Truncated : TruncateKind.NotTruncated;
            if (kind == TruncateKind.NotTruncated)
            {
                message = "the log files did not get smaller";
            }
        }
        catch (Exception ex)
        {
            // Every exception is caught: leaving here would skip the restore or lose its result.
            kind = token.IsCancellationRequested || ex is OperationCanceledException ? TruncateKind.Cancelled : TruncateKind.Failed;
            message = kind == TruncateKind.Failed ? ex.Message : null;
        }

        string? restoreStatement = null;
        if (breakChain)
        {
            // Also when the change to SIMPLE threw or was cancelled: it may have taken effect.
            Restore restore = await RestoreAsync(steps, info.RecoveryModel, trustRead: changed, restoreDelay).ConfigureAwait(false);
            changed = changed || restore.FoundChanged != false;
            if (!restore.Restored)
            {
                restoreStatement = TransactionLogSql.SetRecovery(info.Database, info.RecoveryModel) + ";";
                string failure = "the recovery model could not be set back" + (restore.Error is null ? "" : ": " + restore.Error);
                message = message is null ? failure : message + "; " + failure;
            }
        }

        if (kind is TruncateKind.Failed or TruncateKind.Cancelled)
        {
            try
            {
                (after, wait) = await steps.ReadLogAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The size afterwards is only information; the last one read, if any, stands.
            }
        }

        return new TruncateOutcome(kind, before, after, wait, message, changed, restoreStatement);
    }

    // The first attempt uses the connection at hand, each later one a new connection. Done only when sys.databases shows the original.
    // trustRead is false when the change to SIMPLE did not report its end: the server may still be about to apply it, so the original model
    // is then set even when the read already shows it. The server runs the two changes one after the other.
    private static async Task<Restore> RestoreAsync(ITruncateSteps steps, RecoveryModel original, bool trustRead, TimeSpan delay)
    {
        bool? foundChanged = null;
        string? error = null;
        for (int attempt = 1; attempt <= RestoreAttempts; attempt++)
        {
            try
            {
                if (attempt > 1)
                {
                    await Task.Delay(delay).ConfigureAwait(false);
                    await steps.ReconnectAsync(CancellationToken.None).ConfigureAwait(false);
                }

                RecoveryModel current = await steps.ReadRecoveryModelAsync(CancellationToken.None).ConfigureAwait(false);
                foundChanged ??= current != original;
                if (trustRead && current == original)
                {
                    return new Restore(true, foundChanged, null);
                }

                await steps.RestoreRecoveryModelAsync(original, CancellationToken.None).ConfigureAwait(false);
                if (await steps.ReadRecoveryModelAsync(CancellationToken.None).ConfigureAwait(false) == original)
                {
                    return new Restore(true, foundChanged, null);
                }

                error = "the server still shows another recovery model";
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
        }

        return new Restore(false, foundChanged, error);
    }

    // FoundChanged: whether the first successful read showed another model than the original; null when none succeeded.
    private sealed record Restore(bool Restored, bool? FoundChanged, string? Error);
}
