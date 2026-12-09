using Cmdr.Core.Session;
using Cmdr.Tui;

namespace Cmdr.Tests;

/// <summary>
/// The spans of a command's detail line: each kind of text, the cut by the width, and that placing the spans at their columns
/// reproduces the text <see cref="RowLayout.FormatCommandDetail"/> draws.
/// </summary>
public sealed class CommandDetailSpansTests
{
    private const int Indent = 6;

    [Fact]
    public void Not_started_is_one_plain_span()
    {
        var status = new StatusText("·", StatusKind.Idle, "—", string.Empty);

        IReadOnlyList<DetailSpan> spans = Spans(40, status, Array.Empty<DetailPart>());

        Assert.Equal(new[] { (Indent, "not started", DetailSpanKind.Plain) }, Kinds(spans));
        AssertReproduces(40, status, Array.Empty<DetailPart>());
    }

    [Fact]
    public void Running_has_a_time_and_a_duration_with_a_plain_gap()
    {
        var status = new StatusText("⧗", StatusKind.Running, "10:00:00", "1:23");
        var parts = new[] { new DetailPart("1:23", DetailPartKind.Duration) };

        IReadOnlyList<DetailSpan> spans = Spans(40, status, parts);

        Assert.Equal(
            new[]
            {
                (Indent, "10:00:00", DetailSpanKind.Time),
                (Indent + 8, "  ", DetailSpanKind.Plain),
                (Indent + 10, "1:23", DetailSpanKind.Duration),
            },
            Kinds(spans));
        AssertReproduces(40, status, parts);
    }

    [Fact]
    public void Ready_has_a_state_then_a_plain_separator_then_a_duration()
    {
        var status = new StatusText("●", StatusKind.Ready, "10:00:00", "ready · 0:07");
        var parts = new[]
        {
            new DetailPart("ready", DetailPartKind.State),
            new DetailPart("0:07", DetailPartKind.Duration, " · "),
        };

        IReadOnlyList<DetailSpan> spans = Spans(40, status, parts);

        Assert.Equal(
            new[]
            {
                (Indent, "10:00:00", DetailSpanKind.Time),
                (Indent + 8, "  ", DetailSpanKind.Plain),
                (Indent + 10, "ready", DetailSpanKind.State),
                (Indent + 15, " · ", DetailSpanKind.Plain),
                (Indent + 18, "0:07", DetailSpanKind.Duration),
            },
            Kinds(spans));
        AssertReproduces(40, status, parts);
    }

    [Fact]
    public void Exited_with_leftovers_has_a_state_and_a_count()
    {
        var status = new StatusText("⚠", StatusKind.Warning, "10:00:00", "exit 0 · 2 left");
        var parts = new[]
        {
            new DetailPart("exit 0", DetailPartKind.State),
            new DetailPart("2 left", DetailPartKind.Count, " · "),
        };

        IReadOnlyList<DetailSpan> spans = Spans(40, status, parts);

        Assert.Equal(
            new[]
            {
                (Indent, "10:00:00", DetailSpanKind.Time),
                (Indent + 8, "  ", DetailSpanKind.Plain),
                (Indent + 10, "exit 0", DetailSpanKind.State),
                (Indent + 16, " · ", DetailSpanKind.Plain),
                (Indent + 19, "2 left", DetailSpanKind.Count),
            },
            Kinds(spans));
        AssertReproduces(40, status, parts);
    }

    [Fact]
    public void Stopped_has_two_states_and_a_duration()
    {
        var status = new StatusText("∎", StatusKind.Stopped, "10:00:00", "stopped · exit 143 · 0:02");
        var parts = new[]
        {
            new DetailPart("stopped", DetailPartKind.State),
            new DetailPart("exit 143", DetailPartKind.State, " · "),
            new DetailPart("0:02", DetailPartKind.Duration, " · "),
        };

        IReadOnlyList<DetailSpan> spans = Spans(60, status, parts);

        Assert.Equal(
            new[]
            {
                (Indent, "10:00:00", DetailSpanKind.Time),
                (Indent + 8, "  ", DetailSpanKind.Plain),
                (Indent + 10, "stopped", DetailSpanKind.State),
                (Indent + 17, " · ", DetailSpanKind.Plain),
                (Indent + 20, "exit 143", DetailSpanKind.State),
                (Indent + 28, " · ", DetailSpanKind.Plain),
                (Indent + 31, "0:02", DetailSpanKind.Duration),
            },
            Kinds(spans));
        AssertReproduces(60, status, parts);
    }

    [Fact]
    public void Preparing_with_a_start_time_is_the_time_then_the_plain_preparing_text()
    {
        var status = new StatusText("⧗", StatusKind.Running, "10:00:00", "0:05");
        var parts = new[] { new DetailPart("0:05", DetailPartKind.Duration) };

        IReadOnlyList<DetailSpan> spans = Spans(40, status, parts, preparing: true);

        Assert.Equal(
            new[]
            {
                (Indent, "10:00:00", DetailSpanKind.Time),
                (Indent + 8, "  ", DetailSpanKind.Plain),
                (Indent + 10, RowLayout.PreparingText, DetailSpanKind.Plain),
            },
            Kinds(spans));
        AssertReproduces(40, status, parts, preparing: true);
    }

