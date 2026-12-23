using System.Text.Json;
using Logvu.Tui;
using Logvu.Core.Store;
using Logvu.Core.Timeline;
using Logvu.Core.Parsing;
using Logvu.Core.Reading;

namespace Logvu.Tests;

public sealed class ViewStateTests
{
    [Fact]
    public void Pending_jump_keeps_requested_position_until_its_load_completes()
    {
        var rows = Enumerable.Range(0, 1000).Select(i => new EventRow(
            new RowKey(1, i * 100L), new EventExtent(0, 0, 0, false, false),
            DateTimeOffset.UnixEpoch.AddSeconds(i), null, LogLevel.Unknown, null, "event", false, false, false));
        var source = new FakeTimelineSource(rows);
        var queue = new PostQueue();
        var model = new TimelineModel(source, queue.Post, FakeTimelineSource.CompareKeys);
        model.Start(5);
        queue.PumpUntil(() => model.SelectedRow is not null);
        model.JumpTo(new RowKey(1, 99500), 2);
        Assert.Equal(2, model.SelectedScreenRow);
        source.Held.Add(ReadKind.Newer);
        model.JumpTo(new RowKey(1, 0), 3);
        Assert.Equal((new RowKey(1, 0), 3), model.PendingPosition);
        source.CompleteOldest(ReadKind.Newer);
        queue.PumpUntil(() => model.SelectedRow?.Key == new RowKey(1, 0));
        Assert.Equal(0, model.SelectedScreenRow); // the first event has no preceding rows
    }

    [Fact]
    public void Resolves_file_identity_to_new_generation_and_rejects_replaced_files()
    {
        var state = new TimelineController.VisualState(1, true, "identity", 42);
        var member = new MemberInfo(17, "/log", "log", "identity", null!, MemberState.Dated, true, 100, null, true, null);
        Assert.Equal(new RowKey(17, 42), TimelineController.ResolveVisualRow(state, [member]));
        Assert.Null(TimelineController.ResolveVisualRow(state, [member with { Identity = "replacement" }]));
        Assert.Null(TimelineController.ResolveVisualRow(state, [member with { ReadCursor = 10 }]));
    }

    [Fact]
    public void Paused_location_round_trips_without_session_generation()
    {
        var state = new TimelineController.VisualState(1, true, "file-id", 123);
        string json = JsonSerializer.Serialize(state);
        Assert.Equal(state, JsonSerializer.Deserialize<TimelineController.VisualState>(json));
        Assert.DoesNotContain("Generation", json);
    }
}
