namespace Processes.Core.Tests;

public class ProcessTrackerTests
{
    private readonly ProcessTracker _tracker = new();

    [Fact]
    public void Rates_are_of_the_time_and_processors_since_the_read_before()
    {
        var first = _tracker.Update(Make.Snapshot(10, Make.Info(1, cpu: 1, disk: 100), Make.Info(2, cpu: 1, disk: 0)));
        Assert.All(first, row => Assert.Equal((0, 0d), (row.CpuShare, row.DiskRate!.Value)));
        Assert.Null(_tracker.CpuShare);
        Assert.Null(_tracker.DiskRate);

        var rows = _tracker.Update(Make.Snapshot(12, Make.Info(1, cpu: 2, disk: 300), Make.Info(2, cpu: 1.4, disk: 20)));

        Assert.Equal([25, 10], rows.Select(r => Math.Round(r.CpuShare, 6)));
        Assert.Equal([100, 10], rows.Select(r => r.DiskRate!.Value));
        Assert.Equal(35, _tracker.CpuShare!.Value, 6);
        Assert.Equal(110, _tracker.DiskRate);
    }

    [Fact]
    public void Shares_stay_within_0_and_100()
    {
        _tracker.Update(Make.Snapshot(0, Make.Info(1, cpu: 5), Make.Info(2), Make.Info(3)));

        var rows = _tracker.Update(Make.Snapshot(1, Make.Info(1, cpu: 4), Make.Info(2, cpu: 50), Make.Info(3, cpu: 50)));

        Assert.Equal([0, 100, 100], rows.Select(r => r.CpuShare));
        Assert.Equal(100, _tracker.CpuShare);
    }

    [Fact]
    public void A_clock_that_did_not_move_gives_zero()
    {
        _tracker.Update(Make.Snapshot(3, Make.Info(5, cpu: 1, disk: 1)));

        var rows = _tracker.Update(Make.Snapshot(3, Make.Info(5, cpu: 9, disk: 900), Make.Info(9, cpu: 9, disk: 900)));

        Assert.All(rows, row => Assert.Equal((0, 0d), (row.CpuShare, row.DiskRate!.Value)));
    }

    [Fact]
    public void A_process_that_started_since_the_read_before_counts_in_full_and_another_new_one_not()
    {
        _tracker.Update(Make.Snapshot(0, Make.Info(5, started: 50)));

        var rows = _tracker.Update(Make.Snapshot(2,
            Make.Info(5, started: 50), Make.Info(6, started: 40, cpu: 1, disk: 80), Make.Info(7, started: 60, cpu: 1, disk: 80),
            Make.Info(8, started: 60, disk: null)));

        Assert.Equal([0, 0, 25, 0], rows.Select(r => r.CpuShare));
        Assert.Equal([0, 0, 40, null], rows.Select(r => r.DiskRate));
    }

    [Fact]
    public void The_disk_rate_is_null_when_withheld_now_or_before()
    {
        _tracker.Update(Make.Snapshot(0, Make.Info(1, disk: null), Make.Info(2, disk: 5)));

        var rows = _tracker.Update(Make.Snapshot(1, Make.Info(1, disk: 5), Make.Info(2, disk: null)));

        Assert.Equal([null, null], rows.Select(r => r.DiskRate));
        Assert.Null(_tracker.DiskRate);
    }

    [Fact]
    public void A_missing_process_is_shown_as_ended_for_5_seconds_and_then_forgotten()
    {
        var key = Make.Info(1).Key;
        _tracker.Update(Make.Snapshot(0, Make.Info(1, memory: 7, cpu: 1, disk: 1)));

        var row = Assert.Single(_tracker.Update(Make.Snapshot(2)));
        Assert.True(row.Ended);
        Assert.Equal((7L, 0d, 0d), (row.Info.Memory, row.CpuShare, row.DiskRate!.Value));
        Assert.Equal(0, _tracker.CpuShare);
        Assert.Single(_tracker.Update(Make.Snapshot(6.9)));
        Assert.Single(_tracker.History(key));

        Assert.Empty(_tracker.Update(Make.Snapshot(7)));
        Assert.Empty(_tracker.History(key));
    }

