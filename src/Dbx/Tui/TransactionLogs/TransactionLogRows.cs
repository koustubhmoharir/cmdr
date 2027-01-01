using System.Globalization;
using System.Text;
using Dbx.Core.Activity;
using Dbx.Core.TransactionLogs;
using Shared.Tui.Files;
using Shared.Tui.Grid;

namespace Dbx.Tui;

/// <summary>What happened, or happens, to one database's log in a truncation run.</summary>
/// <param name="Text">The text of the Result cell, before it is made one line.</param>
/// <param name="Outcome">The outcome of the core, or null while it runs and when it did not end with one.</param>
internal sealed record TransactionLogResult(string Text, TruncateOutcome? Outcome = null)
{
    /// <summary>The result of the database whose log is being truncated now.</summary>
    public static TransactionLogResult Running { get; } = new("truncating…");

    /// <summary>The user cancelled before anything had changed.</summary>
    public static TransactionLogResult Stopped { get; } = new("stopped");

    /// <summary>Whether the recovery model could not be set back, which the row must show so that it stands out.</summary>
    public bool NeedsAttention => Outcome?.RestoreStatement is not null;
}

/// <summary>One database as the Transaction logs tab shows it.</summary>
/// <param name="Info">The database and its log.</param>
/// <param name="Marked">Whether it is marked for truncating.</param>
/// <param name="Result">The result of the latest run that took it, or null.</param>
internal sealed record TransactionLogRow(TransactionLogInfo Info, bool Marked, TransactionLogResult? Result)
{
    /// <summary>Whether the log can be truncated, and so the row be marked.</summary>
    public bool CanTruncate => Info.Reason is null;
}

/// <summary>One cell: its text and how it is drawn.</summary>
internal readonly record struct TransactionLogCell(string Text, GridCellStyle Style = GridCellStyle.Normal);

/// <summary>What the status row says.</summary>
/// <param name="Marked">The marked databases.</param>
/// <param name="Hidden">The marked databases that the filter hides.</param>
/// <param name="TotalBytes">The size of the logs of all databases.</param>
/// <param name="Databases">The number of databases.</param>
/// <param name="Updated">When the last successful load ended; null before the first.</param>
/// <param name="Loading">A load runs.</param>
/// <param name="Progress">How far a run is, or null when none runs.</param>
/// <param name="Notice">The notice, or null.</param>
/// <param name="Error">The error of the last load, or null.</param>
internal sealed record TransactionLogStatus(
    int Marked,
    int Hidden,
    long TotalBytes,
    int Databases,
    DateTimeOffset? Updated,
    bool Loading,
    string? Progress,
    string? Notice,
    string? Error);

/// <summary>The counts of a run, for the notice at its end.</summary>
internal sealed record TransactionLogSummary(
    int Truncated = 0,
    long FreedBytes = 0,
    int NotTruncated = 0,
    int Failed = 0,
    int Stopped = 0,
    int NotStarted = 0,
    int NotSetBack = 0);

/// <summary>The Transaction logs tab's table and texts. Pure.</summary>
internal static class TransactionLogRows
{
    /// <summary>The column of the mark.</summary>
    public const int MarkColumn = 0;

    /// <summary>The column of the database's name.</summary>
    public const int DatabaseColumn = 1;

    /// <summary>The column of the log size.</summary>
    public const int SizeColumn = 3;

    /// <summary>The column of the used size.</summary>
    public const int UsedColumn = 4;

    /// <summary>The column of the result.</summary>
    public const int ResultColumn = 7;

    /// <summary>The most names a paragraph of the question lists.</summary>
    public const int NameLimit = 10;

    /// <summary>The column headers, in order.</summary>
    public static readonly IReadOnlyList<string> Headers =
        ["", "Database", "Recovery", "Log size", "Used", "Log backups", "Waiting for", "Result"];

    /// <summary>The order of the tab: the largest log first, unknown sizes last, then by name.</summary>
    public static IReadOnlyList<TransactionLogInfo> Sort(IEnumerable<TransactionLogInfo> databases) => databases
        .OrderBy(info => info.TotalBytes is null ? 1 : 0)
        .ThenByDescending(info => info.TotalBytes)
        .ThenBy(info => info.Database, StringComparer.OrdinalIgnoreCase)
        .ThenBy(info => info.Database, StringComparer.Ordinal)
        .ToList();

