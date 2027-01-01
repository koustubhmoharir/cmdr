using Cleanup.Core.Scan;
using Cleanup.Tui;

namespace Cleanup.Tests;

/// <summary>The model of the tab: ticks and their totals, the rows, the cursor, and what a deletion takes and leaves.</summary>
public sealed class CleanupModelTests
{
    private const string Go = "goBuildTemp";
    private const string Vitest = "vitestCaches";
    private const string Npm = "npmCache";
    private const string Claude = "claudeScratch";

    [Fact]
    public void The_cursor_goes_back_to_its_row_after_a_new_check_whatever_order_the_categories_arrive_in()
    {
        var model = new CleanupModel();
        var go = CleanupFixtures.Category(Go, "Go temp", false, ("/work/a", 10), ("/work/b", 20));
        var npm = CleanupFixtures.Category(Npm, "npm", false, ("/npm/c", 99));
        model.SetResult(CleanupFixtures.Scan([go, npm]));
        model.Expand(2);
        model.CursorTo(IndexOf(model, CleanupRowKind.Item, "/work/b"));
        Assert.Equal("/work/b", model.Cursor?.Id);

        model.BeginCheck();
        Assert.Equal(-1, model.CursorIndex);
        model.AddCategory(npm);
        model.AddCategory(go);
        Assert.Equal("/work/b", model.Cursor?.Id);
        model.SetResult(CleanupFixtures.Scan([go, npm]));
        Assert.Equal("/work/b", model.Cursor?.Id);
    }

    [Fact]
    public void The_cursor_is_on_the_first_row_until_the_user_moves_it()
    {
        var model = new CleanupModel();
        var go = CleanupFixtures.Category(Go, "Go temp", false, ("/work/a", 10));
        var npm = CleanupFixtures.Category(Npm, "npm", false, ("/npm/c", 99));
        model.BeginCheck();
        model.AddCategory(go);
        model.SetResult(CleanupFixtures.Scan([go, npm]));

        Assert.Equal(1, model.CursorIndex);
        Assert.Equal(Npm, model.Cursor?.Id); // the biggest
    }

    [Fact]
    public void A_category_shown_for_information_explains_itself_on_its_rows_and_keeps_its_message_off_what_it_found()
    {
        const string reason = "The server manages this file. Use its own tool.";
        var model = new CleanupModel();
        CategoryResult logs = CleanupFixtures.Refusing("sqlServerLogs", "Logs", "/sql/a.ldf") with
        {
            ProtectionReason = reason,
            Message = "/closed cannot be read.",
        };

        model.SetResult(CleanupFixtures.Scan([logs]));

        CleanupRow found = model.Rows.Single(row => row.Key.Kind == CleanupRowKind.KeptCategory);
        Assert.Null(found.Message);
        Assert.Equal(5, found.Size);
        Assert.Equal(("The server manages this file.", "Use its own tool."), CleanupTexts.Explain(found));
        CleanupRow safe = model.Rows.Single(row => row.Key.Kind == CleanupRowKind.Category);
        Assert.Equal(("/closed cannot be read.", "The server manages this file."), CleanupTexts.Explain(safe));
    }

