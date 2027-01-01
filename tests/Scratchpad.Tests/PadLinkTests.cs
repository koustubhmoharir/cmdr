using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Scratchpad.Tests;

/// <summary>Following the links of a scratchpad: the keys, the Ctrl+click, the menus, the message line, fragments and the way back.</summary>
[Collection("Terminal GUI")]
public sealed class PadLinkTests
{
    private const string Plan = "https://example.com/plan";

    // The text with a link to Plan (its shown text is at 34 to 41), a list whose one item has two links, a text with a cross reference to
    // Parts, and the block captioned Parts.
    private static readonly string Pad = PadRig.Text(
        PadRig.Note(0, 0, "see link:https://example.com/plan[the plan] now", more: ",w=30"),
        PadRig.Bullets(0, 4, "* first link:https://a.example[a] and link:https://b.example[b]"),
        PadRig.Note(0, 8, "see <<Parts>> now"),
        PadRig.Note(20, 8, "x", caption: "Parts"));

    // Puts the caret in a block's text at an offset, as Enter and a move of the caret do.
    private static void PutCaret(PadRig rig, int block, int offset)
    {
        PadBlock owner = rig.Pad.Blocks[block];
        rig.Editor.GoTo(owner.Id);
        Assert.True(rig.Editor.Enter());
        rig.Editor.MoveTo(new TextCursor(owner.Id, TextPlace.Whole, offset, offset, null), new PadPoint(0, 0));
        rig.App.LayoutAndDraw();
    }

    // The canvas cell of the first cell that shows a link to the URL.
    private static PadPoint CellOf(PadRig rig, string url)
    {
        foreach (PadBlockView view in rig.Editor.Layout.Blocks)
        {
            for (int y = view.Rect.Y; y < view.Rect.Y + view.Rect.Height; y++)
            {
                for (int x = view.Rect.X; x < view.Rect.Right; x++)
                {
                    if (rig.Editor.LinkAt(new PadPoint(x, y)) == url)
                    {
                        return new PadPoint(x, y);
                    }
                }
            }
        }

        throw new InvalidOperationException($"no cell shows {url}");
    }

    [Fact]
    public void Ctrl_Enter_on_a_link_copies_its_URL_and_the_message_line_shows_it_while_the_caret_is_on_it()
    {
        PadRig.Run(Pad, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            var written = new List<string>();
            rig.Window.WriteRaw = written.Add;
            PutCaret(rig, 0, 3);
            Assert.DoesNotContain("→", rig.MessageLine);

            PutCaret(rig, 0, 34);
            Assert.Contains("→ " + Plan, rig.MessageLine);

            rig.Press(Key.Enter.WithCtrl);
            Assert.Contains("Copied link: " + Plan, rig.MessageLine);
            Assert.Single(written);
            yield break;
        }
    }

    [Fact]
    public void Ctrl_J_follows_a_link_as_Ctrl_Enter_does()
    {
        PadRig.Run(Pad, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Window.WriteRaw = _ => { };
            PutCaret(rig, 0, 34);
            rig.Press(Key.J.WithCtrl);
            Assert.Contains("Copied link: " + Plan, rig.MessageLine);
            yield break;
        }
    }

    [Fact]
    public void Ctrl_Enter_on_a_file_link_asks_the_host_for_the_file_in_the_folder_of_the_pad()
    {
        PadRig.Run(PadRig.Text(PadRig.Note(0, 0, "see link:other.adoc#plan[other] now", more: ",w=30")), Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            PutCaret(rig, 0, 25);
            rig.Press(Key.Enter.WithCtrl);
            (string path, string? fragment) = Assert.Single(rig.Host.Navigations);
            Assert.Equal(Path.Combine(Path.GetDirectoryName(rig.Path)!, "other.adoc"), path);
            Assert.Equal("plan", fragment);
            yield break;
        }
    }