    /// <summary>Whether every word of the filter occurs in the name, ignoring case.</summary>
    public static bool Matches(string name, string filter) => filter
        .Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .All(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>The cells of a row, one for each header.</summary>
    public static IReadOnlyList<TransactionLogCell> Cells(TransactionLogRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        TransactionLogInfo info = row.Info;
        return
        [
            new TransactionLogCell(!row.CanTruncate ? string.Empty : row.Marked ? "☑" : "☐"),
            new TransactionLogCell(info.Database),
            new TransactionLogCell(Recovery(info.RecoveryModel)),
            new TransactionLogCell(Size(info.TotalBytes)),
            new TransactionLogCell(Size(info.UsedBytes)),
            LogBackups(info),
            info.ReuseWait is { } wait ? new TransactionLogCell(wait) : new TransactionLogCell(string.Empty, GridCellStyle.Dim),
            ResultCell(row),
        ];
    }

    /// <summary>The full text of a cell, for the copy: the result with its line breaks, the cell's text otherwise.</summary>
    public static string FullText(TransactionLogRow row, int column) =>
        column == ResultColumn && row.Result is { } result ? result.Text : Cells(row)[column].Text;

    /// <summary>The recovery model as SQL Server names it.</summary>
    public static string Recovery(RecoveryModel model) => model switch
    {
        RecoveryModel.Simple => "SIMPLE",
        RecoveryModel.BulkLogged => "BULK_LOGGED",
        RecoveryModel.Full => "FULL",
        _ => throw new ArgumentOutOfRangeException(nameof(model), model, null),
    };

    /// <summary>A size, or <c>?</c> when it is not known.</summary>
    public static string Size(long? bytes) => bytes is { } known ? ByteSize.Format(known, CultureInfo.InvariantCulture) : "?";

    /// <summary>The result of an outcome.</summary>
    public static TransactionLogResult ResultOf(TruncateOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        string text = outcome.Kind switch
        {
            TruncateKind.Truncated => $"{Size(outcome.BeforeBytes)} → {Size(outcome.AfterBytes)}",
            TruncateKind.NotTruncated => (outcome.Message ?? "not truncated")
                + (outcome.ReuseWait is { } wait ? $", held by {wait}" : string.Empty),
            TruncateKind.ChainInUse => "a log backup chain has started since; press F5 again",
            TruncateKind.Failed => $"failed: {outcome.Message}",
            TruncateKind.Cancelled => "stopped",
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome.Kind, "The outcome is not known."),
        };
        if (outcome.RestoreStatement is { } statement)
        {
            text = $"recovery model not set back, run: {statement} · {text}";
        }

        return new TransactionLogResult(text, outcome);
    }

    /// <summary>The result of a truncation that threw.</summary>
    public static TransactionLogResult FailedResult(string message) => new("failed: " + message);

    /// <summary>All that is known of a row, for the value viewer.</summary>
    public static string Details(TransactionLogRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        TransactionLogInfo info = row.Info;
        var text = new StringBuilder();
        text.Append("Database: ").Append(info.Database);
        text.Append("\nRecovery model: ").Append(Recovery(info.RecoveryModel));
        text.Append("\nLog size: ").Append(Size(info.TotalBytes));
        text.Append("\nUsed: ").Append(Size(info.UsedBytes));
        text.Append("\nLog backups: ").Append(LogBackups(info).Text);
        text.Append("\nWaiting for: ").Append(info.ReuseWait ?? "nothing");
        if (info.Reason is { } reason)
        {
            text.Append("\nCannot be truncated: ").Append(reason);
        }

        if (row.Result is not { } result)
        {
            return text.ToString();
        }

        text.Append("\n\nResult: ").Append(result.Text);
        if (result.Outcome is not { } outcome)
        {
            return text.ToString();
        }

        if (outcome.Message is { } message)
        {
            text.Append("\nMessage: ").Append(message);
        }

        if (outcome.ReuseWait is { } wait)
        {
            text.Append("\nHeld by: ").Append(wait);
        }

        if (outcome.RestoreStatement is { } statement)
        {
            text.Append("\n\nThe recovery model could not be set back. Run:\n").Append(statement);
        }

        if (outcome.ChainBroken)
        {
            text.Append(outcome.RestoreStatement is null ? "\n\n" : "\nAfter that, ")
                .Append(outcome.RestoreStatement is null ? "A" : "a")
                .Append(" full or differential backup is needed before log backups work again.");
        }

        return text.ToString();
    }