    [Fact]
    public void Totals_follow_each_item_tick_and_untick()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Category(Go, "Go temp", false, ("/work/a", 10), ("/work/b", 20))]));
        model.Expand(1);

        Assert.Equal(30, model.AllBytes);
        Assert.Equal(2, model.ItemCount);
        Assert.Equal(0, model.TickedCount);

        Assert.True(model.TickAt(IndexOf(model, CleanupRowKind.Item, "/work/a")));
        Assert.Equal(1, model.TickedCount);
        Assert.Equal(10, model.TickedBytes);
        Assert.Equal(CleanupBox.Some, model.BoxOf(model.Rows[1]));
        Assert.Equal(CleanupBox.On, model.BoxOf(model.Rows[IndexOf(model, CleanupRowKind.Item, "/work/a")]));

        Assert.True(model.TickAt(IndexOf(model, CleanupRowKind.Item, "/work/a")));
        Assert.Equal(0, model.TickedCount);
        Assert.Equal(CleanupBox.Off, model.BoxOf(model.Rows[1]));
    }

    [Fact]
    public void A_category_tick_ticks_every_item_and_its_box_goes_on_some_off()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Category(Go, "Go temp", false, ("/work/a", 10), ("/work/b", 20))]));
        model.Expand(1);

        model.TickAt(1);
        Assert.Equal(2, model.TickedCount);
        Assert.Equal(30, model.TickedBytes);
        Assert.Equal(CleanupBox.On, model.BoxOf(model.Rows[1]));

        model.TickAt(2);
        Assert.Equal(CleanupBox.Some, model.BoxOf(model.Rows[1]));

        model.TickAt(1);
        Assert.Equal(2, model.TickedCount);
        model.TickAt(1);
        Assert.Equal(0, model.TickedCount);
        Assert.Equal(CleanupBox.Off, model.BoxOf(model.Rows[1]));
    }

    [Fact]
    public void A_category_that_starts_ticked_ticks_its_items()
    {
        var model = new CleanupModel();

        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Category(Go, "Go temp", true, ("/work/a", 10), ("/work/b", 20))]));

        Assert.Equal(2, model.TickedCount);
        Assert.Equal(30, model.TickedBytes);
        Assert.Equal(CleanupBox.On, model.BoxOf(model.Rows[1]));
    }

    [Fact]
    public void Overrides_and_the_expanded_rows_survive_a_new_result_while_the_items_are_listed()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Category(Go, "Go temp", false, ("/work/a", 10), ("/work/b", 20))]));
        model.Expand(1);
        model.TickAt(IndexOf(model, CleanupRowKind.Item, "/work/a"));

        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Category(Go, "Go temp", false, ("/work/a", 10), ("/work/b", 20), ("/work/c", 30))]));

        Assert.Equal(1, model.TickedCount);
        Assert.Equal(10, model.TickedBytes);
        Assert.Equal(6, model.Rows.Count);
        Assert.Equal(CleanupBox.On, model.BoxOf(model.Rows[IndexOf(model, CleanupRowKind.Item, "/work/a")]));
    }

    [Fact]
    public void An_override_of_an_item_that_is_no_longer_listed_is_dropped()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Category(Go, "Go temp", false, ("/work/a", 10), ("/work/b", 20))]));
        model.Expand(1);
        model.TickAt(IndexOf(model, CleanupRowKind.Item, "/work/a"));

        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Category(Go, "Go temp", false, ("/work/b", 20))]));
        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Category(Go, "Go temp", false, ("/work/a", 10), ("/work/b", 20))]));

        Assert.Equal(0, model.TickedCount);
    }

    [Fact]
    public void After_a_check_categories_are_sorted_by_size_and_during_one_they_are_in_the_design_order()
    {
        var model = new CleanupModel();
        model.BeginCheck();
        model.AddCategory(CleanupFixtures.Category(Npm, "npm", false, ("/work/n", 5000)));
        model.AddCategory(CleanupFixtures.Category(Go, "go", false, ("/work/g", 100)));
        Assert.Equal(new[] { "Safe to delete", "go", "npm" }, model.Rows.Select(row => row.Title).ToArray());

        model.SetResult(CleanupFixtures.Scan([
            CleanupFixtures.Category(Go, "go", false, ("/work/g", 100)),
            CleanupFixtures.Category(Npm, "npm", false, ("/work/n", 5000)),
        ]));

        Assert.Equal(new[] { "Safe to delete", "npm", "go" }, model.Rows.Select(row => row.Title).ToArray());
    }

    [Fact]
    public void Adding_a_category_twice_counts_its_items_once()
    {
        var model = new CleanupModel();
        model.BeginCheck();
        CleanupFixtures.Category(Go, "go", false, ("/work/g", 100));

        model.AddCategory(CleanupFixtures.Category(Go, "go", false, ("/work/g", 100)));
        model.AddCategory(CleanupFixtures.Category(Go, "go", false, ("/work/g", 100)));

        Assert.Equal(1, model.ItemCount);
        Assert.Equal(100, model.AllBytes);
    }

    [Fact]
    public void Kept_lists_the_refused_items_by_category_with_the_count_and_the_processes_that_were_not_checked()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan(
            [CleanupFixtures.Category(Go, "go", false, ("/work/g", 10)), CleanupFixtures.Refusing(Vitest, "Vitest", "/work/v/x")],
            uncheckedProcesses: 2));

        int kept = IndexOf(model, CleanupRowKind.Kept, string.Empty);
        Assert.Equal(1, model.Rows[kept].Count);
        Assert.Contains("2 processes of other users", CleanupTexts.Explain(model.Rows[kept]).First);

        model.Expand(kept);
        int group = IndexOf(model, CleanupRowKind.KeptCategory, Vitest);
        Assert.Equal("Vitest", model.Rows[group].Title);
        model.Expand(group);
        int refused = IndexOf(model, CleanupRowKind.Refused, "/work/v/x");
        Assert.Equal(2, model.Rows[refused].Depth);
        Assert.Equal("It changed recently.", model.Rows[refused].Reason);
        Assert.Equal(CleanupBox.None, model.BoxOf(model.Rows[refused]));
    }

    [Fact]
    public void Paths_not_found_list_each_path_with_its_member_and_what_it_protects()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan(
            [CleanupFixtures.Category(Go, "go", false, ("/work/g", 10))],
            0,
            new MissingPath("/nope", "excluded"),
            new MissingPath("/gone", "allowed")));

        int root = IndexOf(model, CleanupRowKind.PathsNotFound, string.Empty);
        Assert.Equal(2, model.Rows[root].Count);
        model.Expand(root);

        int excluded = IndexOf(model, CleanupRowKind.MissingPath, "excluded\n/nope");
        Assert.Contains("protects nothing", CleanupTexts.Explain(model.Rows[excluded]).Second);
        int allowed = IndexOf(model, CleanupRowKind.MissingPath, "allowed\n/gone");
        Assert.Contains("allows nothing", CleanupTexts.Explain(model.Rows[allowed]).Second);
        Assert.Equal("/nope", model.Rows[excluded].ShowPath);
    }

    [Fact]
    public void Removing_deleted_items_takes_their_bytes_and_ticks_out_and_an_empty_category_goes()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Category(Go, "go", true, ("/work/g", 10))]));
        Assert.Equal(1, model.TickedCount);

        model.RemoveItems(["/work/g"]);

        Assert.Equal(0, model.TickedCount);
        Assert.Equal(0, model.AllBytes);
        Assert.Equal(0, model.ItemCount);
        Assert.Empty(model.Rows);
        Assert.Null(model.Cursor);
    }

    [Fact]
    public void Left_items_are_unticked_and_keep_their_reason_in_the_explanation()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Category(Go, "go", true, ("/work/a", 10), ("/work/b", 20))]));
        model.Expand(1);
        ScanItem left = new("/work/a", Go, 10, 1, CleanupFixtures.Used);

        model.SetLeft([CleanupFixtures.Left(left, "It holds an open document, whose changes may be unsaved.")]);

        Assert.Equal(1, model.TickedCount);
        Assert.Equal(2, model.ItemCount);
        int row = IndexOf(model, CleanupRowKind.Item, "/work/a");
        Assert.Equal(CleanupBox.Off, model.BoxOf(model.Rows[row]));
        Assert.Equal(("/work/a", "It holds an open document, whose changes may be unsaved."), CleanupTexts.Explain(model.Rows[row]));
    }

    [Fact]
    public void The_deletion_plan_lists_the_ticked_items_in_order_and_counts_those_that_cannot_be_rebuilt()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([
            CleanupFixtures.Category(Go, "go", true, ("/work/g1", 10), ("/work/g2", 30)),
            CleanupFixtures.Unrebuildable(Claude, "Claude scratch", ("/tmp/claude/s/1", 5)),
        ]));
        model.TickAt(IndexOf(model, CleanupRowKind.Category, Claude));

        CleanupDeletePlan plan = model.PlanDelete();

        Assert.Equal(new[] { "/work/g2", "/work/g1", "/tmp/claude/s/1" }, plan.Items.Select(item => item.Path).ToArray());
        Assert.Equal(45, plan.Bytes);
        Assert.Equal(1, plan.CannotBeRebuilt);
        Assert.Equal(new[] { "Claude scratch" }, plan.CannotBeRebuiltTitles.ToArray());
    }

    [Fact]
    public void Right_expands_then_goes_to_the_first_item_and_Left_collapses_or_goes_to_the_row_above()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Category(Go, "go", false, ("/work/a", 10), ("/work/b", 20))]));

        model.Right(1);
        Assert.Equal(4, model.Rows.Count);
        Assert.Equal(1, model.CursorIndex);

        model.Right(1);
        Assert.Equal(2, model.CursorIndex);

        model.Left(2);
        Assert.Equal(1, model.CursorIndex);

        model.Left(1);
        Assert.Equal(2, model.Rows.Count);
    }

    [Fact]
    public void Collapsing_a_row_with_the_cursor_below_it_moves_the_cursor_onto_it()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Category(Go, "go", false, ("/work/a", 10), ("/work/b", 20))]));
        model.Expand(1);
        model.CursorTo(2);

        model.Collapse(1);

        Assert.Equal(1, model.CursorIndex);
        Assert.Equal(new CleanupRowKey(CleanupRowKind.Category, Go), model.Cursor);
    }

    [Fact]
    public void Alt0_expands_every_row_that_has_rows_below_it_and_then_collapses_them_all()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([
            CleanupFixtures.Category(Go, "go", false, ("/work/a", 10), ("/work/b", 20)),
            CleanupFixtures.Category(Vitest, "vitest", false, ("/work/x", 5)),
        ]));
        Assert.True(model.CanExpandAll);
        Assert.True(model.IsAnyCollapsed);

        model.ExpandAll();
        Assert.Equal(6, model.Rows.Count);
        Assert.False(model.IsAnyCollapsed);

        model.CollapseAll();
        Assert.Single(model.Rows);
    }

    [Fact]
    public void The_cursor_stays_on_its_row_by_identity_when_rows_above_it_change()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([
            CleanupFixtures.Category(Go, "go", false, ("/work/a", 10), ("/work/b", 20)),
            CleanupFixtures.Category(Vitest, "vitest", false, ("/work/x", 5), ("/work/y", 6)),
        ]));
        model.Expand(2);
        model.CursorTo(IndexOf(model, CleanupRowKind.Item, "/work/y"));
        Assert.Equal(new CleanupRowKey(CleanupRowKind.Item, "/work/y"), model.Cursor);

        model.Expand(1);

        Assert.Equal(new CleanupRowKey(CleanupRowKind.Item, "/work/y"), model.Cursor);
        Assert.Equal(5, model.CursorIndex);
    }

    [Fact]
    public void The_ticked_bytes_are_totalled_per_drive()
    {
        var model = new CleanupModel(path => path.StartsWith("/a", StringComparison.Ordinal) ? "A" : "B");

        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Category(Go, "go", true, ("/a/1", 10), ("/b/1", 20))]));

        Assert.Equal(10, model.TickedBytesByDrive()["A"]);
        Assert.Equal(20, model.TickedBytesByDrive()["B"]);
        Assert.Equal(2, model.TickedBytesByDrive().Count);
    }

    [Fact]
    public void A_category_with_a_message_has_no_items_and_cannot_be_ticked()
    {
        var model = new CleanupModel();

        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.WithMessage(Go, "go", "The folder is not there.")]));

        CleanupRow row = model.Rows[IndexOf(model, CleanupRowKind.Category, Go)];
        Assert.Equal("The folder is not there.", row.Message);
        Assert.Null(row.Count);
        Assert.Null(row.Size);
        Assert.False(model.CanTick(1));
        Assert.False(model.TickAt(1));
        Assert.Equal(CleanupBox.None, model.BoxOf(row));
    }

    [Fact]
    public void Reset_ticks_returns_each_category_to_its_own_setting()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([
            CleanupFixtures.Category(Go, "go", true, ("/work/a", 10)),
            CleanupFixtures.Category(Vitest, "vitest", false, ("/work/x", 5)),
        ]));
        model.TickAt(IndexOf(model, CleanupRowKind.Category, Vitest));
        Assert.Equal(15, model.TickedBytes);
        model.TickAt(IndexOf(model, CleanupRowKind.Category, Go));
        Assert.Equal(5, model.TickedBytes);

        model.ResetTicks();

        Assert.Equal(1, model.TickedCount);
        Assert.Equal(10, model.TickedBytes);
    }

    [Fact]
    public void The_cursor_moves_by_rows_and_stops_at_the_ends()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([
            CleanupFixtures.Category(Go, "go", false, ("/work/a", 10)),
            CleanupFixtures.Category(Vitest, "vitest", false, ("/work/x", 5)),
        ]));

        model.MoveCursor(5);
        Assert.Equal(2, model.CursorIndex);
        model.MoveCursor(-5);
        Assert.Equal(0, model.CursorIndex);
    }

    [Fact]
    public void Directory_groups_sum_descendants_and_toggle_them_together()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Category(Go, "go", false,
            ("/work/cache/a", 10), ("/work/cache/b", 20), ("/work/cache/c", 5), ("/work/other/c", 5))]));
        model.ExpandAll();
        int directory = model.Rows.ToList().FindIndex(row => row.Key.Kind == CleanupRowKind.Directory &&
            row.ShowPath?.TrimEnd('/') == "/work/cache");
        Assert.True(directory >= 0);
        Assert.Equal(35, model.Rows[directory].Size);
        Assert.Equal(3, model.Rows[directory].Count);
        Assert.True(model.TickAt(directory));
        Assert.Equal(3, model.TickedCount);
        Assert.Equal(35, model.TickedBytes);
        Assert.Equal(new[] { "/work/cache/a", "/work/cache/b", "/work/cache/c" },
            model.PlanDelete().Items.Select(item => item.Path).OrderBy(path => path).ToArray());
    }

    [Fact]
    public void Unsafe_category_ticks_only_overridable_items_and_preserves_safe_selection()
    {
        var recent = new ScanItem("/work/unsafe", Go, 12, 1, CleanupFixtures.Used);
        var category = CleanupFixtures.Category(Go, "go", true, ("/work/safe", 7)) with
        {
            Refused = [
                new RefusedItem(recent.Path, 12, new Cleanup.Core.Safety.CleanupRefusal(Cleanup.Core.Safety.RefusalKind.TooRecent, "Recent"), recent),
                new RefusedItem("/work/protected", null, new Cleanup.Core.Safety.CleanupRefusal(Cleanup.Core.Safety.RefusalKind.Protected, "Protected")),
            ],
        };
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([category]));
        int group = IndexOf(model, CleanupRowKind.KeptCategory, Go);
        Assert.Equal(12, model.Rows[group].Size);
        Assert.True(model.Rows[group].PartialSize);
        Assert.True(model.TickAt(group));
        Assert.Equal(2, model.TickedCount);
        Assert.Equal(19, model.TickedBytes);
        Assert.Equal(1, model.UnsafeTickedCount);
        Assert.Equal(12, model.UnsafeTickedBytes);
        Assert.Single(model.PlanDelete().UnsafeItems);
        model.Expand(group);
        int protectedRow = IndexOf(model, CleanupRowKind.Refused, "/work/protected");
        Assert.Equal(CleanupBox.None, model.BoxOf(model.Rows[protectedRow]));
        Assert.False(model.TickAt(protectedRow));
        model.SetResult(CleanupFixtures.Scan([category]));
        Assert.Equal(0, model.UnsafeTickedCount);
        Assert.Equal(1, model.TickedCount);
    }

    [Fact]
    public void A_zero_byte_item_is_selectable_even_when_the_category_totals_zero()
    {
        var model = new CleanupModel();
        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Category(Go, "go", false, ("/work/empty", 0))]));
        model.ExpandAll();
        Assert.True(model.TickAt(IndexOf(model, CleanupRowKind.Item, "/work/empty")));
        Assert.Equal(0, model.TickedBytes);
        Assert.Equal("/work/empty", Assert.Single(model.PlanDelete().Items).Path);
    }

    private static int IndexOf(CleanupModel model, CleanupRowKind kind, string id)
    {
        int index = model.Rows.ToList().FindIndex(row => row.Key == new CleanupRowKey(kind, id));
        Assert.True(index >= 0, $"No {kind} row '{id}'.");
        return index;
    }
}
