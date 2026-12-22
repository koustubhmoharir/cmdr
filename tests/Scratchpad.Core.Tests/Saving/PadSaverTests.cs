using System.Text;
using Scratchpad.Core.Saving;

namespace Scratchpad.Core.Tests.Saving;

public sealed class PadSaverTests : IDisposable
{
    // The background work, the results and the timers wait until the test runs them, so that it decides the order.
    private sealed class Scheduler : IPadSaveScheduler
    {
        private readonly Queue<Action> _work = new();
        private readonly Queue<Action> _posted = new();
        private readonly List<(TimeSpan Due, Action Action)> _timers = [];

        public TimeSpan Now { get; private set; }

        /// <summary>Whether background work runs at once, for a caller that blocks on it.</summary>
        public bool Immediate { get; set; }

        public int Jobs { get; private set; }

        public void Run(Action work)
        {
            Jobs++;
            if (Immediate)
            {
                work();
            }
            else
            {
                _work.Enqueue(work);
            }
        }

        public void Post(Action action) => _posted.Enqueue(action);

        public Action After(TimeSpan delay, Action action)
        {
            (TimeSpan, Action) timer = (Now + delay, action);
            _timers.Add(timer);
            return () => _timers.Remove(timer);
        }

        public void Work()
        {
            while (_work.TryDequeue(out Action? work))
            {
                work();
            }
        }

        public void Deliver()
        {
            while (_posted.TryDequeue(out Action? posted))
            {
                posted();
            }
        }

        public bool HasWork => _work.Count > 0;

        public bool Idle => _work.Count == 0 && _posted.Count == 0;

        public void Settle()
        {
            while (_work.Count > 0 || _posted.Count > 0)
            {
                Work();
                Deliver();
            }
        }

        public void Advance(TimeSpan time)
        {
            Now += time;
            foreach ((TimeSpan Due, Action Action) timer in _timers.Where(t => t.Due <= Now).ToArray())
            {
                _timers.Remove(timer);
                timer.Action();
            }
        }
    }

    private readonly string _folder = Directory.CreateTempSubdirectory("padsaver-").FullName;
    private readonly Scheduler _scheduler = new();
    private readonly List<Pad> _taken = [];

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string File_ => Path.Combine(_folder, "pad.adoc");

    private static string Text(string content) =>
        $":termex-scratchpad: 1\n:hardbreaks-option:\n\n[x=0,y=0]\n****\n{content}\n****\n";

    private static Pad Make(string content) => PadReader.Read(Text(content)).Pad!;

    private string Disk() => File.ReadAllText(File_);

    private void Outside(string content) => File.WriteAllText(File_, Text(content));

    private PadSaver Open(string content = "start")
    {
        Outside(content);
        PadSaver saver = PadSaver.Open(File_, _scheduler, out _);
        saver.TookOver += _taken.Add;
        return saver;
    }

    private void Check(PadSaver saver)
    {
        saver.Check();
        _scheduler.Settle();
    }

    private static string Content(Pad pad) => ((TextBlock)pad.Blocks[0]).Content;

    [Fact]
    public void A_change_is_written_at_once_and_only_the_newest_waits_while_a_write_runs()
    {
        using PadSaver saver = Open();
        saver.Changed(Make("a"));
        Assert.Equal(PadSaveState.Saving, saver.State);
        saver.Changed(Make("b"));
        saver.Changed(Make("c"));
        _scheduler.Settle();
        Assert.Equal(2, _scheduler.Jobs);
        Assert.Equal(Text("c"), Disk());
        Assert.Equal(PadSaveState.Saved, saver.State);
        Assert.False(saver.HasUnwritten);
        Assert.False(saver.IsDirty);
    }

