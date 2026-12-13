using Logvu.Tui;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Logvu.Tests;

/// <summary>
/// The key hints of logvu as data: the texts are the ones the status line has always shown, each label's span performs its key, and the
/// spans stay inside the text. The builders are tested with the shared hints (in Shared.Tui.Tests).
/// </summary>
public sealed class LogvuHintsTests
{
    [Fact]
    public void The_texts_are_the_hints_the_status_line_has_always_shown()
    {
        Assert.Equal("f Filter  -/+ Level  Space Pause/follow  c Copy event  End Newest  F4 Edit config  ^O Open", LogvuHints.Timeline.Text);
        Assert.Equal("f Filter  -/+ Level  Space Pause/follow  c Copy selection  End Newest  F4 Edit config  ^O Open", LogvuHints.TimelineSelection.Text);
        Assert.Equal("f Filter on value  Enter Toggle  z Fold  r Raw  c Copy line  F4 Edit config  ←/Esc Back", LogvuHints.Detail.Text);
        Assert.Equal("f Filter on value  Enter Toggle  z Fold  r Raw  c Copy selection  F4 Edit config  ←/Esc Back", LogvuHints.DetailSelection.Text);
        Assert.Equal("n Older  N Newer", SearchMessages.TimelineKeys.Text);
        Assert.Equal("n Next  N Prev", SearchMessages.DetailKeys.Text);
    }

    [Fact]
    public void The_controller_strings_are_the_texts_of_the_data()
    {
        Assert.Equal(LogvuHints.Timeline.Text, TimelineController.Hints);
        Assert.Equal(LogvuHints.TimelineSelection.Text, TimelineController.SelectionHints);
        Assert.Equal(LogvuHints.Detail.Text, TimelineController.DetailHints);
        Assert.Equal(LogvuHints.DetailSelection.Text, TimelineController.DetailSelectionHints);
    }

    [Fact]
    public void Minus_and_plus_are_clickable_and_the_level_word_and_the_slash_are_not()
    {
        Hint hint = LogvuHints.Timeline;

        Assert.Equal((Key)'-', KeyAt(hint, "-/+"));
        Assert.Equal((Key)'+', KeyAt(hint, "+ Level"));
        Assert.Null(KeyAt(hint, "/+"));
        Assert.Null(KeyAt(hint, "Level"));
    }

    [Theory]
    [InlineData("f Filter", "f")]
    [InlineData("Space Pause", "Space")]
    [InlineData("c Copy event", "c")]
    [InlineData("End Newest", "End")]
    [InlineData("^O Open", "^O")]
    public void Each_label_performs_its_key(string label, string key)
    {
        Key expected = key switch
        {
            "^O" => Key.O.WithCtrl,
            "Space" => Key.Space,
            "End" => Key.End,
            _ => (Key)key[0],
        };

        Assert.Equal(expected, KeyAt(LogvuHints.Timeline, label));
    }

    [Fact]
    public void The_whole_label_of_a_detail_hint_performs_its_key_and_the_escape_hint_is_esc()
    {
        Hint hint = LogvuHints.Detail;

        Assert.Equal((Key)'f', KeyAt(hint, "f Filter on value"));
        Assert.Equal(Key.Enter, KeyAt(hint, "Enter Toggle"));
        Assert.Equal((Key)'z', KeyAt(hint, "z Fold"));
        Assert.Equal((Key)'r', KeyAt(hint, "r Raw"));
        Assert.Equal((Key)'c', KeyAt(hint, "c Copy line"));
        Assert.Equal(Key.Esc, KeyAt(hint, "←/Esc Back"));
        Assert.Equal(Key.Esc, KeyAt(hint, "←"));
    }

    [Fact]
    public void The_search_hints_perform_n_and_shift_n()
    {
        Assert.Equal((Key)'n', KeyAt(SearchMessages.TimelineKeys, "n Older"));
        Assert.Equal((Key)'N', KeyAt(SearchMessages.TimelineKeys, "N Newer"));
        Assert.Equal((Key)'n', KeyAt(SearchMessages.DetailKeys, "n Next"));
        Assert.Equal((Key)'N', KeyAt(SearchMessages.DetailKeys, "N Prev"));
    }