    [Fact]
    public void A_cross_reference_goes_through_the_host_to_this_pad_and_to_its_caption()
    {
        PadRig.Run(Pad, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            PutCaret(rig, 2, 6);
            rig.Press(Key.Enter.WithCtrl);
            (string path, string? fragment) = Assert.Single(rig.Host.Navigations);
            Assert.Equal(rig.Path, path);
            Assert.Equal("Parts", fragment);

            var navigation = (IEditorNavigation)rig.Session;
            navigation.GoToFragment("Parts");
            Assert.True(rig.Cursor is OnBlockCursor { Block: var block } && block == rig.Pad.Blocks[3].Id);

            navigation.GoToFragment("missing");
            Assert.Contains("No heading #missing", rig.MessageLine);
            yield break;
        }
    }

    [Fact]
    public void An_item_with_two_links_offers_them_in_a_menu_and_the_chosen_one_is_followed()
    {
        PadRig.Run(Pad, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            var written = new List<string>();
            rig.Window.WriteRaw = written.Add;
            rig.Editor.GoTo(rig.Pad.Blocks[1].Id);
            Assert.True(rig.Editor.Enter());

            rig.Menu(Key.Enter.WithCtrl, Key.CursorDown, Key.Enter);
            Assert.Contains("Copied link: https://b.example", rig.MessageLine);
            yield break;
        }
    }

    [Fact]
    public void Ctrl_click_on_a_link_follows_it_and_the_click_places_the_cursor_as_a_plain_click_does()
    {
        PadRig.Run(Pad, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            var written = new List<string>();
            rig.Window.WriteRaw = written.Add;
            PadPoint cell = CellOf(rig, Plan);

            rig.Mouse(MouseFlags.LeftButtonPressed, cell.X, cell.Y);
            rig.Mouse(MouseFlags.LeftButtonReleased, cell.X, cell.Y);
            rig.Mouse(MouseFlags.LeftButtonClicked | MouseFlags.Ctrl, cell.X, cell.Y);

            Assert.Contains("Copied link: " + Plan, rig.MessageLine);
            Assert.Equal(rig.Pad.Blocks[0].Id, Assert.IsType<TextCursor>(rig.Cursor).Block);
            yield break;
        }
    }

    [Fact]
    public void A_Ctrl_click_follows_the_link_of_the_press_where_going_into_the_text_lays_it_out_anew()
    {
        // The blank lines have a row each only while the caret is in the text, which moves the link down.
        PadRig.Run(PadRig.Text(PadRig.Note(0, 0, "one\n\n\n\nlink:https://example.com/plan[the plan]", more: ",w=30")), Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Window.WriteRaw = _ => { };
            PadPoint cell = CellOf(rig, Plan);
            rig.Mouse(MouseFlags.LeftButtonPressed | MouseFlags.Ctrl, cell.X, cell.Y);
            rig.Mouse(MouseFlags.LeftButtonReleased | MouseFlags.Ctrl, cell.X, cell.Y);
            Assert.IsType<TextCursor>(rig.Cursor);
            Assert.Null(rig.Editor.LinkAt(cell));
            rig.Mouse(MouseFlags.LeftButtonClicked | MouseFlags.Ctrl, cell.X, cell.Y);
            Assert.Contains("Copied link: " + Plan, rig.MessageLine);
            yield break;
        }
    }

    [Fact]
    public void Follow_link_is_in_the_palette_and_the_menu_only_where_there_is_a_link()
    {
        PadRig.Run(Pad, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Editor.GoTo(rig.Pad.Blocks[0].Id);
            Assert.DoesNotContain(rig.Window.Commands(), command => command.Name == "Follow link");
            Assert.DoesNotContain(rig.Window.MenuGroups().SelectMany(group => group), command => command.Name == "Follow link");

            PutCaret(rig, 0, 34);
            Assert.Contains(rig.Window.Commands(), command => command.Name == "Follow link" && command.KeyText == "^Enter");
            Assert.Contains(rig.Window.MenuGroups().SelectMany(group => group), command => command.Name == "Follow link");
            yield break;
        }
    }

    [Fact]
    public void Going_back_to_the_pad_restores_its_cursor_and_view()
    {
        PadRig.Run(Pad, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            PutCaret(rig, 0, 34);
            PadCursor before = rig.Cursor;
            Action back = rig.Window.CapturePosition();

            PutCaret(rig, 2, 6);
            Assert.NotEqual(before, rig.Cursor);
            back();
            Assert.Equal(before, rig.Cursor);
            yield break;
        }
    }
}