    [Fact]
    public void Our_own_writes_are_not_changes_from_outside_also_when_their_end_is_not_seen()
    {
        using PadSaver saver = Open();
        saver.Changed(Make("a"));
        _scheduler.Work();
        saver.Check();
        _scheduler.Settle();
        Check(saver);
        Assert.Empty(_taken);
        Assert.Equal(PadSaveState.Saved, saver.State);
    }

    [Fact]
    public void A_write_is_dirty_when_it_takes_long()
    {
        using PadSaver saver = Open();
        int changes = 0;
        saver.StateChanged += () => changes++;
        saver.Changed(Make("a"));
        Assert.False(saver.IsDirty);
        int before = changes;
        _scheduler.Advance(PadSaver.SlowAfter + TimeSpan.FromSeconds(1));
        Assert.True(saver.IsDirty);
        Assert.True(changes > before);
        _scheduler.Settle();
        Assert.False(saver.IsDirty);
    }

    [Fact]
    public void A_change_from_outside_is_taken_over_when_nothing_waits()
    {
        using PadSaver saver = Open();
        Outside("theirs");
        Check(saver);
        Assert.Equal("theirs", Content(Assert.Single(_taken)));
        Assert.Equal(PadSaveState.Saved, saver.State);
    }

    [Fact]
    public void A_change_from_outside_after_a_write_and_before_its_result_is_taken_over_later()
    {
        using PadSaver saver = Open();
        saver.Changed(Make("a"));
        _scheduler.Work();
        Outside("theirs");
        _scheduler.Deliver();
        Check(saver);
        Assert.Equal("theirs", Content(Assert.Single(_taken)));
    }

    [Fact]
    public void A_change_by_the_user_between_a_check_and_its_takeover_is_a_conflict()
    {
        using PadSaver saver = Open();
        Outside("theirs");
        saver.Check();
        _scheduler.Work();
        saver.Changed(Make("mine"));
        _scheduler.Settle();
        Assert.Empty(_taken);
        Assert.Equal(PadPause.Changed, saver.Pause);
        Assert.True(saver.HasUnwritten);
        Assert.True(saver.IsDirty);
        Assert.Equal(Text("theirs"), Disk());
    }

    [Fact]
    public void A_change_during_a_check_is_written_after_it()
    {
        using PadSaver saver = Open();
        saver.Check();
        saver.Changed(Make("mine"));
        _scheduler.Settle();
        Assert.Equal(Text("mine"), Disk());
        Assert.Empty(_taken);
    }

    [Fact]
    public void A_write_does_not_overwrite_a_change_from_outside_and_nothing_is_written_while_paused()
    {
        using PadSaver saver = Open();
        saver.Changed(Make("mine"));
        Outside("theirs");
        _scheduler.Settle();
        Assert.Equal(PadPause.Changed, saver.Pause);
        bool? flushed = null;
        saver.Flush(ok => flushed = ok);
        Assert.False(flushed);

        saver.Changed(Make("mine 2"));
        Check(saver);
        Assert.Equal(Text("theirs"), Disk());

        saver.KeepMine(Make("mine 2"));
        _scheduler.Settle();
        Assert.Equal(Text("mine 2"), Disk());
        Assert.Equal(PadSaveState.Saved, saver.State);
    }

    [Fact]
    public void A_third_change_while_the_question_is_open_pauses_again()
    {
        using PadSaver saver = Open();
        saver.Changed(Make("mine"));
        Outside("theirs");
        _scheduler.Settle();
        Outside("third");
        saver.KeepMine(Make("mine"));
        _scheduler.Settle();
        Assert.Equal(PadPause.Changed, saver.Pause);
        Assert.Equal(Text("third"), Disk());
        Assert.True(saver.HasUnwritten);
    }

    [Fact]
    public void Reload_takes_the_file_and_drops_what_waits()
    {
        using PadSaver saver = Open();
        saver.Changed(Make("mine"));
        Outside("theirs");
        _scheduler.Settle();
        saver.Reload();
        _scheduler.Settle();
        Assert.Equal("theirs", Content(Assert.Single(_taken)));
        Assert.False(saver.HasUnwritten);
        Assert.Equal(PadSaveState.Saved, saver.State);
        Assert.Equal(Text("theirs"), Disk());
    }

