using Shared.Tui;
using Shared.Tui.Files;

namespace Shared.Tui.Tests;

/// <summary>The styled wrap: its plain text is the plain wrap, and each span keeps its style across breaks.</summary>
public sealed class StyledTextTests
{
    /// <summary>Texts split into spans, one span per part; the part's index is its style, so a span shows where it came from.</summary>
    public static TheoryData<string[]> Parts => new()
    {
        new[] { "hello ", "world foo" },
        new[] { "hello", " ", "world foo" },
        new[] { "ab", " cd" },
        new[] { "ab   ", "cd" },
        new[] { "abc def", "g" },
        new[] { "ab ", "abcdefgh" },
        new[] { "The quick brown fox", " jumps over", " the lazy dog" },
        new[] { "abcdefghij" },
        new[] { "   lead", " space" },
        new[] { "日本", "語テ", "キスト" },
        new[] { "日本 ", "語", " テキスト" },
        new[] { "日", "本" },
        new[] { "a😀 b", "c" },
        new[] { "", "abc", "" },
        new[] { string.Empty },
        Array.Empty<string>(),
    };

    [Theory]
    [MemberData(nameof(Parts))]
    public void Plain_text_of_the_styled_wrap_is_the_plain_wrap_at_every_width(string[] parts)
    {
        var spans = parts.Select((part, index) => (Text: part, Style: index)).ToList();
        string plain = string.Concat(parts);

        for (int width = -1; width <= 12; width++)
        {
            IReadOnlyList<IReadOnlyList<(string Text, int Style)>> styled = TextWidth.WrapSpans(spans, width);

            Assert.Equal(
                TextWidth.Wrap(plain, width),
                styled.Select(line => string.Concat(line.Select(span => span.Text))).ToList());
        }
    }

    [Theory]
    [MemberData(nameof(Parts))]
    public void Every_span_is_a_piece_of_the_part_it_came_from(string[] parts)
    {
        var spans = parts.Select((part, index) => (Text: part, Style: index)).ToList();

        for (int width = 1; width <= 12; width++)
        {
            foreach (IReadOnlyList<(string Text, int Style)> line in TextWidth.WrapSpans(spans, width))
            {
                Assert.All(line, span =>
                {
                    Assert.NotEmpty(span.Text);
                    Assert.Contains(span.Text, parts[span.Style]);
                });
            }
        }
    }

    [Fact]
    public void A_break_between_spans_keeps_each_span_with_its_own_style()
    {
        var spans = new[] { ("ab", 0), (" cd", 1) };

        Assert.Equal(
            new[]
            {
                new[] { ("ab", 0) },
                new[] { ("cd", 1) },
            },
            TextWidth.WrapSpans(spans, 2).Select(line => line.ToArray()).ToArray());
    }

    [Fact]
    public void A_span_split_over_lines_continues_with_its_style_on_the_next_line()
    {
        var spans = new[] { ("hello wor", 0), ("ld", 1) };

        Assert.Equal(
            new[]
            {
                new[] { ("hello", 0) },
                new[] { ("wor", 0), ("ld", 1) },
            },
            TextWidth.WrapSpans(spans, 5).Select(line => line.ToArray()).ToArray());
    }

    [Fact]
    public void Adjacent_pieces_with_the_same_style_form_one_span()
    {
        var spans = new[] { ("ab", "x"), ("cd", "x") };

        Assert.Equal(
            new[] { new[] { ("abcd", "x") } },
            TextWidth.WrapSpans(spans, 10).Select(line => line.ToArray()).ToArray());
    }

    [Fact]
    public void Empty_spans_give_one_empty_line_and_a_width_that_is_not_positive_gives_none()
    {
        var empty = Array.Empty<(string Text, int Style)>();

        Assert.Single(TextWidth.WrapSpans(empty, 4));
        Assert.Empty(TextWidth.WrapSpans(empty, 0));
        Assert.Empty(TextWidth.WrapSpans(new[] { ("abc", 0) }, 0));
    }
}

