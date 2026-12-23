using Scratchpad.Core.Canvas;
using Shared.Tui;

namespace Scratchpad.Tests;

[Collection("Terminal GUI")]
public sealed class ViewStateTests
{
    [Fact]
    public void Cursor_and_origin_round_trip_and_invalid_state_is_ignored()
    {
        PadRig.Run(PadRig.Text(PadRig.Note(0, 0, "hello")), Steps);
        static IEnumerable<bool> Steps(PadRig rig)
        {
            var state = (IEditorViewState)rig.Session;
            int block = rig.Pad.Blocks[0].Id;
            rig.Editor.MoveTo(new TextCursor(block, TextPlace.Whole, 3, 3, null), new PadPoint(1, 1));
            rig.Window.Canvas.Origin = new PadPoint(-3, -2);
            string saved = state.CaptureViewState();
            Assert.DoesNotContain("hello", saved);
            rig.Editor.MoveTo(new CanvasCursor(new PadPoint(30, 30)), new PadPoint(30, 30));
            state.RestoreViewState(saved);
            Assert.Equal(new TextCursor(block, TextPlace.Whole, 3, 3, null), rig.Cursor);
            Assert.Equal(new PadPoint(-3, -2), rig.Window.Canvas.Origin);
            state.RestoreViewState("{broken");
            Assert.Equal(new TextCursor(block, TextPlace.Whole, 3, 3, null), rig.Cursor);
            yield break;
        }
    }

    [Fact]
    public void Missing_block_falls_back_to_saved_cell()
    {
        PadRig.Run(PadRig.Text(), Steps);
        static IEnumerable<bool> Steps(PadRig rig)
        {
            var state = (IEditorViewState)rig.Session;
            state.RestoreViewState("{\"Version\":1,\"Kind\":\"block\",\"Cursor\":{\"Block\":999,\"Cell\":{\"X\":1,\"Y\":1}},\"Cell\":{\"X\":5,\"Y\":6},\"Origin\":{\"X\":0,\"Y\":0}}");
            Assert.Equal(new CanvasCursor(new PadPoint(5, 6)), rig.Cursor);
            yield break;
        }
    }
}