    [Fact]
    public void A_failed_write_is_tried_again_every_five_seconds_and_at_the_next_change()
    {
        using PadSaver saver = Open();
        bool fail = true;
        saver.BeforeSave = () =>
        {
            if (fail)
            {
                throw new IOException("disk full");
            }
        };
        saver.Changed(Make("a"));
        bool? flushed = null;
        saver.Flush(ok => flushed = ok);
        _scheduler.Settle();
        Assert.False(flushed);
        Assert.Equal(PadSaveState.Failed, saver.State);
        Assert.Equal("disk full", saver.Failure);
        Assert.True(saver.IsDirty);
        Assert.True(saver.HasUnwritten);
        int jobs = _scheduler.Jobs;

        _scheduler.Advance(PadSaver.RetryInterval);
        _scheduler.Settle();
        Assert.Equal(jobs + 1, _scheduler.Jobs);
        saver.Changed(Make("b"));
        _scheduler.Settle();
        Assert.Equal(jobs + 2, _scheduler.Jobs);
        Assert.Equal(Text("start"), Disk());

        fail = false;
        _scheduler.Advance(PadSaver.RetryInterval);
        _scheduler.Settle();
        Assert.Equal(Text("b"), Disk());
        Assert.Null(saver.Failure);
        Assert.False(saver.IsDirty);
    }

