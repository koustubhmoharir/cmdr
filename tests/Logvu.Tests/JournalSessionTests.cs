using Logvu.Core.Timeline;
using Logvu.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Logvu.Tests;

[Collection("Terminal GUI")]
public sealed class JournalSessionTests : IDisposable
{
    private readonly IApplication _app = Application.Create();
    private readonly PostQueue _posted = new();

    public JournalSessionTests() => _app.Init("ansi");
    public void Dispose() => _app.Dispose();

    [Fact]
    public void OlderRequestAndPrependPreserveSelection()
    {
        using var session = new JournalSession(new FakeEditorHost(_app), "journal", _posted.Post);
        session.Timeline.Model.Resize(2);
        session.AppendBatch(["{\"__CURSOR\":\"c\",\"MESSAGE\":\"c\"}", "{\"__CURSOR\":\"d\",\"MESSAGE\":\"d\"}"]);
        _posted.PumpUntil(() => session.Timeline.Model.VisibleRows.Count == 2, "initial rows");
        session.Timeline.Model.Execute(TimelineCommand.Up);
        string? requested = null;
        session.OlderRequested += cursor => requested = cursor;
        Assert.True(session.Timeline.Window.NewKeyDownEvent(Key.F5));
        Assert.Equal("c", requested);
        session.PrependBatch(["{\"__CURSOR\":\"a\",\"MESSAGE\":\"a\"}", "{\"__CURSOR\":\"b\",\"MESSAGE\":\"b\"}"]);
        _posted.PumpUntil(() => !session.Timeline.Model.IsLoading, "the reload after prepend");
        Assert.Equal("c", session.Timeline.Model.SelectedRow!.Preview);
        session.Timeline.Model.Execute(TimelineCommand.Up);
        _posted.PumpUntil(() => session.Timeline.Model.SelectedRow?.Preview == "b", "the older row");
    }

    [Fact]
    public void FollowsAppendsAndKeepsReadingWhileHidden()
    {
        using var session = new JournalSession(new FakeEditorHost(_app), "journal", _posted.Post);
        session.Timeline.Model.Resize(2);
        session.AppendBatch(["{\"MESSAGE\":\"one\"}", "{\"MESSAGE\":\"two\"}"]);
        _posted.PumpUntil(() => session.Timeline.Model.VisibleRows.Count == 2, "the initial journal entries");
        Assert.Equal("two", session.Timeline.Model.SelectedRow!.Preview);
        session.Timeline.Model.Execute(TimelineCommand.Up);
        session.Deactivate();
        session.Append("{\"MESSAGE\":\"three\"}");
        Assert.Equal(TimelineMode.Paused, session.Timeline.Model.Mode);
        Assert.Equal(1, session.Timeline.Model.NewCount);
        session.Activate();
        session.Timeline.Model.Execute(TimelineCommand.End);
        _posted.PumpUntil(() => session.Timeline.Model.SelectedRow?.Preview == "three", "the newest journal entry");
    }
}
