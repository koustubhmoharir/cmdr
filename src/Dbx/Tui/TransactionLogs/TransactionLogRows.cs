using System.Globalization;
using Dbx.Core.Activity;
using Dbx.Core.TransactionLogs;
using Shared.Tui;
using Shared.Tui.Files;
using Shared.Tui.Grid;
using Terminal.Gui.Drawing;

namespace Dbx.Tui;

/// <summary>What happened, or happens, to one database's log in a truncation run.</summary>
/// <param name="Text">The text of the Status cell, before it is made one line.</param>
/// <param name="Outcome">The outcome of the core, or null while it runs and when it did not end with one.</param>
/// <param name="Tone">The tone of the text; null for a warning.</param>
internal sealed record TransactionLogResult(string Text, TruncateOutcome? Outcome = null, TextTone? Tone = null)
{
    /// <summary>The tone of the result of the database that runs now: the label's blue, without the bold.</summary>
    public static TextTone RunningTone { get; } = TextTone.Pair(PickerColors.Section, PickerColors.Section);

    /// <summary>The result of the database whose log is being truncated now.</summary>
    public static TransactionLogResult Running { get; } = new("truncating…", null, RunningTone);

    /// <summary>The user cancelled before anything had changed.</summary>
    public static TransactionLogResult Stopped { get; } = new("stopped");

    /// <summary>The tone of the text: a warning when none is given.</summary>
    public TextTone Shade => Tone ?? TextTone.Warning;

    /// <summary>Whether the recovery model could not be set back, which the row must show so that it stands out.</summary>
    public bool NeedsAttention => Outcome?.RestoreStatement is not null;
}

/// <summary>A database whose recovery model could not be set back: the statement that sets it back, and the model it had before the run.</summary>
/// <param name="Statement">The statement the user must run.</param>
/// <param name="Before">The recovery model the database had before the truncation.</param>
internal sealed record TransactionLogRestore(string Statement, RecoveryModel Before);

/// <summary>One database as the Transaction logs tab shows it.</summary>
/// <param name="Info">The database and its log.</param>
/// <param name="Marked">Whether it is marked for truncating.</param>
/// <param name="Result">The result of the run that is going on and has taken it, or null: a run's results are not kept once it ends.</param>
/// <param name="Restore">The recovery model that could not be set back, which stays until a load shows the model again, or none.</param>
internal sealed record TransactionLogRow(TransactionLogInfo Info, bool Marked, TransactionLogResult? Result, TransactionLogRestore? Restore = null)
{
    /// <summary>Whether the log can be truncated, and so the row be marked.</summary>
    public bool CanTruncate => Info.Reason is null;
}

