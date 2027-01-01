using System.Globalization;
using Shared.Tui;
using Cleanup.Core;
using Cleanup.Core.Scan;
using Cleanup.Core.Safety;
using Shared.Tui.Files;

namespace Cleanup.Tui;

/// <summary>The lines of the delete question: the message, and the lines below it that apply.</summary>
/// <param name="Message">The question, such as <c>Delete 3 items permanently? This frees 1.2 GB.</c></param>
/// <param name="Lines">The lines below the message that apply, in order, one for each.</param>
public sealed record CleanupQuestionText(string Message, IReadOnlyList<string> Lines);

/// <summary>
/// The texts of the cleanup tab: the header, the explanation of each kind of row, the delete question and the end message. Pure: the clock and the
/// time zone are parameters, and numbers are written in the invariant culture, with the group separator, so that a text reads the same everywhere.
/// Singular and plural are right everywhere.
/// </summary>
public static class CleanupTexts
{
    /// <summary>The age after which a check is stale: the question warns about it, and offers a new check.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(60);

    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    /// <summary>A count with the invariant group separator, such as <c>11,124</c>.</summary>
    public static string Count(long value) => value.ToString("N0", Culture);

    /// <summary>The number of items: <c>1 item</c> or <c>N items</c>.</summary>
    public static string Items(long count) => count == 1 ? "1 item" : Count(count) + " items";

    /// <summary>A size in the file list's format, such as <c>1.5 GB</c>.</summary>
    public static string Size(long bytes) => ByteSize.Format(Math.Max(0, bytes), Culture);

    /// <summary>
    /// How long ago, in whole minutes below an hour, then whole hours: <c>1 minute ago</c>, <c>12 minutes ago</c>, <c>1 hour ago</c>,
    /// <c>26 hours ago</c>.
    /// </summary>
    public static string Ago(TimeSpan age)
    {
        if (age < TimeSpan.FromHours(1))
        {
            long minutes = (long)age.TotalMinutes;
            return minutes == 0 ? "just now" : minutes == 1 ? "1 minute ago" : minutes.ToString(Culture) + " minutes ago";
        }

        long hours = (long)age.TotalHours;
        return hours == 1 ? "1 hour ago" : hours.ToString(Culture) + " hours ago";
    }