/// <summary>The styled text model: its spans must be ordered and inside the text, the builder keeps the spans where they were added, and a path is split at its last separator.</summary>
public sealed class StyledTextModelTests
{
    [Fact]
    public void A_text_without_spans_is_all_normal()
    {
        StyledText plain = StyledText.Plain("abc");

        Assert.Equal("abc", plain.Text);
        Assert.Empty(plain.Spans);
        Assert.Null(plain.SpanAt(1));
    }

    [Fact]
    public void Spans_that_are_out_of_order_overlap_or_outside_the_text_are_refused()
    {
        var tone = TextTone.Name;

        Assert.Throws<ArgumentException>(() => new StyledText("abcdef", [new ToneSpan(4, 3, tone)]));
        Assert.Throws<ArgumentException>(() => new StyledText("abcdef", [new ToneSpan(0, 0, tone)]));
        Assert.Throws<ArgumentException>(() => new StyledText("abcdef", [new ToneSpan(2, 2, tone), new ToneSpan(3, 1, tone)]));
        Assert.Throws<ArgumentException>(() => new StyledText("abcdef", [new ToneSpan(3, 1, tone), new ToneSpan(1, 1, tone)]));
    }

    [Fact]
    public void SpanAt_finds_the_span_that_covers_a_character()
    {
        var warning = TextTone.Warning;
        var text = new StyledText("ab cd ef", [new ToneSpan(0, 2, warning), new ToneSpan(3, 2, warning)]);

        Assert.Equal(new ToneSpan(0, 2, warning), text.SpanAt(1));
        Assert.Null(text.SpanAt(2));
        Assert.Equal(new ToneSpan(3, 2, warning), text.SpanAt(4));
        Assert.Null(text.SpanAt(7));
    }

    [Fact]
    public void The_builder_moves_the_spans_of_an_added_text_to_its_place()
    {
        var label = TextTone.Label;
        var inner = new StyledTextBuilder().Add("ab").Add("cd", label).Build();

        StyledText built = new StyledTextBuilder().Add("xy ", TextTone.Dim).Add(inner).Add("!").Build();

        Assert.Equal("xy abcd!", built.Text);
        Assert.Equal(new[] { new ToneSpan(0, 3, TextTone.Dim), new ToneSpan(5, 2, label) }, built.Spans);
        Assert.Equal(8, new StyledTextBuilder().Add(built).Length);
    }

    [Fact]
    public void AddPath_puts_the_directory_in_the_directory_tone_and_the_name_in_the_name_tone()
    {
        StyledText path = new StyledTextBuilder().AddPath("/usr/lib/file.so").AddPath("C:\\tmp\\a.txt").AddPath("plain").Build();

        Assert.Equal("/usr/lib/file.soC:\\tmp\\a.txtplain", path.Text);
        Assert.Equal(TextTone.Directory, path.SpanAt(0)!.Value.Tone);
        Assert.Equal(TextTone.Name, path.SpanAt(9)!.Value.Tone);
        Assert.Equal(TextTone.Directory, path.SpanAt(17)!.Value.Tone);
        Assert.Equal(TextTone.Name, path.SpanAt(23)!.Value.Tone);
        Assert.Equal(TextTone.Name, path.SpanAt(path.Text.Length - 1)!.Value.Tone);
    }

    [Fact]
    public void A_size_is_in_its_magnitude_colour_and_a_zero_size_is_dim()
    {
        Assert.Equal(SizeColors.Of(5_000_000), TextTone.Size(5_000_000).On(new Terminal.Gui.Drawing.Color(0, 0, 0)));
        Assert.Same(TextTone.Dim, TextTone.Size(0));
        Assert.Same(TextTone.Dim, TextTone.Size(-1));
        Assert.True(TextTone.Label.Bold);
        Assert.False(TextTone.Name.Bold);
    }
}
