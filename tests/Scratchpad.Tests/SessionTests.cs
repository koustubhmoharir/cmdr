using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Scratchpad.Core.Saving;
using Scratchpad.Tui;
using Shared.Tui;
using Termex.Tests;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Scratchpad.Tests;

[Collection("Terminal GUI")]
public sealed class SessionTests
{
    private static readonly string One = PadRig.Text(PadRig.Note(0, 0, "mine"));
    private static readonly string Theirs = PadRig.Text(PadRig.Note(0, 0, "theirs"));
    private const string Plain = "= Title\n\nNo scratchpad.\n";

    private static string Content(PadRig rig) => ((TextBlock)rig.Pad.Blocks[0]).Content;

    private static void Edit(PadRig rig, string text) => rig.Press([Key.Enter, Key.End, .. text.Select(c => new Key(c))]);

    private static IEnumerable<bool> Outside(PadRig rig, string? text)
    {
        if (text is null)
        {
            File.Delete(rig.Path);
        }
        else
        {
            File.WriteAllText(rig.Path, text);
        }

        rig.Window.Tick();
        yield return true;
    }

    // A change from outside that a change in the pad runs into: the write sees it before the check of the second does.
    private static IEnumerable<bool> Conflict(PadRig rig, string? text)
    {
        if (text is null)
        {
            File.Delete(rig.Path);
        }
        else
        {
            File.WriteAllText(rig.Path, text);
        }

        Edit(rig, "+");
        foreach (bool tick in rig.Dialog()) yield return tick;
    }

    [Fact]
    public void Matches_takes_only_AsciiDoc_files_that_read_as_scratchpads()
    {
        using var folder = new TempFolder();
        var factory = new ScratchpadEditorFactory();
        Assert.True(factory.Matches(folder.Write("a.adoc", One)));
        Assert.True(factory.Matches(folder.Write("a.ASC", One)));
        Assert.False(factory.Matches(folder.Write("a.txt", One)));
        Assert.False(factory.Matches(folder.Write("b.adoc", Plain)));
        Assert.False(factory.Matches(folder.Path("missing.adoc")));
        Assert.False(factory.Matches(folder.Write("empty.adoc", string.Empty)));

        string broken = folder.Write("c.adoc", ":termex-scratchpad: 1\n\nloose text\n");
        Assert.False(factory.Matches(broken));
        Assert.StartsWith("Not a scratchpad: line 3: ", factory.Refusal(broken));
        Assert.Null(factory.Refusal(folder.Path("b.adoc")));
        Assert.Null(factory.Refusal(folder.Path("a.adoc")));
    }

    [Fact]
    public void Open_refuses_another_file_with_the_line_and_makes_an_empty_one_a_scratchpad()
    {
        using var folder = new TempFolder();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var factory = new ScratchpadEditorFactory();
        var host = new FakeHost(app);
        string plain = folder.Write("plain.adoc", Plain);
        IOException refused = Assert.Throws<IOException>(() => factory.Open(host, plain, FileCreation.None));
        Assert.Contains("line", refused.Message);
        Assert.Equal(Plain, File.ReadAllText(plain));
        Assert.Throws<IOException>(() => factory.Open(host, folder.Root, FileCreation.None));
        Assert.Throws<IOException>(() => factory.Open(host, folder.Path("no/such.adoc"), FileCreation.Confirmed));

        string empty = folder.Write("empty.adoc", string.Empty);
        using IEditorSession session = factory.Open(host, empty, FileCreation.None)!;
        session.PrepareToLeave();
        Assert.Contains(":termex-scratchpad:", File.ReadAllText(empty));
    }