    /// <summary>Names as a list: <c>a, b and c</c>, and at most <see cref="NameLimit"/> of them, then <c>and N more</c>.</summary>
    public static string Names(IReadOnlyList<string> names)
    {
        if (names.Count > NameLimit)
        {
            return string.Join(", ", names.Take(NameLimit)) + $" and {names.Count - NameLimit} more";
        }

        return names.Count < 2 ? string.Concat(names) : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
    }

    /// <summary>Whether truncating the database ends a log backup chain, or may.</summary>
    public static bool BreaksChain(TransactionLogInfo info) => info.Chain != LogBackupChain.None;

    /// <summary>The question of F5: the databases and their total size, and in its own paragraph those whose chain of log backups ends.</summary>
    public static string ConfirmMessage(IReadOnlyList<TransactionLogInfo> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        string total = Size(targets.Sum(info => info.TotalBytes ?? 0));
        string names = Names(targets.Select(info => info.Database).ToList());
        string message = targets.Count == 1
            ? $"Truncate the transaction log of {names} ({total})?"
            : $"Truncate the transaction logs of {names} ({total} in total)?";
        List<string> chained = targets.Where(BreaksChain).Select(info => info.Database).ToList();
        if (chained.Count == 0)
        {
            return message;
        }

        string subject = chained.Count == 1
            ? $"The recovery model of {Names(chained)} is set to SIMPLE and back, which ends the chain of log backups."
            : $"The recovery models of {Names(chained)} are set to SIMPLE and back, which ends their chains of log backups.";
        return message + "\n\n" + subject + " There is no point-in-time restore from then until the next full or differential backup.";
    }

    /// <summary>The notice at the end of a run, such as <c>3 truncated, 51.0 GB freed, 1 failed</c>.</summary>
    public static string Summary(TransactionLogSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        var parts = new List<string> { $"{summary.Truncated} truncated" };
        if (summary.Truncated > 0)
        {
            parts.Add($"{Size(summary.FreedBytes)} freed");
        }

        Add(summary.NotTruncated, "not truncated");
        Add(summary.Failed, "failed");
        Add(summary.Stopped, "stopped");
        Add(summary.NotStarted, "not started");
        Add(summary.NotSetBack, "recovery model not set back");
        return string.Join(", ", parts);

        void Add(int count, string what)
        {
            if (count > 0)
            {
                parts.Add($"{count} {what}");
            }
        }
    }

    /// <summary>
    /// The status row's text, before it is cut to the width. The error, the notice and the progress come first: they are what has just
    /// happened, and the Result column can be off the screen.
    /// </summary>
    public static string StatusText(TransactionLogStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        var parts = new List<string>();
        foreach (string? text in new[] { status.Error, status.Notice, status.Progress })
        {
            if (text is { Length: > 0 })
            {
                parts.Add(text);
            }
        }

        if (status.Updated is { } updated)
        {
            parts.Add(status.Hidden > 0 ? $"{status.Marked} marked ({status.Hidden} hidden)" : $"{status.Marked} marked");
            parts.Add($"{Size(status.TotalBytes)} of logs");
            parts.Add(status.Databases == 1 ? "1 database" : $"{status.Databases} databases");
            parts.Add("updated " + updated.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture));
            if (status.Loading)
            {
                parts.Add("refreshing…");
            }
        }
        else
        {
            parts.Add(status.Loading ? "Loading databases" : "Databases not loaded");
        }

        return string.Join(" · ", parts);
    }

    private static TransactionLogCell LogBackups(TransactionLogInfo info)
    {
        if (info.RecoveryModel == RecoveryModel.Simple)
        {
            return new TransactionLogCell("-", GridCellStyle.Dim);
        }

        return new TransactionLogCell(info.Chain switch
        {
            LogBackupChain.InUse => "in use",
            LogBackupChain.None => "none",
            _ => "unknown",
        });
    }

    // A result comes before the reason; a statement to run is drawn so that it stands out.
    private static TransactionLogCell ResultCell(TransactionLogRow row)
    {
        if (row.Result is { } result)
        {
            return new TransactionLogCell(ActivityText.OneLine(result.Text), result.NeedsAttention ? GridCellStyle.Edited : GridCellStyle.Normal);
        }

        return new TransactionLogCell(ActivityText.OneLine(row.Info.Reason), GridCellStyle.Dim);
    }
}
