using System.Diagnostics;
using System.Text;
using Scratchpad.Core.Canvas;
using Xunit.Abstractions;

namespace Scratchpad.Core.Tests.Canvas;

public class SpeedTests(ITestOutputHelper output)
{
    /// <summary>1,000 blocks in 500 KB: text, lists and grids in turn.</summary>
    private static Pad Large()
    {
        var text = new StringBuilder(":termex-scratchpad: 1\n:hardbreaks-option:\n");
        for (int block = 0; block < 1000; block++)
        {
            text.Append($"\n.Block {block}\n[x={block % 40 * 45},y={block / 40 * 20},w=40]\n");
            switch (block % 3)
            {
                case 0:
                    text.Append("****\n");
                    for (int line = 0; line < 10; line++)
                    {
                        text.Append($"Line {line} of block {block} with *bold*, _emphasis_ and `code` in it, and some more.\n");
                    }

                    text.Append("****\n");
                    break;
                case 1:
                    for (int item = 0; item < 10; item++)
                    {
                        text.Append($"{(item % 3 == 0 ? "*" : "**")} item {item} of block {block}, *bold* text\n");
                    }

                    break;
                default:
                    text.Append("|===\n");
                    for (int row = 0; row < 10; row++)
                    {
                        text.Append($"|name {block} {row} |*value* {row} |{block * row}\n");
                    }

                    text.Append("|===\n");
                    break;
            }
        }

        return PadAssert.Read(text.ToString());
    }

    /// <summary>What a view does after a key: the layout, and the rows of the blocks on a screen of 200 by 50.</summary>
    private static void Draw(PadEditor editor)
    {
        PadLayout layout = editor.Layout;
        var screen = new PadRect(layout.CursorCell.X - 100, layout.CursorCell.Y - 25, 200, 50);
        foreach (PadBlockView block in layout.Blocks)
        {
            PadRect rect = block.Rect;
            if (rect.X <= screen.Right && rect.Right >= screen.X && rect.Y <= screen.Bottom && rect.Bottom >= screen.Y)
            {
                for (int y = Math.Max(rect.Y, screen.Y); y <= Math.Min(rect.Bottom, screen.Bottom); y++)
                {
                    block.Row(y - rect.Y);
                }
            }
        }
    }

    [Fact]
    public void A_key_press_in_a_large_pad_is_fast()
    {
        Pad pad = Large();
        int bytes = Encoding.UTF8.GetByteCount(pad.Text);
        var watch = Stopwatch.StartNew();
        var editor = new PadEditor(pad);
        Draw(editor);
        var report = new StringBuilder($"{pad.Blocks.Length} blocks, {bytes} bytes, first layout {watch.ElapsedMilliseconds} ms\n");
        double worst = 0;

        void Measure(string name, Action<int> press)
        {
            var times = new List<double>();
            for (int step = 0; step < 60; step++)
            {
                long start = Stopwatch.GetTimestamp();
                press(step);
                Draw(editor);
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }

            times.Sort();
            worst = Math.Max(worst, times[times.Count / 2]);
            report.Append($"{name}: median {times[30]:F2} ms, 95% {times[57]:F2} ms, most {times[^1]:F2} ms\n");
        }

        editor.GoTo(pad.Blocks[501].Id);
        Measure("arrow", step => editor.Move(step % 8 < 4 ? PadDirection.Right : PadDirection.Left));
        editor.GoTo(pad.Blocks[501].Id);
        Measure("jump", step => editor.Jump(step % 20 < 10 ? PadDirection.Right : PadDirection.Down));
        editor.GoTo(pad.Blocks[501].Id);
        Measure("move block", step => editor.Move(step % 2 == 0 ? PadDirection.Right : PadDirection.Left, extend: true));
        foreach ((int block, string kind) in new[] { (501, "text"), (502, "list"), (503, "grid") })
        {
            editor.GoTo(editor.Pad.Blocks[block - (501 % 3)].Id);
            editor.GoTo(editor.Pad.Blocks[block].Id);
            editor.Enter();
            editor.Enter();
            Measure($"type ({editor.Pad.Blocks[block].GetType().Name})", _ => editor.Type("x"));
        }

        Measure("undo and redo", step => _ = step % 2 == 0 ? editor.Undo() : editor.Redo());

        output.WriteLine(report.ToString());
        if (Environment.GetEnvironmentVariable("PAD_SPEED_REPORT") is { } file)
        {
            File.WriteAllText(file, report.ToString());
        }

#if !DEBUG
        Assert.True(worst < 10, report.ToString());
#endif
    }
}