    [Fact]
    public void A_change_is_written_by_itself_and_leaving_waits_for_it()
    {
        PadRig.Run(One, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            int changes = 0;
            rig.Session.Changed += () => changes++;
            long revision = rig.Session.Revision;
            Edit(rig, "!");
            Assert.True(rig.Session.Revision > revision);
            Assert.True(changes > 0);
            Assert.False(rig.Session.IsDirty);
            Assert.True(rig.Session.PrepareToLeave());
            Assert.Contains("mine!", rig.File());
            Assert.False(rig.Session.IsDirty);

            bool? saved = null;
            rig.Press(Key.CursorLeft);
            rig.Session.Save(ok => saved = ok);
            foreach (bool tick in UiScenario.Until(() => saved is not null)) yield return tick;
            Assert.True(saved);
        }
    }

    [Fact]
    public void The_position_is_captured_and_restored()
    {
        PadRig.Run(One, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            PadCursor cursor = rig.Cursor;
            PadPoint origin = rig.Window.Canvas.Origin;
            Action back = ((IEditorHistory)rig.Session).CapturePosition();
            rig.Press(Key.End.WithCtrl, Key.CursorDown, Key.CursorDown, Key.CursorDown);
            back();
            Assert.Equal(cursor, rig.Cursor);
            Assert.Equal(origin, rig.Window.Canvas.Origin);
            yield break;
        }
    }

    [Fact]
    public void A_change_from_outside_with_nothing_waiting_is_taken_over()
    {
        PadRig.Run(One, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            foreach (bool tick in Outside(rig, Theirs)) yield return tick;
            foreach (bool tick in UiScenario.Until(() => Content(rig) == "theirs")) yield return tick;
            Assert.False(rig.Scope.HasOpenDialog);
            Assert.False(rig.Session.IsDirty);
        }
    }

    [Fact]
    public void A_conflict_answered_with_Keep_mine_writes_the_pad()
    {
        PadRig.Run(One, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            foreach (bool tick in Conflict(rig, Theirs)) yield return tick;
            Assert.Equal(["Keep mine", "Reload"], rig.Buttons);
            Assert.True(rig.Session.IsDirty);
            Assert.Contains("theirs", rig.File());
            rig.Answer("Keep mine");
            foreach (bool tick in rig.Saved()) yield return tick;
            Assert.Contains("mine+", rig.File());
            Assert.False(rig.Session.IsDirty);
        }
    }

    [Fact]
    public void A_conflict_answered_with_Reload_takes_the_file_and_undo_brings_the_changes_back()
    {
        PadRig.Run(One, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            foreach (bool tick in Conflict(rig, Theirs)) yield return tick;
            rig.Answer("Reload");
            foreach (bool tick in UiScenario.Until(() => Content(rig) == "theirs" && !rig.Session.IsDirty)) yield return tick;
            rig.Press(Key.Z.WithCtrl);
            Assert.Equal("mine+", Content(rig));
            foreach (bool tick in rig.Saved()) yield return tick;
        }
    }

    [Fact]
    public void A_dismissed_question_keeps_saving_paused_and_Ctrl_S_asks_again()
    {
        PadRig.Run(One, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            foreach (bool tick in Conflict(rig, Theirs)) yield return tick;
            rig.Press(Key.Esc);
            foreach (bool tick in rig.NoDialog()) yield return tick;
            Assert.True(rig.Session.IsDirty);
            Assert.Contains("Saving is paused: the file changed on disk", rig.MessageLine);
            rig.Window.Tick();
            yield return true;
            yield return true;
            Assert.False(rig.Scope.HasOpenDialog);
            Assert.Contains("theirs", rig.File());

            bool? saved = null;
            rig.Session.Save(ok => saved = ok);
            foreach (bool tick in rig.Dialog()) yield return tick;
            rig.Answer("Keep mine");
            foreach (bool tick in UiScenario.Until(() => saved is not null)) yield return tick;
            Assert.True(saved);
            Assert.Contains("mine+", rig.File());
        }
    }