    [Fact]
    public void Joined_search_and_timeline_hints_keep_their_targets_at_their_places_in_the_joined_text()
    {
        Hint joined = KeyHints.Join(SearchMessages.TimelineKeys, LogvuHints.Timeline);

        Assert.Equal("n Older  N Newer  " + LogvuHints.Timeline.Text, joined.Text);
        Assert.Equal((Key)'n', KeyAt(joined, "n Older"));
        Assert.Equal((Key)'f', KeyAt(joined, "f Filter"));
    }

    [Fact]
    public void The_right_part_is_the_palette_key_and_the_quit_key_and_both_are_clickable()
    {
        Assert.Equal("^F1 Commands  ^Q Quit", LogvuHints.Right.Text);
        Assert.Equal(CommandPalette.OpenKey, KeyAt(LogvuHints.Right, "^F1 Commands"));
        Assert.Equal(Key.Q.WithCtrl, KeyAt(LogvuHints.Right, "^Q Quit"));
    }

    [Fact]
    public void The_timeline_left_hints_do_not_show_the_quit_key_since_the_right_part_does()
    {
        Assert.DoesNotContain("^Q Quit", LogvuHints.Timeline.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("^Q Quit", LogvuHints.TimelineSelection.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_hint_has_its_targets_inside_its_text_and_not_overlapping()
    {
        Hint[] all = [LogvuHints.Timeline, LogvuHints.TimelineSelection, LogvuHints.Detail, LogvuHints.DetailSelection, LogvuHints.Right, SearchMessages.TimelineKeys, SearchMessages.DetailKeys];

        foreach (Hint hint in all)
        {
            int end = 0;
            foreach (HintTarget target in hint.Targets)
            {
                Assert.True(target.Start >= end, hint.Text);
                Assert.True(target.Length > 0 && target.Start + target.Length <= hint.Text.Length, hint.Text);
                end = target.Start + target.Length;
            }
        }
    }

    [Fact]
    public void Every_key_of_the_timeline_hints_and_its_search_keys_is_a_command_of_the_timeline_palette()
    {
        List<Key> keys = LogvuHints.TimelineCommands(selection: false, canPickSet: true, hosted: false).Select(command => command.Key).ToList();

        AssertTargetsAre(keys, LogvuHints.Timeline, SearchMessages.TimelineKeys);
    }

    [Fact]
    public void Every_key_of_the_timeline_selection_hints_is_a_command_of_the_timeline_palette()
    {
        List<Key> keys = LogvuHints.TimelineCommands(selection: true, canPickSet: true, hosted: false).Select(command => command.Key).ToList();

        AssertTargetsAre(keys, LogvuHints.TimelineSelection, SearchMessages.TimelineKeys);
    }

    [Fact]
    public void Every_key_of_the_detail_hints_and_its_search_keys_is_a_command_of_the_detail_palette()
    {
        // z toggles the fold as Enter does: one command, listed as Enter/z.
        List<Key> keys = [.. LogvuHints.DetailCommands(selection: false).Select(command => command.Key), (Key)'z'];

        AssertTargetsAre(keys, LogvuHints.Detail, SearchMessages.DetailKeys);
    }

    [Fact]
    public void Every_key_of_the_detail_selection_hints_is_a_command_of_the_detail_palette()
    {
        // z toggles the fold as Enter does: one command, listed as Enter/z.
        List<Key> keys = [.. LogvuHints.DetailCommands(selection: true).Select(command => command.Key), (Key)'z'];

        AssertTargetsAre(keys, LogvuHints.DetailSelection, SearchMessages.DetailKeys);
    }

    [Fact]
    public void The_selection_variants_name_the_copy_Copy_selection()
    {
        Assert.Contains(LogvuHints.TimelineCommands(selection: true, canPickSet: true, hosted: false), command => command.Name == "Copy selection" && command.Key == (Key)'c');
        Assert.DoesNotContain(LogvuHints.TimelineCommands(selection: true, canPickSet: true, hosted: false), command => command.Name == "Copy event");
        Assert.Contains(LogvuHints.TimelineCommands(selection: false, canPickSet: true, hosted: false), command => command.Name == "Copy event");
        Assert.Contains(LogvuHints.DetailCommands(selection: true), command => command.Name == "Copy selection" && command.Key == (Key)'c');
        Assert.Contains(LogvuHints.DetailCommands(selection: false), command => command.Name == "Copy line" && command.Key == (Key)'c');
    }

    [Fact]
    public void Open_with_Ctrl_O_is_a_timeline_command_only_when_the_window_can_pick_a_set()
    {
        Assert.Contains(LogvuHints.TimelineCommands(selection: false, canPickSet: true, hosted: false), command => command.Key == Key.O.WithCtrl);
        Assert.DoesNotContain(LogvuHints.TimelineCommands(selection: false, canPickSet: false, hosted: false), command => command.Key == Key.O.WithCtrl);
    }

    [Fact]
    public void Hosted_Ctrl_O_is_Browse_files_in_the_palette_and_Browse_in_the_hint()
    {
        PaletteCommand open = Assert.Single(LogvuHints.TimelineCommands(selection: false, canPickSet: false, hosted: true), command => command.Key == Key.O.WithCtrl);

        Assert.Equal("Browse files", open.Name);
        string hint = LogvuHints.TimelineFor(selection: false, hosted: true).Text;
        Assert.EndsWith("^O Browse", hint, StringComparison.Ordinal);
        Assert.DoesNotContain("Open", hint, StringComparison.Ordinal);
    }

    [Fact]
    public void The_commands_carry_the_keys_and_key_texts_the_hints_show()
    {
        PaletteCommand[] timeline = [.. LogvuHints.TimelineCommands(selection: false, canPickSet: true, hosted: false)];

        Assert.Contains(timeline, command => command.Name == "Raise minimum level" && command.Key == (Key)'+' && command.KeyText == "+");
        Assert.Contains(timeline, command => command.Name == "Clear filter" && command.Key == (Key)'F' && command.KeyText == "F");
        Assert.Contains(timeline, command => command.Name == "Find next newer" && command.Key == (Key)'N' && command.KeyText == "N");
        Assert.Contains(timeline, command => command.Name == "Edit config" && command.Key == Key.F4 && command.KeyText == "F4");
        Assert.Contains(timeline, command => command.Name == "Quit" && command.Key == Key.Q.WithCtrl && command.KeyText == "^Q");
        Assert.All(timeline, command => Assert.False(string.IsNullOrWhiteSpace(command.Name)));
        Assert.All(timeline, command => Assert.False(string.IsNullOrWhiteSpace(command.KeyText)));

        PaletteCommand[] detail = [.. LogvuHints.DetailCommands(selection: false)];
        Assert.Single(detail, command => command.Name == "Toggle fold" && command.Key == Key.Enter && command.KeyText == "Enter/z");
        Assert.Contains(detail, command => command.Name == "Toggle all folds" && command.Key == Key.D0.WithAlt && command.KeyText == "Alt+0");
        Assert.Contains(detail, command => command.Name == "Toggle raw text" && command.Key == (Key)'r');
        Assert.Contains(detail, command => command.Name == "Back" && command.Key == Key.Esc);
        Assert.Contains(detail, command => command.Name == "First line" && command.Key == Key.Home);
        Assert.All(detail, command => Assert.False(string.IsNullOrWhiteSpace(command.KeyText)));
    }

    /// <summary>Asserts that the key of every target of the hints is among the command keys.</summary>
    private static void AssertTargetsAre(IReadOnlyList<Key> commandKeys, params Hint[] hints)
    {
        foreach (Hint hint in hints)
        {
            foreach (HintTarget target in hint.Targets)
            {
                Assert.Contains(target.Key, commandKeys);
            }
        }
    }

    /// <summary>The key of the target that covers the first character of <paramref name="label"/> in the hint's text, or <c>null</c>.</summary>
    private static Key? KeyAt(Hint hint, string label)
    {
        int index = hint.Text.IndexOf(label, StringComparison.Ordinal);
        Assert.True(index >= 0, $"'{label}' is not in '{hint.Text}'");
        foreach (HintTarget target in hint.Targets)
        {
            if (index >= target.Start && index < target.Start + target.Length)
            {
                return target.Key;
            }
        }

        return null;
    }
}
