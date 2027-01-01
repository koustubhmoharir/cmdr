using Cleanup.Core.Scan;
using Cleanup.Tui;

namespace Cleanup.Tests;

/// <summary>The texts of the tab: the header, the explanations, the question and its lines, the end message, and the columns for a width.</summary>
public sealed class CleanupTextsTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;

    [Fact]
    public void Counts_have_the_invariant_group_separator_and_items_are_singular_and_plural()
    {
        Assert.Equal("11,124", CleanupTexts.Count(11124));
        Assert.Equal("1 item", CleanupTexts.Items(1));
        Assert.Equal("0 items", CleanupTexts.Items(0));
        Assert.Equal("68 items", CleanupTexts.Items(68));
    }

    [Fact]
    public void Ages_are_in_minutes_below_an_hour_then_in_hours()
    {
        Assert.Equal("just now", CleanupTexts.Ago(TimeSpan.Zero));
        Assert.Equal("1 minute ago", CleanupTexts.Ago(TimeSpan.FromMinutes(1)));
        Assert.Equal("12 minutes ago", CleanupTexts.Ago(TimeSpan.FromMinutes(12)));
        Assert.Equal("59 minutes ago", CleanupTexts.Ago(TimeSpan.FromMinutes(59.9)));
        Assert.Equal("1 hour ago", CleanupTexts.Ago(TimeSpan.FromHours(1)));
        Assert.Equal("26 hours ago", CleanupTexts.Ago(TimeSpan.FromHours(26)));
    }

    [Fact]
    public void The_header_shows_the_time_of_the_check_and_its_age()
    {
        DateTime checkedAt = new(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

        Assert.Equal("Checked at 12:00, 12 minutes ago", CleanupTexts.HeaderLeft(checkedAt, checkedAt.AddMinutes(12), Utc));
    }

    [Fact]
    public void The_header_shows_the_date_when_the_check_was_not_today_and_no_age_from_a_day_on()
    {
        DateTime checkedAt = new(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

        Assert.Equal("Checked at 2026-12-19 12:00, 22 hours ago", CleanupTexts.HeaderLeft(checkedAt, new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc), Utc));
        Assert.Equal("Checked at 2026-12-19 12:00", CleanupTexts.HeaderLeft(checkedAt, checkedAt.AddDays(3), Utc));
    }

    [Fact]
    public void The_time_is_shown_in_the_time_zone_given()
    {
        DateTime checkedAt = new(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
        TimeZoneInfo plusTwo = TimeZoneInfo.CreateCustomTimeZone("plus2", TimeSpan.FromHours(2), "plus2", "plus2");

        Assert.Equal("Checked at 14:00, 1 minute ago", CleanupTexts.HeaderLeft(checkedAt, checkedAt.AddMinutes(1), plusTwo));
    }

    [Fact]
    public void A_check_is_stale_after_an_hour_and_not_at_it()
    {
        DateTime checkedAt = new(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

        Assert.False(CleanupTexts.IsStale(checkedAt, checkedAt.AddMinutes(60)));
        Assert.True(CleanupTexts.IsStale(checkedAt, checkedAt.AddMinutes(61)));
    }

    [Fact]
    public void The_right_header_shows_the_selected_bytes_with_the_free_space_when_it_is_given()
    {
        Assert.Equal("Selected 1.0 GB of 2.0 GB", CleanupTexts.HeaderRight(1L << 30, 2L << 30, null));
        Assert.Equal("Selected 1.0 GB of 2.0 GB · Free 1.0 GB → 2.0 GB", CleanupTexts.HeaderRight(1L << 30, 2L << 30, CleanupTexts.FreeChange(1L << 30, 2L << 30)));
        Assert.Equal("Checking… 8 of 14", CleanupTexts.Checking(8, 14));
        Assert.Equal("Deleting… 3 of 10", CleanupTexts.Deleting(3, 10));
    }

    [Fact]
    public void The_explanation_of_a_category_is_its_why_and_its_cost()
    {
        var row = Row(CleanupRowKind.Category, "goBuildTemp", note: "It is safe.") with { Cost = "It is slower." };

        Assert.Equal(("It is safe.", "It is slower."), CleanupTexts.Explain(row));
    }

    [Fact]
    public void A_text_of_several_sentences_is_broken_between_them_into_two_lines_of_like_length()
    {
        Assert.Equal(
            ("SQL Server manages this file. Never delete it.", "To shrink it, run dbx, open Transaction logs (Alt+T) and press F5."),
            CleanupTexts.TwoLines("SQL Server manages this file. Never delete it. To shrink it, run dbx, open Transaction logs (Alt+T) and press F5."));
        Assert.Equal(("One sentence.", null), CleanupTexts.TwoLines("One sentence."));
    }

    [Fact]
    public void The_explanation_of_an_item_is_its_path_and_the_reason_it_is_left()
    {
        CleanupRow plain = Row(CleanupRowKind.Item, "/work/a", showPath: "/work/a");
        CleanupRow left = Row(CleanupRowKind.Item, "/work/a", showPath: "/work/a", reason: "It is in use.");

        Assert.Equal(("/work/a", string.Empty), CleanupTexts.Explain(plain));
        Assert.Equal(("/work/a", "It is in use."), CleanupTexts.Explain(left));
    }

    [Fact]
    public void The_notes_of_kept_and_missing_rows_say_what_they_mean()
    {
        Assert.Equal("These items failed a check. Disabled items cannot be deleted.", CleanupTexts.KeptNote(0));
        Assert.Equal(
            "These items failed a check. Disabled items cannot be deleted. 1 process of another user could not be looked into, so their files may be in use.",
            CleanupTexts.KeptNote(1));
        Assert.Contains("protects nothing", CleanupTexts.MissingNote("excluded"));
        Assert.Contains("allows nothing", CleanupTexts.MissingNote("allowed"));
        Assert.Contains("No folder is scanned there", CleanupTexts.MissingNote("categories.goBuildTemp.folders"));
    }

    [Fact]
    public void Processes_of_other_users_are_counted_in_the_note_of_kept_with_the_plural_right()
    {
        Assert.Contains("2 processes of other users could not be looked into", CleanupTexts.KeptNote(2));
    }

    [Fact]
    public void The_delete_question_has_the_count_and_the_bytes_and_one_line_for_each_thing_that_applies()
    {
        var plan = new CleanupDeletePlan(
            [new ScanItem("/tmp/a", "claudeScratch", 1_572_864, 1, null), new ScanItem("/work/b", "goBuildTemp", 1, 1, null)],
            1_572_864,
            CannotBeRebuilt: 1,
            CannotBeRebuiltTitles: ["Claude scratch"]);

        CleanupQuestionText question = CleanupTexts.DeleteQuestion(plan, staleAge: TimeSpan.FromHours(2));

        Assert.Equal("Delete 2 items permanently? This frees 1.5 MB.", question.Message);
        Assert.Equal(
            new[]
            {
                "1 of them cannot be rebuilt: Claude scratch.",
                "The check is 2 hours old. Files may have been used or changed since.",
            },
            question.Lines.ToArray());
    }

    [Fact]
    public void The_delete_question_has_no_lines_when_none_applies_and_the_singular_is_right()
    {
        var plan = new CleanupDeletePlan([new ScanItem("/work/a", "goBuildTemp", 2048, 1, null)], 2048, 0, []);

        CleanupQuestionText question = CleanupTexts.DeleteQuestion(plan, staleAge: null);

        Assert.Equal("Delete 1 item permanently? This frees 2.0 KB.", question.Message);
        Assert.Empty(question.Lines);
    }

    [Fact]
    public void The_stale_line_says_one_hour_in_the_singular()
    {
        var plan = new CleanupDeletePlan([new ScanItem("/work/a", "goBuildTemp", 1, 1, null)], 1, 0, []);

        CleanupQuestionText question = CleanupTexts.DeleteQuestion(plan, staleAge: TimeSpan.FromMinutes(75));

        Assert.Equal("The check is 1 hour old. Files may have been used or changed since.", Assert.Single(question.Lines));
    }

    [Fact]
    public void The_end_message_says_what_was_deleted_and_what_was_left_or_stopped()
    {
        Assert.Equal("Deleted 1 item, 2.0 KB.", CleanupTexts.EndMessage(1, 2048, 0, stopped: false));
        Assert.Equal("Deleted 0 items, 0 B, 1 left.", CleanupTexts.EndMessage(0, 0, 1, stopped: false));
        Assert.Equal("Stopped. Deleted 3 items, 1.0 GB, 2 left.", CleanupTexts.EndMessage(3, 1L << 30, 2, stopped: true));
    }

    [Fact]
    public void A_path_with_a_control_character_has_no_such_character_in_its_row_text()
    {
        CleanupRow row = Row(CleanupRowKind.Item, "/work/a\u0007b", showPath: "/work/a\u0007b");

        Assert.DoesNotContain('\u0007', CleanupTexts.Explain(row).First);
    }

    [Fact]
    public void The_columns_drop_the_count_and_then_the_last_used_time_as_the_width_narrows()
    {
        CleanupColumnLayout wide = CleanupColumns.For(200);
        Assert.Equal(CleanupColumns.ItemsWidth, wide.ItemsWidth);
        Assert.Equal(CleanupColumns.LastUsedWidth, wide.LastUsedWidth);
        Assert.Equal(52, wide.NameWidth);
        Assert.Equal(wide, CleanupColumns.For(300));

        CleanupColumnLayout sixty = CleanupColumns.For(60);
        Assert.Equal(0, sixty.ItemsWidth);
        Assert.Equal(CleanupColumns.LastUsedWidth, sixty.LastUsedWidth);

        CleanupColumnLayout forty = CleanupColumns.For(40);
        Assert.Equal(0, forty.ItemsWidth);
        Assert.Equal(0, forty.LastUsedWidth);
        Assert.Equal(22, forty.NameWidth);
        Assert.True(forty.SizeX + forty.SizeWidth <= 40);
    }

    private static CleanupRow Row(
        CleanupRowKind kind,
        string id,
        string? showPath = null,
        string? reason = null,
        string? note = null) =>
        new(new CleanupRowKey(kind, id), 1, id, Expandable: false, Expanded: false, ShowPath: showPath, Size: null, Count: null, LastUsedUtc: null,
            Message: null, CannotBeRebuilt: false, CategoryId: null, Reason: reason, Note: note);
}