    [Fact]
    public void A_process_that_comes_back_is_alive_again()
    {
        _tracker.Update(Make.Snapshot(0, Make.Info(1)));
        _tracker.Update(Make.Snapshot(2));

        Assert.False(Assert.Single(_tracker.Update(Make.Snapshot(4, Make.Info(1)))).Ended);
        Assert.True(Assert.Single(_tracker.Update(Make.Snapshot(8))).Ended);
        Assert.Single(_tracker.Update(Make.Snapshot(12)));
    }

    [Fact]
    public void History_keeps_the_last_60_reads_oldest_first()
    {
        for (int i = 0; i < 65; i++)
            _tracker.Update(Make.Snapshot(i, Make.Info(1, memory: i)));

        var history = _tracker.History(Make.Info(1).Key);

        Assert.Equal(Enumerable.Range(5, 60).Select(i => (long)i), history.Select(h => h.Memory));
    }

    [Theory]
    [InlineData("args")]
    [InlineData("program")]
    [InlineData("name")]
    [InlineData("service")]
    public void The_title_follows_what_it_is_made_of(string changed)
    {
        var info = Make.Info(1, name: "a", args: ["node", "a.js"]);
        string first = _tracker.Update(Make.Snapshot(0, info))[0].Title;

        // Equal arguments in a new list keep the title as it is.
        string same = _tracker.Update(Make.Snapshot(1, info with { Arguments = ["node", "a.js"] }))[0].Title;
        Assert.Same(first, same);

        var next = changed switch
        {
            "args" => info with { Arguments = ["node", "b.js"] },
            "program" => info with { Program = "/bin/bun" },
            "name" => info with { Name = "b", Arguments = null },
            _ => info with { Service = "web" },
        };
        Assert.NotEqual(first, _tracker.Update(Make.Snapshot(2, next))[0].Title);
    }

    [Fact]
    public void Shares_are_of_the_processors_that_the_caller_gives()
    {
        // A distro has 2 processors, and its shares are of the 8 of the machine.
        _tracker.Update(Make.Snapshot(0, Make.Info(1, system: "fedora")), processors: 8);

        var rows = _tracker.Update(Make.Snapshot(1, Make.Info(1, cpu: 2, system: "fedora"), Make.Info(2, cpu: 1, system: "fedora")), processors: 8);

        Assert.Equal([25, 12.5], rows.Select(r => r.CpuShare));
        Assert.Equal(37.5, _tracker.CpuShare);
    }

    [Fact]
    public void The_same_read_given_again_changes_nothing()
    {
        var key = Make.Info(1).Key;
        _tracker.Update(Make.Snapshot(0, Make.Info(1, disk: 0)));
        var snapshot = Make.Snapshot(2, Make.Info(1, cpu: 1, disk: 100));
        var rows = _tracker.Update(snapshot);

        var again = _tracker.Update(snapshot);

        Assert.Same(rows, again);
        Assert.Equal((25d, 50d), (again[0].CpuShare, again[0].DiskRate!.Value));
        Assert.Equal((25d, 50d), (_tracker.CpuShare!.Value, _tracker.DiskRate!.Value));
        Assert.Equal(2, _tracker.History(key).Count);
    }

    [Fact]
    public void Reading_and_writing_have_rates_of_their_own()
    {
        ProcessInfo Of(long? read, long? written) => Make.Info(1) with { Read = read, Written = written };
        var first = Assert.Single(_tracker.Update(Make.Snapshot(0, Of(100, null))));
        Assert.Equal((0d, null), (first.ReadRate, first.WriteRate));

        var second = Assert.Single(_tracker.Update(Make.Snapshot(2, Of(300, 50))));
        Assert.Equal((100d, null), (second.ReadRate, second.WriteRate));

        var third = Assert.Single(_tracker.Update(Make.Snapshot(4, Of(300, 70))));
        Assert.Equal((0d, 10d), (third.ReadRate, third.WriteRate));

        var ended = Assert.Single(_tracker.Update(Make.Snapshot(5)));
        Assert.Equal((0d, 0d, true), (ended.ReadRate, ended.WriteRate, ended.Ended));
    }
}
