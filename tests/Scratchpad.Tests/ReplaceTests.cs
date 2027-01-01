using Mdedit.Tui;
using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Scratchpad.Tui;
using Shared.Tui;
using Shared.Tui.TestSupport;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Scratchpad.Tests;

/// <summary>
/// Replace (Ctrl+R) in a scratchpad, as drawn and answered: the questions in the tab, the replacement, the messages, the cases with no
/// query or no match, the bar's field, the bar closed after a search, the palette, and a pad that changed while the questions were open.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ReplaceTests
{
    // Three blocks, two with "web" in them.
    private static readonly string Two = PadRig.Text(
        PadRig.Note(0, 0, "one web here"),
        PadRig.Note(0, 5, "two plain"),
        PadRig.Note(0, 10, "three web"));

    private static void Find(PadRig rig, string query)
    {
        rig.Press(Key.F.WithCtrl);
        rig.Type(query);
        rig.Press(Key.Enter);
    }

    private static string Block(PadRig rig, int index) => ((TextBlock)rig.Pad.Blocks[index]).Content;

    /// <summary>Waits for the question that asks for the replacement: a dialog with a field, after the choice has closed.</summary>
    private static IEnumerable<bool> Asked(PadRig rig) =>
        UiScenario.Until(() => rig.Scope.HasOpenDialog && rig.TopDialog.SubViews.OfType<TextField>().Any(), "The replacement question");

    [Fact]
    public void Ctrl_R_with_no_query_opens_the_bar_and_says_so()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.R.WithCtrl);

            Assert.True(rig.Window.Search.IsOpen);
            Assert.True(rig.Window.Search.Bar.HasFieldFocus);
            Assert.Contains("Enter a search term first", rig.Line(0), StringComparison.Ordinal);
            Assert.False(rig.Scope.HasOpenDialog);
            yield return true;
        }
    }

    [Fact]
    public void Ctrl_R_with_no_match_says_so_and_asks_nothing()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Find(rig, "zzz");
            rig.Press(Key.Esc);

            rig.Press(Key.R.WithCtrl);

            Assert.False(rig.Scope.HasOpenDialog);
            Assert.Contains(DocumentSearch.NoMatches, rig.Line(0), StringComparison.Ordinal);
            yield return true;
        }
    }

    [Fact]
    public void Replace_next_asks_then_replaces_the_next_match_and_searches_again()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Find(rig, "web");
            rig.Press(Key.Esc);

            rig.Press(Key.R.WithCtrl);
            foreach (bool tick in rig.Dialog()) yield return tick;
            Assert.Equal(2, rig.Window.Search.Matches.Length);
            Assert.Equal(["Replace next", "Replace all", "Cancel"], rig.Buttons);
            rig.Answer("Replace next");

            foreach (bool tick in Asked(rig)) yield return tick;
            rig.Enter("net");

            foreach (bool tick in rig.NoDialog()) yield return tick;
            Assert.Equal("one net here", Block(rig, 0));
            Assert.Equal("three web", Block(rig, 2));
            Assert.Equal("Replaced 1 match", rig.MessageLine.Trim());
            Assert.Equal(1, rig.Window.Search.Matches.Length);
            yield return true;
        }
    }

    [Fact]
    public void Replace_all_that_leaves_a_refused_match_says_how_many_were_replaced_and_why()
    {
        // The reference in the first block is a generated text: its part "Wid" is refused, the three plain ones are replaced.
        string pad = ":termex-scratchpad: 1\n:hardbreaks-option:\n:product: Widget\n\n" + PadRig.Note(0, 0, "{product}") + "\n\n" +
            PadRig.Note(0, 5, "Widget one") + "\n\n" + PadRig.Note(0, 10, "Widget two") + "\n\n" + PadRig.Note(0, 15, "Widget three");
        PadRig.Run(pad, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Find(rig, "Wid");
            foreach (bool tick in UiScenario.Until(() => rig.Window.Search.Matches.Length == 4, "Four matches")) yield return tick;

            rig.Press(Key.R.WithCtrl);
            rig.Answer("Replace all");
            foreach (bool tick in Asked(rig)) yield return tick;
            rig.Enter("x");

            foreach (bool tick in rig.NoDialog()) yield return tick;
            Assert.Equal("{product}", Block(rig, 0));
            Assert.Equal("xget one", Block(rig, 1));
            // The line is cut short with an ellipsis when the message is long; the count and the start of the reason are what shows.
            Assert.StartsWith("Replaced 3 of 4 matches: Part of a generated", rig.MessageLine.Trim(), StringComparison.Ordinal);
            yield return true;
        }
    }

    [Fact]
    public void Replace_all_replaces_every_match_and_says_how_many_in_one_undo_step()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Find(rig, "web");
            rig.Press(Key.Esc);
            string before = rig.Pad.Text;

            rig.Press(Key.R.WithCtrl);
            foreach (bool tick in rig.Dialog()) yield return tick;
            rig.Answer("Replace all");
            foreach (bool tick in Asked(rig)) yield return tick;
            rig.Enter("net");

            foreach (bool tick in rig.NoDialog()) yield return tick;
            Assert.Equal("one net here", Block(rig, 0));
            Assert.Equal("three net", Block(rig, 2));
            Assert.Equal("Replaced 2 matches", rig.MessageLine.Trim());

            rig.Press(Key.Z.WithCtrl);
            Assert.Equal(before, rig.Pad.Text);
            yield return true;
        }
    }

    [Fact]
    public void Cancel_and_Esc_in_the_replacement_question_change_nothing()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Find(rig, "web");
            rig.Press(Key.Esc);
            string before = rig.Pad.Text;

            rig.Press(Key.R.WithCtrl);
            foreach (bool tick in rig.Dialog()) yield return tick;
            rig.Answer("Cancel");
            foreach (bool tick in rig.NoDialog()) yield return tick;
            Assert.Equal(before, rig.Pad.Text);

            rig.Press(Key.R.WithCtrl);
            foreach (bool tick in rig.Dialog()) yield return tick;
            rig.Answer("Replace all");
            foreach (bool tick in Asked(rig)) yield return tick;
            rig.Press(Key.Esc);
            foreach (bool tick in rig.NoDialog()) yield return tick;
            Assert.Equal(before, rig.Pad.Text);
            Assert.False(rig.Window.Editor.CanUndo);
            yield return true;
        }
    }

    [Fact]
    public void Ctrl_R_from_the_bar_field_opens_the_questions()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.F.WithCtrl);
            rig.Type("web");
            Assert.True(rig.Window.Search.Bar.HasFieldFocus);

            rig.Press(Key.R.WithCtrl);

            foreach (bool tick in rig.Dialog()) yield return tick;
            Assert.Equal(["Replace next", "Replace all", "Cancel"], rig.Buttons);
            rig.Answer("Cancel");
            foreach (bool tick in rig.NoDialog()) yield return tick;
            yield return true;
        }
    }

    [Fact]
    public void Ctrl_R_after_a_search_with_the_bar_closed_reopens_it_with_the_query()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Find(rig, "web");
            rig.Press(Key.Esc);
            Assert.False(rig.Window.Search.IsOpen);

            rig.Press(Key.R.WithCtrl);

            Assert.True(rig.Window.Search.IsOpen);
            Assert.Equal("web", rig.Window.Search.Bar.Query.Text);
            foreach (bool tick in rig.Dialog()) yield return tick;
            rig.Answer("Cancel");
            foreach (bool tick in rig.NoDialog()) yield return tick;
            yield return true;
        }
    }

    [Fact]
    public void The_palette_has_Replace_with_Ctrl_R_after_Find_previous()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Find(rig, "web");
            rig.Press(Key.Esc);

            PaletteCommand replace = Assert.Single(rig.Window.Commands(), command => command.Name == "Replace");
            Assert.Equal("^R", replace.KeyText);
            var names = rig.Window.Commands().Select(command => command.Name).ToList();
            Assert.Equal(names.IndexOf("Find previous") + 1, names.IndexOf("Replace"));

            rig.Menu(CommandPalette.OpenKey, "Replace".Select(c => new Key(c)).Append(Key.Enter).ToArray());
            foreach (bool tick in rig.Dialog()) yield return tick;
            rig.Answer("Cancel");
            foreach (bool tick in rig.NoDialog()) yield return tick;
            yield return true;
        }
    }

    [Fact]
    public void A_pad_that_changed_while_the_questions_were_open_is_not_written()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Find(rig, "web");
            rig.Press(Key.Esc);
            rig.Press(Key.R.WithCtrl);
            foreach (bool tick in rig.Dialog()) yield return tick;

            // The pad changes under the open question: the dialogs are the only keys that reach the tab, so the editor changes it.
            rig.Editor.Type("!");
            string changed = rig.Pad.Text;
            rig.Answer("Replace all");
            foreach (bool tick in Asked(rig)) yield return tick;
            rig.Enter("net");

            foreach (bool tick in rig.NoDialog()) yield return tick;
            Assert.Equal(changed, rig.Pad.Text);
            Assert.Equal(MainWindow.ChangedUnderDialog, rig.MessageLine.Trim());
            yield return true;
        }
    }
}
