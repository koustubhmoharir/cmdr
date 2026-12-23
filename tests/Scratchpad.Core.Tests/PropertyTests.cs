using System.Diagnostics;
using System.Text;
using Xunit.Abstractions;

namespace Scratchpad.Core.Tests;

public class PropertyTests(ITestOutputHelper output)
{
    private static readonly string[] Newlines = ["\n", "\r\n", "\r"];

    [Fact]
    public void What_is_written_reads_back_as_the_same_model()
    {
        for (int seed = 0; seed < 6000; seed++)
        {
            Pad pad = new RandomPads(seed).Pad(Newlines[seed % 3]);
            PadReadResult read = PadReader.Read(pad.Text);
            Assert.True(read.Success, $"seed {seed}, line {read.Error?.Line}: {read.Error?.Message}\n{pad.Text}");
            Assert.Equal(pad.Blocks.Select(PadAssert.Describe), read.Pad.Blocks.Select(PadAssert.Describe));
            Assert.Equal(pad.Blocks.Select(block => block.Source), read.Pad.Blocks.Select(block => block.Source));
        }
    }

    [Fact]
    public void What_a_new_block_holds_is_what_was_given()
    {
        for (int seed = 0; seed < 3000; seed++)
        {
            var random = new RandomPads(seed);
            PadBlock block = random.Block();
            PadBlock expected = block is { Caption.Length: 0 } ? block with { Caption = null } : block;
            Assert.Equal(PadAssert.Describe(expected with { Id = 1 }), PadAssert.Describe(Pad.Empty("\n").Add(block).Blocks[0]));
        }
    }

    [Fact]
    public void An_edit_leaves_the_other_blocks_as_they_are()
    {
        for (int seed = 0; seed < 4000; seed++)
        {
            var random = new RandomPads(seed);
            Pad pad = random.Pad(Newlines[seed % 3]);
            int index = random.Next(pad.Blocks.Length);
            PadBlock old = pad.Blocks[index];
            PadBlock next = random.Block();
            while (next.GetType() != old.GetType())
            {
                next = random.Block();
            }

            PadBlock changed = random.Next(4) switch
            {
                0 => old with { X = next.X, Y = next.Y, Width = next.Width, Height = next.Height },
                1 => old with { Caption = next.Caption },
                _ => next with { Id = old.Id },
            };

            Pad edited = pad.With(changed);
            PadReadResult read = PadReader.Read(edited.Text);
            Assert.True(read.Success, $"seed {seed}, line {read.Error?.Line}: {read.Error?.Message}\n{pad.Text}\n---\n{edited.Text}");
            Assert.Equal(edited.Blocks.Select(block => block.Source), read.Pad.Blocks.Select(block => block.Source));
            PadBlock expected = changed is { Caption.Length: 0 } ? changed with { Caption = null } : changed;
            Assert.Equal(PadAssert.Describe(expected), PadAssert.Describe(edited.Blocks[index]));
            Assert.Equal(pad.Header, edited.Header);
            for (int other = 0; other < pad.Blocks.Length; other++)
            {
                if (other != index)
                {
                    Assert.Same(pad.Blocks[other], edited.Blocks[other]);
                }
            }

            Pad removed = edited.Remove(old.Id);
            Assert.True(PadReader.Read(removed.Text).Success, $"seed {seed}\n{removed.Text}");
        }
    }