/// <summary>One cell: its text, how it is drawn, and the colour of its text when it is not the plain one.</summary>
internal readonly record struct TransactionLogCell(string Text, GridCellStyle Style = GridCellStyle.Normal, TextTone? Tone = null);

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

    /// <summary>The column of the status: the result of a run, the reason a database cannot be truncated, or a statement to run.</summary>
    public const int StatusColumn = 7;

    /// <summary>The most names a paragraph of the question lists.</summary>
    public const int NameLimit = 10;

    /// <summary>The width the messages of the results dialog are wrapped to, the name column included.</summary>
    public const int MessageWidth = 100;

    // The width of the label column of the details, as ProcessDetailsText has it, and wide enough for "Cannot be truncated".
    private const int LabelWidth = 20;

    // The tones of the cells. A recovery model is a pair of colours, bright on a dark background and dark on a light one.
    private static readonly TextTone FullTone = TextTone.Pair(new Color(0x61, 0xAF, 0xEF), new Color(0x1F, 0x5F, 0xA8));
    private static readonly TextTone SimpleTone = TextTone.Pair(new Color(0xA6, 0xCF, 0xA4), new Color(0x2B, 0x66, 0x33));
    private static readonly TextTone BulkLoggedTone = TextTone.Pair(new Color(0xC6, 0xA0, 0xE8), new Color(0x7A, 0x3F, 0xA8));
    private static readonly TextTone InUseTone = TextTone.Pair(new Color(0xFF, 0x9F, 0x43), new Color(0xB8, 0x50, 0x00));
    private static readonly TextTone NoneTone = TextTone.Pair(new Color(0x56, 0xB6, 0xC2), new Color(0x0F, 0x6B, 0x75));
    private static readonly TextTone UnknownTone = TextTone.Pair(new Color(0xE8, 0x7B, 0x7B), new Color(0xA0, 0x1C, 0x1C));

    /// <summary>The column headers, in order.</summary>
    public static readonly IReadOnlyList<string> Headers =
        ["", "Database", "Recovery", "Log size", "Used", "Log backups", "Waiting for", "Status"];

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
            new TransactionLogCell(info.Database, GridCellStyle.Normal, TextTone.Name),
            new TransactionLogCell(Recovery(info.RecoveryModel), GridCellStyle.Normal, RecoveryTone(info.RecoveryModel)),
            new TransactionLogCell(Size(info.TotalBytes), GridCellStyle.Normal, SizeTone(info.TotalBytes)),
            new TransactionLogCell(Size(info.UsedBytes), GridCellStyle.Normal, SizeTone(info.UsedBytes)),
            LogBackups(info),
            info.ReuseWait is { } wait ? new TransactionLogCell(wait, GridCellStyle.Normal, TextTone.Warning) : new TransactionLogCell(string.Empty, GridCellStyle.Dim),
            StatusCell(row),
        ];
    }

    /// <summary>The full text of a cell, for the copy: the result with its line breaks, the cell's text otherwise.</summary>
    public static string FullText(TransactionLogRow row, int column) =>
        column == StatusColumn && row.Result is { } result ? result.Text : Cells(row)[column].Text;

    /// <summary>The recovery model as SQL Server names it.</summary>
    public static string Recovery(RecoveryModel model) => model switch
    {
        RecoveryModel.Simple => "SIMPLE",
        RecoveryModel.BulkLogged => "BULK_LOGGED",
        RecoveryModel.Full => "FULL",
        _ => throw new ArgumentOutOfRangeException(nameof(model), model, null),
    };

    /// <summary>The colour of a recovery model's name.</summary>
    public static TextTone RecoveryTone(RecoveryModel model) => model switch
    {
        RecoveryModel.Simple => SimpleTone,
        RecoveryModel.BulkLogged => BulkLoggedTone,
        RecoveryModel.Full => FullTone,
        _ => throw new ArgumentOutOfRangeException(nameof(model), model, null),
    };

    /// <summary>A size, or <c>?</c> when it is not known.</summary>
    public static string Size(long? bytes) => bytes is { } known ? ByteSize.Format(known, CultureInfo.InvariantCulture) : "?";

    /// <summary>The colour of a size: its size colour, or none when it is not known.</summary>
    public static TextTone? SizeTone(long? bytes) => bytes is { } known ? TextTone.Size(known) : null;

    /// <summary>The message of an outcome: the sizes, or what happened, without the statement to run.</summary>
    public static string MessageOf(TruncateOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        return outcome.Kind switch
        {
            TruncateKind.Truncated => $"{Size(outcome.BeforeBytes)} → {Size(outcome.AfterBytes)}",
            TruncateKind.NotTruncated => (outcome.Message ?? "not truncated")
                + (outcome.ReuseWait is { } wait ? $", held by {wait}" : string.Empty),
            TruncateKind.ChainInUse => "a log backup chain has started since; truncate it again",
            TruncateKind.Failed => $"failed: {outcome.Message}",
            TruncateKind.Cancelled => "stopped",
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome.Kind, "The outcome is not known."),
        };
    }

    /// <summary>The result of an outcome.</summary>
    public static TransactionLogResult ResultOf(TruncateOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        string text = MessageOf(outcome);
        if (outcome.RestoreStatement is { } statement)
        {
            text = $"recovery model not set back, run: {statement} · {text}";
        }

        TextTone tone = outcome.Kind switch
        {
            TruncateKind.Truncated => TextTone.Good,
            TruncateKind.Failed => TextTone.Error,
            _ => TextTone.Warning,
        };
        return new TransactionLogResult(text, outcome, tone);
    }

    /// <summary>The result of a truncation that threw.</summary>
    public static TransactionLogResult FailedResult(string message) => new("failed: " + message, null, TextTone.Error);

    /// <summary>
    /// All that is known of a row, for the value viewer: the labels in one column, the values in the colours of the grid, the reason it cannot be
    /// truncated in the warning colour, and the statement to run when the recovery model could not be set back.
    /// </summary>
    public static StyledText Details(TransactionLogRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        TransactionLogInfo info = row.Info;
        var text = new StyledTextBuilder();
        void Line(string label, string value, TextTone? tone = null) => text.Add(label.PadRight(LabelWidth), TextTone.Label).Add(value, tone).Add("\n");

        Line("Database", info.Database, TextTone.Name);
        Line("Recovery model", Recovery(info.RecoveryModel), RecoveryTone(info.RecoveryModel));
        Line("Log size", Size(info.TotalBytes), SizeTone(info.TotalBytes));
        Line("Used", Size(info.UsedBytes), SizeTone(info.UsedBytes));
        TransactionLogCell backups = LogBackups(info);
        Line("Log backups", backups.Text, backups.Tone);
        Line("Waiting for", info.ReuseWait ?? "nothing", info.ReuseWait is null ? TextTone.Dim : TextTone.Warning);
        if (info.Reason is { } reason)
        {
            Line("Cannot be truncated", reason, TextTone.Warning);
        }

        if (row.Restore is { } restore)
        {
            text.Add("\n").Add("The recovery model could not be set back. Run:", TextTone.Error).Add("\n").Add(restore.Statement);
        }

        return text.Build().TrimEnd('\n');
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

    /// <summary>The question before a truncation: the databases and their total size.</summary>
    public static string ConfirmQuestion(IReadOnlyList<TransactionLogInfo> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        string total = Size(targets.Sum(info => info.TotalBytes ?? 0));
        string names = Names(targets.Select(info => info.Database).ToList());
        return targets.Count == 1
            ? $"Truncate the transaction log of {names} ({total})?"
            : $"Truncate the transaction logs of {names} ({total} in total)?";
    }

    /// <summary>The paragraph of the question about the chains of log backups that the truncation ends, or null when none ends.</summary>
    public static string? ConfirmChain(IReadOnlyList<TransactionLogInfo> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        List<string> chained = targets.Where(BreaksChain).Select(info => info.Database).ToList();
        if (chained.Count == 0)
        {
            return null;
        }

        string subject = chained.Count == 1
            ? $"The recovery model of {Names(chained)} is set to SIMPLE and back, which ends the chain of log backups."
            : $"The recovery models of {Names(chained)} are set to SIMPLE and back, which ends their chains of log backups.";
        return subject + " There is no point-in-time restore from then until the next full or differential backup.";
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
    /// The text of the results dialog after a run: the summary, a blank line, then (when <paramref name="statements"/> is true and a recovery
    /// model could not be set back) the statements to run, then one line for each database in the order of the run, and, after a blank line, the
    /// databases whose chain of log backups ended. A database that was not started is listed so, dimmed. A message is wrapped to
    /// <see cref="MessageWidth"/> columns and indented under the name of its database; each line break of it starts a line.
    /// </summary>
    /// <param name="summary">The summary of the run (see <see cref="Summary"/>).</param>
    /// <param name="lines">Each database of the run in its order, with its result; null when it was not started.</param>
    /// <param name="statements">Whether the statements to run are in this text, rather than in a dialog shown already.</param>
    public static StyledText Results(string summary, IReadOnlyList<(string Database, TransactionLogResult? Result)> lines, bool statements)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(lines);
        var text = new StyledTextBuilder().Add(summary).Add("\n\n");

        List<string> unrestored = lines.Select(line => line.Result?.Outcome?.RestoreStatement).OfType<string>().ToList();
        if (statements && unrestored.Count > 0)
        {
            text.Add("The recovery model could not be set back. Run:", TextTone.Error).Add("\n");
            foreach (string statement in unrestored)
            {
                text.Add(statement).Add("\n");
            }

            text.Add("\n");
        }

        int column = lines.Count == 0 ? 0 : lines.Max(line => TextWidth.Columns(line.Database)) + 2;
        foreach ((string database, TransactionLogResult? result) in lines)
        {
            if (result is null)
            {
                text.Add(database, TextTone.Name).Add(Pad(database, column)).Add("not started", TextTone.Dim).Add("\n");
                continue;
            }

            if (result.Outcome is { Kind: TruncateKind.Truncated } truncated)
            {
                text.Add(database, TextTone.Name).Add(Pad(database, column))
                    .Add(Size(truncated.BeforeBytes), SizeTone(truncated.BeforeBytes)).Add(" → ")
                    .Add(Size(truncated.AfterBytes), SizeTone(truncated.AfterBytes)).Add("\n");
                continue;
            }

            // The statement to run is listed above, so the message is the outcome's own.
            string message = result.Outcome is { } outcome ? MessageOf(outcome) : result.Text;
            int room = Math.Max(1, MessageWidth - column);
            List<string> wrapped = message.Split('\n').SelectMany(part => TextWidth.Wrap(part, room)).ToList();
            for (int i = 0; i < wrapped.Count; i++)
            {
                if (i == 0)
                {
                    text.Add(database, TextTone.Name).Add(Pad(database, column));
                }
                else
                {
                    text.Add(new string(' ', column));
                }

                text.Add(wrapped[i], result.Shade).Add("\n");
            }
        }

        List<string> chained = lines.Where(line => line.Result?.Outcome?.ChainBroken == true).Select(line => line.Database).ToList();
        if (chained.Count > 0)
        {
            text.Add("\n").Add($"A full or differential backup is needed before log backups work again: {Names(chained)}.", TextTone.Warning);
        }

        return text.Build().TrimEnd('\n');
    }

    /// <summary>
    /// The status row's text, before it is cut to the width. The error, the notice and the progress come first: they are what has just
    /// happened, and the Status column can be off the screen.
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
            return new TransactionLogCell("-", GridCellStyle.Dim, TextTone.Dim);
        }

        return info.Chain switch
        {
            LogBackupChain.InUse => new TransactionLogCell("in use", GridCellStyle.Normal, InUseTone),
            LogBackupChain.None => new TransactionLogCell("none", GridCellStyle.Normal, NoneTone),
            _ => new TransactionLogCell("unknown", GridCellStyle.Normal, UnknownTone),
        };
    }

    // A result comes first, then a statement that the recovery model needs, then the reason; a statement to run is drawn so that it stands
    // out, in the grid's own text colour, as a tone does not read on that background.
    private static TransactionLogCell StatusCell(TransactionLogRow row)
    {
        if (row.Result is { } result)
        {
            string line = ActivityText.OneLine(result.Text);
            return result.NeedsAttention ? new TransactionLogCell(line, GridCellStyle.Edited) : new TransactionLogCell(line, GridCellStyle.Normal, result.Shade);
        }

        if (row.Restore is { } restore)
        {
            return new TransactionLogCell(
                ActivityText.OneLine($"recovery model not set back, run: {restore.Statement}"),
                GridCellStyle.Edited);
        }

        return new TransactionLogCell(ActivityText.OneLine(row.Info.Reason), GridCellStyle.Dim, TextTone.Dim);
    }

    // The spaces that pad a name to its column.
    private static string Pad(string name, int column) => new(' ', Math.Max(0, column - TextWidth.Columns(name)));
}