    /// <summary>
    /// The left part of the header: <c>Checked at 14:32, 12 minutes ago</c>. The date comes first when the check was not today, and the time ago
    /// is left out from a day on, when it gives only the date and the time.
    /// </summary>
    /// <param name="checkedUtc">When the check ended, in UTC.</param>
    /// <param name="nowUtc">The clock, in UTC.</param>
    /// <param name="zone">The time zone that times are shown in.</param>
    public static string HeaderLeft(DateTime checkedUtc, DateTime nowUtc, TimeZoneInfo zone)
    {
        DateTime checkedLocal = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(checkedUtc, DateTimeKind.Utc), zone);
        DateTime nowLocal = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), zone);
        string when = checkedLocal.Date == nowLocal.Date
            ? checkedLocal.ToString("HH:mm", Culture)
            : checkedLocal.ToString("yyyy-MM-dd HH:mm", Culture);
        TimeSpan age = nowUtc - checkedUtc;
        if (age < TimeSpan.Zero)
        {
            age = TimeSpan.Zero;
        }

        return age < TimeSpan.FromDays(1) ? $"Checked at {when}, {Ago(age)}" : $"Checked at {when}";
    }

    /// <summary>Whether a check is stale: it ended more than <see cref="StaleAfter"/> before the clock's time.</summary>
    public static bool IsStale(DateTime checkedUtc, DateTime nowUtc) => nowUtc - checkedUtc > StaleAfter;

    /// <summary>The right part of the header: <c>Selected 3.2 GB of 19.4 GB</c>, then the free space when it is given.</summary>
    /// <param name="selected">The bytes of the ticked items.</param>
    /// <param name="all">The bytes of all the items.</param>
    /// <param name="free">The text of the free space (see <see cref="FreeChange"/>), or null when it is not shown.</param>
    public static string HeaderRight(long selected, long all, string? free, long unsafeBytes = 0, int unsafeCount = 0) =>
        (unsafeCount == 0 ? $"Selected {Size(selected)} of {Size(all)}"
            : $"Unsafe selected {Size(unsafeBytes)} ({Count(unsafeCount)}) · Selected {Size(selected - unsafeBytes)} of {Size(all)} safe") + (free is null ? string.Empty : " · " + free);

    /// <summary>The free space before and after a deletion: <c>Free 861 GB → 864 GB</c>.</summary>
    public static string FreeChange(long before, long after) => $"Free {Size(before)} → {Size(after)}";

    /// <summary>The header while a check runs: <c>Checking… 8 of 14</c>.</summary>
    public static string Checking(int finished, int total) => $"Checking… {Count(finished)} of {Count(total)}";

    /// <summary>The header while the deletion runs: <c>Deleting… 3 of 10</c>.</summary>
    public static string Deleting(int done, int total) => $"Deleting… {Count(done)} of {Count(total)}";

    /// <summary>The time an item was last used, in the time zone: <c>2026-12-16 09:10</c>.</summary>
    public static string LastUsed(DateTime utc, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).ToString("yyyy-MM-dd HH:mm", Culture);

    /// <summary>The note of <c>Not safe to delete</c>, with the processes of other users that could not be looked into, if there are any.</summary>
    public static string KeptNote(int uncheckedProcesses)
    {
        const string note = "These items failed a check. Disabled items cannot be deleted.";
        if (uncheckedProcesses == 0)
        {
            return note;
        }

        string processes = uncheckedProcesses == 1
            ? "1 process of another user could not be looked into"
            : Count(uncheckedProcesses) + " processes of other users could not be looked into";
        return note + " " + processes + ", so their files may be in use.";
    }

    /// <summary>The note of a category under <c>Not safe to delete</c>: how many of its items were refused.</summary>
    public static string KeptCategoryNote(int refused) => Items(refused) + " failed a check.";

    public static string CategoryWarning(IReadOnlyList<RefusedItem> items)
    {
        var kind = items[0].Refusal.Kind;
        if (items.Any(item => item.Refusal.Kind != kind)) return "Multiple warnings";
        return kind switch
        {
            RefusalKind.InUse => "In use or unknown",
            RefusalKind.TooRecent => "Recent or future",
            RefusalKind.Unreadable => "Incomplete scan",
            RefusalKind.Changed => "Changed or missing",
            _ => "Protected",
        };
    }

    /// <summary>The note of <c>Paths not found</c>.</summary>
    public const string PathsNotFoundNote = "These paths are set in the configuration, for this system, and they are not there.";

    /// <summary>The note of a configured path that does not exist, by the member of the configuration it is in.</summary>
    public static string MissingNote(string member) => member switch
    {
        "excluded" => "It protects nothing, because it is not there.",
        "allowed" => "It allows nothing, because it is not there.",
        _ => "No folder is scanned there, because it is not there.",
    };

    /// <summary>
    /// The explanation of the row under the cursor, in two lines, so that the second shows whole when the first is long: why a category is safe and
    /// what it costs, the note of a kept row, or an item's path and the reason it is left, refused or missing. The second may be empty.
    /// </summary>
    public static (string First, string Second) Explain(CleanupRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        (string first, string? second) = row.Key.Kind switch
        {
            CleanupRowKind.Item or CleanupRowKind.Refused or CleanupRowKind.MissingPath => (row.ShowPath ?? row.Title, row.Reason ?? row.Note),
            // Only a category that is shown for information only has a second line of its own; see TwoLines.
            CleanupRowKind.KeptCategory => (row.Note ?? row.Title, row.Cost ?? row.Reason),
            CleanupRowKind.Category when row.Progress is { } progress => (row.Title, progress),
            CleanupRowKind.Category when row.Message is { } message => (message, row.Note),
            _ => (row.Note ?? row.Title, row.Cost),
        };
        if (row.CannotBeRebuilt && row.Message is null)
            second = ("Cannot be rebuilt. " + second).TrimEnd();
        return (TextWidth.Clean(first), TextWidth.Clean(second ?? string.Empty));
    }

    /// <summary>
    /// A text of several sentences over the two lines of the explanation, broken between sentences so that the longer line is as short as can
    /// be. One sentence is the first line alone.
    /// </summary>
    public static (string First, string? Second) TwoLines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        (string First, string? Second) best = (text, null);
        int longest = text.Length;
        for (int end = text.IndexOf(". ", StringComparison.Ordinal); end >= 0; end = text.IndexOf(". ", end + 2, StringComparison.Ordinal))
        {
            string first = text[..(end + 1)];
            string second = text[(end + 2)..];
            if (Math.Max(first.Length, second.Length) < longest)
            {
                longest = Math.Max(first.Length, second.Length);
                best = (first, second);
            }
        }

        return best;
    }

    /// <summary>The title of the notice of an elevated smgr, and the line that its questions have.</summary>
    public static string RunsElevated(PlatformKind kind) => "Smgr runs as " + Rights(kind);

    /// <summary>The button of the notice that starts the check.</summary>
    public static string ContinueButton(PlatformKind kind) => "_Continue as " + Rights(kind);

    /// <summary>The paragraphs of the notice, which the tab shows before an elevated smgr checks anything.</summary>
    public static IReadOnlyList<string> Notice =>
    [
        "Here it can also delete files of the system and of other users, which your own account could not. A mistake in a config then does more harm.",
        "What is checked before a deletion stays the same, and nothing is deleted without a question.",
        "To clean up as yourself, quit and run: smgr cleanup",
    ];

    private static string Rights(PlatformKind kind) => kind == PlatformKind.Windows ? "administrator" : "root";

    // The lines of a question of an elevated smgr, and none otherwise.
    private static IEnumerable<string> ElevationLines(PlatformKind? elevated, int ofOtherUsers)
    {
        if (elevated is not { } kind)
        {
            yield break;
        }

        yield return RunsElevated(kind) + ".";
        if (ofOtherUsers > 0)
        {
            yield return $"{Count(ofOtherUsers)} of them {(ofOtherUsers == 1 ? "belongs to another user" : "belong to other users")}.";
        }
    }

    /// <summary>The question about the ticked items that failed a check which can be overridden.</summary>
    /// <param name="items">Those items.</param>
    /// <param name="elevated">The system, when smgr runs with the rights of an administrator, else null.</param>
    public static string UnsafeQuestion(IReadOnlyList<RefusedItem> items, PlatformKind? elevated = null)
    {
        var lines = new List<string> { $"Selected despite warnings — {Items(items.Count)}", "" };
        var rights = ElevationLines(elevated, items.Count(item => item.OverrideItem?.OfOtherUser == true)).ToList();
        if (rights.Count > 0)
        {
            lines.AddRange(rights);
            lines.Add("");
        }

        foreach (var group in items.GroupBy(item => item.Refusal.Kind))
        {
            string reason = group.Key == RefusalKind.InUse ? "In use or usage unknown" : "Recent or future timestamp";
            lines.Add($"{reason}   {Items(group.Count())}   {Size(group.Sum(i => i.Size ?? 0))}");
        }
        lines.Add("");
        lines.Add("Deleting these items could disrupt running programs or cause data loss.");
        lines.Add("Continue to the permanent deletion confirmation?");
        return string.Join("\n", lines);
    }

    /// <summary>
    /// The delete question: <c>Delete N items permanently? This frees X.</c>, and the lines that apply. The lines say that smgr runs elevated and how
    /// many of the items belong to other users, how many cannot be rebuilt and in which categories, and, when the check is stale, how old it is.
    /// </summary>
    /// <param name="plan">The items to delete.</param>
    /// <param name="staleAge">The age of the check when it is stale, or null when it is not.</param>
    /// <param name="elevated">The system, when smgr runs with the rights of an administrator, else null.</param>
    public static CleanupQuestionText DeleteQuestion(CleanupDeletePlan plan, TimeSpan? staleAge, PlatformKind? elevated = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var lines = ElevationLines(elevated, plan.Items.Count(item => item.OfOtherUser)).ToList();
        if (plan.CannotBeRebuilt > 0)
        {
            lines.Add($"{Count(plan.CannotBeRebuilt)} of them cannot be rebuilt: {string.Join(", ", plan.CannotBeRebuiltTitles)}.");
        }

        if (staleAge is { } age)
        {
            long hours = (long)age.TotalHours;
            string hoursText = hours == 1 ? "1 hour" : Count(hours) + " hours";
            lines.Add($"The check is {hoursText} old. Files may have been used or changed since.");
        }

        return new CleanupQuestionText(
            $"Delete {Items(plan.Items.Count)} permanently? This frees {Size(plan.Bytes)}.",
            lines);
    }

    /// <summary>The question as one text: its message, and the lines that apply below it, one line each.</summary>
    public static string QuestionMessage(CleanupQuestionText question)
    {
        ArgumentNullException.ThrowIfNull(question);
        return string.Join("\n", new[] { question.Message }.Concat(question.Lines));
    }

    /// <summary>The message of Del when nothing is ticked.</summary>
    public const string NothingTicked = "Nothing is ticked, so there is nothing to delete.";

    /// <summary>The message after a check that Esc stopped, with the last result shown when there is one.</summary>
    public const string CheckStopped = "The check was stopped. F5 starts it again.";

    /// <summary>The message when a check or a deletion fails with an error: <c>Deleting failed: message</c>.</summary>
    public static string Failed(string what, string message) => $"{what} failed: {message}";

    /// <summary>
    /// The message at the end of a deletion: <c>Deleted 3 items, 1.2 GB.</c>, with <c>, M left</c> when items were left, and <c>Stopped.</c> first
    /// when it was stopped.
    /// </summary>
    public static string EndMessage(int deleted, long bytes, int left, bool stopped)
    {
        string text = (stopped ? "Stopped. " : string.Empty) + $"Deleted {Items(deleted)}, {Size(bytes)}";
        return left > 0 ? $"{text}, {Count(left)} left." : text + ".";
    }
}