    [Fact]
    public void Reading_any_text_does_not_throw()
    {
        for (int seed = 0; seed < 20_000; seed++)
        {
            var random = new RandomPads(seed);
            var text = new StringBuilder(seed % 2 == 0 ? random.Pad(Newlines[seed % 3]).Text : ":termex-scratchpad: 1\n\n");
            for (int change = 1 + random.Next(6); change > 0; change--)
            {
                int at = random.Next(text.Length + 1);
                switch (random.Next(5))
                {
                    case 0:
                        text.Remove(at, Math.Min(text.Length - at, 1 + random.Next(8)));
                        break;
                    case 1:
                        text.Insert(at, (char)random.Next(65536));
                        break;
                    case 2:
                        text.Insert(at, "\n[x=0,y=0]\n" + (random.Next(2) == 0 ? "|===\n" : "* "));
                        break;
                    case 3:
                        text.Insert(at, "\n" + random.Line() + "\n");
                        break;
                    default:
                        text.Insert(at, random.Line());
                        break;
                }
            }

            string written = text.ToString();
            PadReadResult read = PadReader.Read(written);
            if (read.Success)
            {
                Assert.Equal(written, read.Pad.Text);

                // A scratchpad that a person wrote can be edited as well.
                foreach (PadBlock block in read.Pad.Blocks)
                {
                    Pad moved = read.Pad.With(block with { X = 5, Width = 7 });
                    Assert.True(PadReader.Read(moved.Text).Success, $"seed {seed}\n{written}");
                    PadBlock rewritten = block switch
                    {
                        TextBlock content => content with { Content = content.Content + "z" },
                        ListBlock list => list with { Items = list.Items.Add(new ListItem(0, "z")) },
                        GridBlock grid => grid with { Rows = grid.Rows.Add([.. grid.ColumnWidths.Select(_ => "z")]) },
                        _ => block,
                    };
                    Pad changed = read.Pad.With(rewritten);
                    PadReadResult again = PadReader.Read(changed.Text);
                    Assert.True(again.Success, $"seed {seed}: {again.Error?.Message}\n{written}\n---\n{changed.Text}");
                    Assert.Equal(changed.Blocks.Select(PadAssert.Describe), again.Pad.Blocks.Select(PadAssert.Describe));
                }
            }
            else
            {
                Assert.True(read.Error.Line >= 1, written);
            }
        }
    }

    [Theory]
    [InlineData("", "a", "")]
    [InlineData("", "\n", "")]
    [InlineData("", ":a: \\\n", "")]
    [InlineData("\n[x=0,y=0]\n****\n", "\n", "****")]
    [InlineData("\n[x=0,y=0]\n* ", "{empty}", "")]
    [InlineData("\n[x=0,y=0]\n* a\n", "{empty}", "x")]
    [InlineData("\n[x=0,y=0]\n* a\n", "a\n", "")]
    [InlineData("\n[x=0,y=0]\n* a\n", "\n", "x")]
    [InlineData("\n[x=0,y=0]\n* a\n", "* b\n\n", "")]
    [InlineData("\n[x=0,y=0]\n* a\n", "a:: ", "")]
    [InlineData("\n[x=0,y=0]\n|===\n", "|", "\n|===")]
    [InlineData("\n[x=0,y=0]\n|===\n|", "a\n", "|===")]
    [InlineData("\n[x=0,y=0]\n|===\n", "|a\n", "|===")]
    [InlineData("\n[x=0,y=0]\n|===\n|", "\\|", "\n|===")]
    [InlineData("\n[x=0,y=0]\n|===\n|", " a", "|\n|===")]
    [InlineData("\n[x=0,y=0,cols=\"", "~,", "\"]\n|===\n|===")]
    [InlineData("\n[x=0,y=0,", "a=\"\\\",", "]\n****\n****")]
    [InlineData("\n[x=0,y=0,", "a='x,", "]\n****\n****")]
    [InlineData("\n[x=0,y=0,", ",", "]\n****\n****")]
    [InlineData("\n.", "::", "\n[x=0,y=0]\n****\n****")]
    [InlineData("\n[x=0,y=0]\n", "[x=0,y=0]\n", "")]
    [InlineData("\n", "[x=0,y=0]\n****\n****\n", "")]
    public void A_megabyte_of_hostile_input_is_read_in_linear_time(string before, string repeated, string after)
    {
        const string header = ":termex-scratchpad: 1\n";
        int count = (PadLimits.MaxBytes - header.Length - before.Length - after.Length) / repeated.Length;
        var text = new StringBuilder(header).Append(before);
        text.Insert(text.Length, repeated, count).Append(after);
        string written = text.ToString();

        var clock = Stopwatch.StartNew();
        PadReadResult read = PadReader.Read(written);
        TimeSpan reading = clock.Elapsed;
        if (read.Success && !read.Pad.Blocks.IsEmpty)
        {
            read.Pad.With(read.Pad.Blocks[0] with { X = 1, Width = 5 });
        }

        output.WriteLine($"{repeated.ReplaceLineEndings("\\n")}: read {reading.TotalMilliseconds:0} ms, with an edit {clock.Elapsed.TotalMilliseconds:0} ms, {read.Error?.Message ?? read.Pad!.Blocks.Length + " blocks"}");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"{clock.Elapsed}");
    }
}
