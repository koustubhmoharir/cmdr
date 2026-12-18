using Terminal.Gui.Input;

namespace Shared.Tui.Tests;

/// <summary>
/// The search keys shown in the hints row while a find field has the focus: the toggles first, so that they show at 80 columns, and the Esc
/// label that says what Esc does. Each label is a click target for its key, and "History" is plain text.
/// </summary>
public sealed class SearchHintTests
{
    [Fact]
    public void With_text_the_hint_names_Esc_Clear_and_the_toggles_come_first()
    {
        Assert.Equal(
            "Alt+C Case  Alt+W Word  Alt+R Regex  F3 Next  ⇧F3 Prev  Enter Pane  Esc Clear  ↑↓ History",
            SearchHint.Build(hasText: true).Text);
    }

    [Fact]
    public void Without_text_the_hint_names_Esc_Close()
    {
        Assert.Equal(
            "Alt+C Case  Alt+W Word  Alt+R Regex  F3 Next  ⇧F3 Prev  Enter Pane  Esc Close  ↑↓ History",
            SearchHint.Build(hasText: false).Text);
    }

    [Fact]
    public void Each_key_label_is_a_target_for_its_key_and_History_is_not()
    {
        Hint hint = SearchHint.Build(hasText: true);
        var labels = hint.Targets.Select(target => (Label: hint.Text.Substring(target.Start, target.Length), target.Key)).ToList();

        Assert.Equal(
            new (string Label, Key Key)[]
            {
                ("Alt+C Case", Key.C.WithAlt),
                ("Alt+W Word", Key.W.WithAlt),
                ("Alt+R Regex", Key.R.WithAlt),
                ("F3 Next", Key.F3),
                ("⇧F3 Prev", Key.F3.WithShift),
                ("Enter Pane", Key.Enter),
                ("Esc Clear", Key.Esc),
                ("↑", Key.CursorUp),
                ("↓", Key.CursorDown),
            },
            labels);
    }
}