    [Theory]
    [InlineData("Keep")]
    [InlineData("Close")]
    public void A_deleted_file_is_written_again_or_the_tab_closed(string answer)
    {
        PadRig.Run(One, rig => Steps(rig, answer));

        static IEnumerable<bool> Steps(PadRig rig, string answer)
        {
            foreach (bool tick in Outside(rig, null)) yield return tick;
            foreach (bool tick in rig.Dialog()) yield return tick;
            Assert.Equal(["Keep", "Close"], rig.Buttons);
            rig.Answer(answer);
            if (answer == "Keep")
            {
                foreach (bool tick in rig.Saved()) yield return tick;
            }
            else
            {
                foreach (bool tick in UiScenario.Until(() => rig.Host.Closed.Count == 1)) yield return tick;
                Assert.False(File.Exists(rig.Path));
            }
        }
    }

    [Fact]
    public void A_file_that_is_no_scratchpad_any_more_is_opened_as_AsciiDoc_on_request()
    {
        PadRig.Run(One, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            foreach (bool tick in Outside(rig, Plain)) yield return tick;
            foreach (bool tick in rig.Dialog()) yield return tick;
            Assert.Equal(["Open as AsciiDoc", "Keep mine"], rig.Buttons);
            rig.Answer("Open as AsciiDoc");
            foreach (bool tick in UiScenario.Until(() => rig.Host.Reopened.Count == 1)) yield return tick;
            Assert.Equal("adoc", rig.Host.Reopened[0]);
            Assert.Equal(Plain, rig.File());
        }
    }

    [Fact]
    public void With_unsaved_changes_a_file_that_is_no_scratchpad_any_more_is_kept_by_default()
    {
        PadRig.Run(One, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            foreach (bool tick in Conflict(rig, Plain)) yield return tick;
            Assert.Equal(["Keep mine", "Open as AsciiDoc"], rig.Buttons);
            rig.Press(Key.Enter);
            foreach (bool tick in rig.Saved()) yield return tick;
            Assert.Contains("mine+", rig.File());
            Assert.Empty(rig.Host.Reopened);
        }
    }

    [Fact]
    public void With_nothing_unsaved_Keep_mine_writes_the_pad_over_the_other_file()
    {
        PadRig.Run(One, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            foreach (bool tick in Outside(rig, Plain)) yield return tick;
            foreach (bool tick in rig.Dialog()) yield return tick;
            rig.Answer("Keep mine");
            foreach (bool tick in rig.Saved()) yield return tick;
            Assert.Contains("mine", rig.File());
        }
    }

    [Fact]
    public void With_unsaved_changes_opening_as_AsciiDoc_leaves_the_other_file_as_it_is()
    {
        PadRig.Run(One, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            foreach (bool tick in Conflict(rig, Plain)) yield return tick;
            rig.Answer("Open as AsciiDoc");
            foreach (bool tick in UiScenario.Until(() => rig.Host.Reopened.Count == 1)) yield return tick;
            Assert.Equal(Plain, rig.File());
        }
    }

    [Fact]
    public void A_failed_write_shows_the_reason_and_marks_the_tab()
    {
        PadRig.Run(One, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            // A folder in the place of the file cannot be written and is no file that was deleted.
            File.SetAttributes(rig.Path, FileAttributes.ReadOnly);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(Path.GetDirectoryName(rig.Path)!, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            }

            try
            {
                Edit(rig, "!");
                foreach (bool tick in UiScenario.Until(() => rig.Saver.State == PadSaveState.Failed)) yield return tick;
                Assert.True(rig.Session.IsDirty);
                Assert.Contains("Not saved: ", rig.MessageLine);
            }
            finally
            {
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(Path.GetDirectoryName(rig.Path)!, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }

                File.SetAttributes(rig.Path, FileAttributes.Normal);
            }

            bool? saved = null;
            rig.Session.Save(ok => saved = ok);
            foreach (bool tick in UiScenario.Until(() => saved is not null)) yield return tick;
            Assert.True(saved);
            Assert.DoesNotContain("Not saved", rig.MessageLine);
        }
    }
}