    [Fact]
    public void A_flush_tries_a_failed_write_again()
    {
        using PadSaver saver = Open();
        bool fail = true;
        saver.BeforeSave = () =>
        {
            if (fail)
            {
                throw new IOException("locked");
            }
        };
        saver.Changed(Make("a"));
        _scheduler.Settle();
        fail = false;
        bool? flushed = null;
        saver.Flush(ok => flushed = ok);
        _scheduler.Settle();
        Assert.True(flushed);
        Assert.Equal(Text("a"), Disk());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_deleted_file_pauses_and_Keep_writes_it_again(bool withChange)
    {
        using PadSaver saver = Open();
        if (withChange)
        {
            saver.Changed(Make("mine"));
        }

        File.Delete(File_);
        if (withChange)
        {
            _scheduler.Settle();
        }
        else
        {
            Check(saver);
        }

        Assert.Equal(PadPause.Deleted, saver.Pause);
        Assert.False(File.Exists(File_));
        saver.KeepMine(Make("mine"));
        _scheduler.Settle();
        Assert.Equal(Text("mine"), Disk());
        Assert.Equal(PadSaveState.Saved, saver.State);
    }

    [Theory]
    [InlineData("start", 0)]
    [InlineData("theirs", 1)]
    public void A_file_that_comes_back_ends_the_pause_when_nothing_waits(string content, int taken)
    {
        using PadSaver saver = Open();
        File.Delete(File_);
        Check(saver);
        Outside(content);
        Check(saver);
        Assert.Equal(PadPause.None, saver.Pause);
        Assert.Equal(taken, _taken.Count);
    }

    [Fact]
    public void A_file_that_is_no_scratchpad_pauses_with_the_reason_and_is_overwritten_only_on_request()
    {
        using PadSaver saver = Open();
        File.WriteAllText(File_, "= Title\n");
        Check(saver);
        Assert.Equal(PadPause.NotAScratchpad, saver.Pause);
        Assert.NotNull(saver.PauseError);

        saver.Reload();
        _scheduler.Settle();
        Assert.Equal(PadPause.NotAScratchpad, saver.Pause);
        Assert.Empty(_taken);

        saver.KeepMine(Make("mine"));
        _scheduler.Settle();
        Assert.Equal(Text("mine"), Disk());
    }

    [Fact]
    public void Bytes_that_cannot_be_decoded_pause_saving()
    {
        using PadSaver saver = Open();
        File.WriteAllBytes(File_, [0xC3, 0x28, 0x0A]);
        saver.Changed(Make("mine"));
        _scheduler.Settle();
        Assert.Equal(PadPause.NotAScratchpad, saver.Pause);
        Assert.Equal([0xC3, 0x28, 0x0A], File.ReadAllBytes(File_));
    }

    [Fact]
    public void The_encoding_the_byte_order_mark_and_the_line_breaks_are_kept()
    {
        string crlf = Text("start").Replace("\n", "\r\n", StringComparison.Ordinal);
        File.WriteAllText(File_, crlf, new UnicodeEncoding(bigEndian: false, byteOrderMark: true));
        using PadSaver saver = PadSaver.Open(File_, _scheduler, out Pad pad);
        saver.Changed(PadReader.Read(crlf.Replace("start", "next", StringComparison.Ordinal)).Pad!);
        _scheduler.Settle();
        byte[] bytes = File.ReadAllBytes(File_);
        Assert.Equal([0xFF, 0xFE], bytes[..2]);
        Assert.Equal(crlf.Replace("start", "next", StringComparison.Ordinal), Encoding.Unicode.GetString(bytes[2..]));
    }

    [Fact]
    public void A_new_and_an_empty_file_are_written_at_once_and_another_file_is_refused()
    {
        using (PadSaver created = PadSaver.Create(File_, _scheduler, out Pad pad))
        {
            _scheduler.Settle();
            Assert.Equal(pad.Text, Disk());
        }

        File.WriteAllText(File_, string.Empty);
        using (PadSaver empty = PadSaver.Open(File_, _scheduler, out Pad pad))
        {
            _scheduler.Settle();
            Assert.Equal(pad.Text, Disk());
            Assert.True(PadReader.Read(Disk()).Success);
        }

        File.WriteAllText(File_, "= Title\n");
        IOException refused = Assert.Throws<IOException>(() => PadSaver.Open(File_, _scheduler, out _));
        Assert.Contains("Not a scratchpad: line ", refused.Message);
    }

    [Fact]
    public void Disposing_writes_what_waits_behind_a_write()
    {
        PadSaver saver = Open();
        saver.Changed(Make("a"));
        saver.Changed(Make("b"));
        _scheduler.Work();
        _scheduler.Immediate = true;
        saver.Dispose();
        Assert.Equal(Text("b"), Disk());
        _scheduler.Settle();
    }

    [Fact]
    public void Disposing_a_saver_that_failed_drops_what_waits_and_answers_the_flushes()
    {
        PadSaver saver = Open();
        saver.Changed(Make("a"));
        bool? flushed = null;
        saver.Flush(ok => flushed = ok);
        _scheduler.Advance(PadSaver.SlowAfter + TimeSpan.FromSeconds(1));
        saver.Dispose();
        Assert.False(flushed);

        // The running write ends by itself, and its result is ignored.
        _scheduler.Settle();
        Assert.Equal(Text("a"), Disk());
    }

    [Fact]
    public void Waiting_takes_a_finished_result_and_gives_up_on_one_that_does_not_end()
    {
        using PadSaver saver = Open();
        saver.Changed(Make("a"));
        Assert.False(saver.Wait(TimeSpan.Zero));
        _scheduler.Work();
        Assert.True(saver.Wait(TimeSpan.Zero));
        Assert.False(saver.HasUnwritten);
        _scheduler.Deliver();
    }

    [Fact]
    public void Verify_accepts_the_text_of_a_pad_and_refuses_another()
    {
        Assert.Null(PadSaver.Verify(Make("a"), Text("a")));
        Assert.NotNull(PadSaver.Verify(Make("a"), Text("b")));
        Assert.NotNull(PadSaver.Verify(Make("a"), "= Title\n"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_outside_change_back_to_a_text_that_was_written_before_is_one_from_outside(bool typing)
    {
        PadSaver saver = Open();
        saver.Changed(Make("mine"));
        _scheduler.Settle();
        Outside("theirs");
        Check(saver);
        Assert.Equal("theirs", ((TextBlock)Assert.Single(_taken).Blocks[0]).Content);

        Outside("mine");
        if (typing)
        {
            saver.Changed(Make("theirs and more"));
            _scheduler.Settle();
            Assert.Equal(PadPause.Changed, saver.Pause);
            Assert.Equal(Text("mine"), Disk());
        }
        else
        {
            Check(saver);
            Assert.Equal("mine", ((TextBlock)_taken[1].Blocks[0]).Content);
        }
    }

    [Fact]
    public void In_random_orders_no_unseen_version_is_overwritten_and_the_newest_state_is_written()
    {
        var overwritten = new List<string>();
        for (int seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            PadSaver saver = Open();
            string shown = Text("start");

            // What the user or the saver knows the file to hold, and what it held when a job last looked at it.
            string known = shown;
            string looked = shown;
            var versions = new List<string> { shown };
            bool fail = false;
            bool wrote = false;
            saver.TookOver += pad =>
            {
                shown = known = pad.Text;
                saver.Changed(pad);
            };
            saver.BeforeSave = () =>
            {
                if (File.Exists(File_) && Disk() != known)
                {
                    overwritten.Add($"seed {seed}: {Disk()}");
                }

                if (fail)
                {
                    throw new IOException("full");
                }

                wrote = true;
            };

            void Work()
            {
                if (!_scheduler.HasWork)
                {
                    return;
                }

                wrote = false;
                _scheduler.Work();
                looked = File.Exists(File_) ? Disk() : string.Empty;
                if (wrote)
                {
                    known = looked;
                    versions.Add(looked);
                }
            }

            for (int step = 0; step < 60; step++)
            {
                switch (random.Next(10))
                {
                    case 0 or 1 or 2:
                        Pad typed = Make($"typed {seed} {step}");
                        shown = typed.Text;
                        saver.Changed(typed);
                        break;
                    case 3:
                        File.WriteAllText(File_, random.Next(2) == 0 ? versions[random.Next(versions.Count)] : Outer(seed, step));
                        break;
                    case 4 when random.Next(3) == 0:
                        File.Delete(File_);
                        break;
                    case 5:
                        saver.Check();
                        break;
                    case 6:
                        Work();
                        break;
                    case 7:
                        _scheduler.Deliver();
                        break;
                    case 8:
                        fail = random.Next(3) == 0;
                        _scheduler.Advance(TimeSpan.FromSeconds(random.Next(7)));
                        break;
                    default:
                        if (saver.Pause != PadPause.None && _scheduler.Idle)
                        {
                            if (random.Next(2) == 0)
                            {
                                known = looked;
                                saver.KeepMine(PadReader.Read(shown).Pad!);
                            }
                            else
                            {
                                saver.Reload();
                            }
                        }

                        break;
                }
            }

            fail = false;
            for (int round = 0; round < 6; round++)
            {
                while (!_scheduler.Idle)
                {
                    Work();
                    _scheduler.Deliver();
                }

                _scheduler.Advance(TimeSpan.FromSeconds(6));
                if (saver.Pause != PadPause.None && _scheduler.Idle)
                {
                    known = looked;
                    saver.KeepMine(PadReader.Read(shown).Pad!);
                }
                else if (round < 5)
                {
                    saver.Check();
                }
            }

            _scheduler.Settle();
            Assert.Equal((seed, PadSaveState.Saved, shown), (seed, saver.State, Disk()));
            saver.Dispose();
            _scheduler.Settle();
        }

        Assert.Empty(overwritten);

        static string Outer(int seed, int step) => Text($"outside {seed} {step}");
    }
}