    [Fact]
    public void Preparing_without_a_start_time_is_only_the_preparing_text()
    {
        var status = new StatusText("·", StatusKind.Idle, "—", string.Empty);

        IReadOnlyList<DetailSpan> spans = Spans(40, status, Array.Empty<DetailPart>(), preparing: true);

        Assert.Equal(new[] { (Indent, RowLayout.PreparingText, DetailSpanKind.Plain) }, Kinds(spans));
        AssertReproduces(40, status, Array.Empty<DetailPart>(), preparing: true);
    }

    [Fact]
    public void A_span_cut_by_the_width_is_cut_and_the_ellipsis_is_a_plain_span()
    {
        var status = new StatusText("●", StatusKind.Ready, "10:00:00", "ready · 0:07");
        var parts = new[]
        {
            new DetailPart("ready", DetailPartKind.State),
            new DetailPart("0:07", DetailPartKind.Duration, " · "),
        };

        // Room for ten columns after the indent: "10:00:00 " is kept, then the ellipsis.
        IReadOnlyList<DetailSpan> spans = Spans(16, status, parts);

        Assert.Equal(
            new[]
            {
                (Indent, "10:00:00", DetailSpanKind.Time),
                (Indent + 8, " ", DetailSpanKind.Plain),
                (Indent + 9, "…", DetailSpanKind.Plain),
            },
            Kinds(spans));
        AssertReproduces(16, status, parts);
    }

    [Fact]
    public void Spans_past_the_width_are_dropped()
    {
        var status = new StatusText("●", StatusKind.Ready, "10:00:00", "ready · 0:07");
        var parts = new[]
        {
            new DetailPart("ready", DetailPartKind.State),
            new DetailPart("0:07", DetailPartKind.Duration, " · "),
        };

        // Room for six columns: "10:00" is kept, then the ellipsis; the gap and everything after it are past the cut.
        IReadOnlyList<DetailSpan> spans = Spans(12, status, parts);

        Assert.Equal(
            new[]
            {
                (Indent, "10:00", DetailSpanKind.Time),
                (Indent + 5, "…", DetailSpanKind.Plain),
            },
            Kinds(spans));
        AssertReproduces(12, status, parts);
    }

    [Fact]
    public void A_line_no_wider_than_the_indent_has_no_spans()
    {
        var status = new StatusText("●", StatusKind.Ready, "10:00:00", "ready");

        Assert.Empty(Spans(Indent, status, new[] { new DetailPart("ready", DetailPartKind.State) }));
        Assert.Empty(Spans(0, status, new[] { new DetailPart("ready", DetailPartKind.State) }));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(9)]
    [InlineData(20)]
    [InlineData(40)]
    public void Placed_at_their_columns_the_spans_reproduce_the_detail_text_at_every_width(int width)
    {
        var status = new StatusText("●", StatusKind.Ready, "10:00:00", "ready · 0:07");
        var parts = new[]
        {
            new DetailPart("ready", DetailPartKind.State),
            new DetailPart("0:07", DetailPartKind.Duration, " · "),
        };

        AssertReproduces(width, status, parts);
    }

    /// <summary>The spans of the detail line at <see cref="Indent"/>, for a width.</summary>
    private static IReadOnlyList<DetailSpan> Spans(int width, StatusText status, IReadOnlyList<DetailPart> parts, bool preparing = false) =>
        RowLayout.CommandDetailSpans(width, Indent, status, parts, preparing);

    /// <summary>The column, text and kind of each span, in order.</summary>
    private static (int Column, string Text, DetailSpanKind Kind)[] Kinds(IReadOnlyList<DetailSpan> spans) =>
        spans.Select(span => (span.Column, span.Text, span.Kind)).ToArray();

    /// <summary>
    /// Places the spans at their columns on a line of <paramref name="width"/> spaces, and checks that the line is the text
    /// <see cref="RowLayout.FormatCommandDetail"/> draws. The spans are single-column text here.
    /// </summary>
    private static void AssertReproduces(int width, StatusText status, IReadOnlyList<DetailPart> parts, bool preparing = false)
    {
        char[] line = Enumerable.Repeat(' ', width).ToArray();
        foreach (DetailSpan span in Spans(width, status, parts, preparing))
        {
            Assert.True(span.Column >= 0 && span.Column + span.Text.Length <= width, $"span {span} is outside the width {width}");
            span.Text.CopyTo(0, line, span.Column, span.Text.Length);
        }

        Assert.Equal(RowLayout.FormatCommandDetail(width, Indent, status, preparing), new string(line));
    }
}
