using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Scratchpad.Tui;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Scratchpad.Tests;

/// <summary>Shift+Enter on a right or bottom edge fits the block: the key, the palette entry and the hint that show it.</summary>
[Collection("Terminal GUI")]
public sealed class FitEdgeTests
{
    // A text block 30 columns wide with a short line, from the top left.
    private static readonly string Wide = PadRig.Text("[x=0,y=0,w=30]\n****\nabcd\n****");

    [Fact]
    public void Shift_Enter_on_a_right_edge_fits_the_block_and_undo_takes_it_back()
    {
        PadRig.Run(Wide, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            PadRect rect = rig.Editor.Layout.Blocks[0].Rect;
            Assert.True(rig.Editor.PlaceAt(new PadPoint(rect.Right, rect.Y + 1)));
            Assert.IsType<EdgeCursor>(rig.Cursor);
            Assert.Contains("Fit edge to content", rig.Window.Commands().Select(c => c.Name));

            rig.Press(Key.Enter.WithShift);
            Assert.Null(((TextBlock)rig.Pad.Blocks[0]).Width);
            Assert.Equal(new PadRect(0, 0, 6, 3), rig.Editor.Layout.Blocks[0].Rect);
            Assert.IsType<EdgeCursor>(rig.Cursor);

            rig.Press(Key.Z.WithCtrl);
            Assert.Equal(30, ((TextBlock)rig.Pad.Blocks[0]).Width);
            yield break;
        }
    }

    [Fact]
    public void Shift_Enter_on_a_left_edge_does_nothing()
    {
        PadRig.Run(Wide, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            PadRect rect = rig.Editor.Layout.Blocks[0].Rect;
            Assert.True(rig.Editor.PlaceAt(new PadPoint(rect.X, rect.Y + 1)));
            rig.Press(Key.Enter.WithShift);
            Assert.Equal(30, ((TextBlock)rig.Pad.Blocks[0]).Width);
            Assert.DoesNotContain(rig.Window.Commands(), c => c.Name == "Fit edge to content");
            Assert.Equal(Wide.Replace("\r\n", "\n", StringComparison.Ordinal), rig.Pad.Text);
            yield break;
        }
    }

    [Fact]
    public void The_palette_entry_is_fit_edge_to_content_with_shift_enter_on_a_right_edge_only()
    {
        PadRig.Run(Wide, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            PadRect rect = rig.Editor.Layout.Blocks[0].Rect;
            Assert.True(rig.Editor.PlaceAt(new PadPoint(rect.Right, rect.Y + 1)));
            PaletteCommand fit = Assert.Single(rig.Window.Commands(), c => c.Name == "Fit edge to content");
            Assert.Equal("⇧Enter", fit.KeyText);
            fit.Execute!();
            Assert.Null(((TextBlock)rig.Pad.Blocks[0]).Width);
            yield break;
        }
    }

    [Fact]
    public void The_edge_hint_offers_fit_on_a_right_or_bottom_edge_after_the_resize_hint()
    {
        var right = new EdgeCursor(1, new PadPoint(5, 1));
        Assert.Equal("Enter Onto block  ⇧←↑→↓ Resize  ⇧Enter Fit  F2 Caption  Alt+O Outline", ScratchpadHints.For(right, canFit: true).Text);
        Assert.Contains(ScratchpadHints.For(right, canFit: true).Targets, target => target.Key == Key.Enter.WithShift);

        Assert.Equal("Enter Onto block  ⇧←↑→↓ Resize  F2 Caption  Alt+O Outline", ScratchpadHints.For(right, canFit: false).Text);
        Assert.DoesNotContain(ScratchpadHints.For(right, canFit: false).Targets, target => target.Key == Key.Enter.WithShift);
    }
}
