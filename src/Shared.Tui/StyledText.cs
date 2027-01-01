using System.Text;
using Shared.Tui.Files;
using Terminal.Gui.Drawing;

namespace Shared.Tui;

/// <summary>
/// The colour and weight of a piece of text. The colour is picked by the background the text is drawn on, so that one tone reads on a dark
/// terminal and on a light one. The tones are the colours the applications already use (see <see cref="PickerColors"/>,
/// <see cref="SizeColors"/> and <see cref="StatusColors"/>), so that a label, a name or a size reads the same in every app.
/// </summary>
public sealed class TextTone
{
    private readonly Func<Color, Color> _on;

    private TextTone(Func<Color, Color> on, bool bold)
    {
        _on = on;
        Bold = bold;
    }

    /// <summary>Whether the text is drawn bold.</summary>
    public bool Bold { get; }

    /// <summary>The foreground of the text on <paramref name="background"/>. For a transparent background the bright colour is picked.</summary>
    /// <param name="background">The background the text is drawn on, resolved to the terminal's own when it is transparent.</param>
    public Color On(Color background) => _on(background);

    /// <summary>A fixed colour for the text, the same on every background.</summary>
    private static TextTone Fixed(Color color, bool bold = false) => new(_ => color, bold);

    /// <summary>A foreground picked between a bright and a dark colour, by the background (see <see cref="ColorContrast.Pick"/>).</summary>
    /// <param name="bright">The colour on a dark background.</param>
    /// <param name="dark">The colour on a light background.</param>
    public static TextTone Pair(Color bright, Color dark) => new(background => ColorContrast.Pick(bright, dark, background), bold: false);

    /// <summary>The label of a field, such as <c>Name</c> or <c>Started</c>: the blue section colour, bold.</summary>
    public static TextTone Label { get; } = Fixed(PickerColors.Section, bold: true);

    /// <summary>The heading of a group of lines, such as <c>Open files (3)</c>: the same as <see cref="Label"/>.</summary>
    public static TextTone Heading { get; } = Fixed(PickerColors.Section, bold: true);

    /// <summary>A name of a user, a service, a window, a distribution or a process: pale yellow, or dark yellow on a light background.</summary>
    public static TextTone Name { get; } = new(background => PickerColors.Name(background), bold: false);

    /// <summary>A folder or a path's directory in a list: pale green, or dark green on a light background.</summary>
    public static TextTone Folder { get; } = new(background => PickerColors.FolderName(background), bold: false);

    /// <summary>A directory, and the text that says there is nothing: the muted grey.</summary>
    public static TextTone Directory { get; } = Fixed(PickerColors.Directory);

    /// <summary>Text that says there is nothing to show, such as a dash or <c>withheld</c>: the same muted grey as <see cref="Directory"/>.</summary>
    public static TextTone Dim { get; } = Fixed(PickerColors.Directory);

    /// <summary>A value that needs attention, such as a high CPU share: the orange of a match.</summary>
    public static TextTone Warning { get; } = new(background => PickerColors.Match(background), bold: false);

    /// <summary>A count, such as the number of ports: the violet of a count.</summary>
    public static TextTone Count { get; } = new(background => PickerColors.Count(background), bold: false);

    /// <summary>A failure: the message line's error red on a dark background, a dark red on a light one.</summary>
    public static TextTone Error { get; } = Pair(StatusColors.Error, new Color(0xA0, 0x1C, 0x1C));

    /// <summary>A good result, such as a step that worked: the green of a folder.</summary>
    public static TextTone Good { get; } = new(background => PickerColors.FolderName(background), bold: false);

    /// <summary>
    /// A size in bytes, in the colour of its magnitude (see <see cref="SizeColors.Of"/>). Zero or a negative size is dim, as nothing is measured.
    /// </summary>
    /// <param name="bytes">The size in bytes.</param>
    public static TextTone Size(long bytes) => bytes <= 0 ? Dim : Fixed(SizeColors.Of(bytes));
}

/// <summary>A run of text in a <see cref="StyledText"/>: its UTF-16 start and length in the text, and its tone.</summary>
/// <param name="Start">The start of the run, in UTF-16 units of the text.</param>
/// <param name="Length">The length of the run, in UTF-16 units. Positive.</param>
/// <param name="Tone">The tone of the run.</param>
public readonly record struct ToneSpan(int Start, int Length, TextTone Tone);

/// <summary>
/// A text with some of its parts in a tone. The text outside the spans is normal. The spans are ordered and do not overlap, and each lies
/// within the text. Its plain text (<see cref="Text"/>) is what is copied and what the plain views show.
/// </summary>
public sealed class StyledText
{
    /// <summary>Creates a styled text.</summary>
    /// <param name="text">The plain text.</param>
    /// <param name="spans">The spans of the text, ordered and not overlapping.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">A span is empty, outside the text, or overlaps or comes before the span before it.</exception>
    public StyledText(string text, IReadOnlyList<ToneSpan> spans)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(spans);

        int end = 0;
        foreach (ToneSpan span in spans)
        {
            ArgumentNullException.ThrowIfNull(span.Tone);
            if (span.Length <= 0 || span.Start < end || span.Start + span.Length > text.Length)
            {
                throw new ArgumentException("A span must be within the text, not empty, and after the span before it.", nameof(spans));
            }

            end = span.Start + span.Length;
        }

        Text = text;
        Spans = spans.ToArray();
    }

    /// <summary>The plain text.</summary>
    public string Text { get; }

    /// <summary>The spans of the text, ordered by start and not overlapping.</summary>
    public IReadOnlyList<ToneSpan> Spans { get; }

    /// <summary>A text with no spans: all of it is normal.</summary>
    /// <param name="text">The plain text.</param>
    public static StyledText Plain(string text) => new(text, []);

    /// <summary>The span that covers the character at <paramref name="index"/>, or null when the character is normal.</summary>
    /// <param name="index">The UTF-16 index of the character.</param>
    public ToneSpan? SpanAt(int index)
    {
        int low = 0;
        int high = Spans.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            ToneSpan span = Spans[middle];
            if (index < span.Start)
            {
                high = middle - 1;
            }
            else if (index >= span.Start + span.Length)
            {
                low = middle + 1;
            }
            else
            {
                return span;
            }
        }

        return null;
    }

    /// <summary>
    /// The text without its trailing characters in <paramref name="trim"/>, or without its trailing white space when none is given. The spans are
    /// cut to the text that is kept, and a span that is all removed is dropped.
    /// </summary>
    /// <param name="trim">The characters to remove from the end.</param>
    public StyledText TrimEnd(params char[] trim)
    {
        string text = Text.TrimEnd(trim);
        if (text.Length == Text.Length)
        {
            return this;
        }

        var spans = Spans.Where(span => span.Start < text.Length)
            .Select(span => span.Start + span.Length <= text.Length ? span : span with { Length = text.Length - span.Start })
            .ToArray();
        return new StyledText(text, spans);
    }

    /// <summary>The plain text.</summary>
    public override string ToString() => Text;
}

/// <summary>
/// Builds a <see cref="StyledText"/> piece by piece. Each piece is added at the end, with its tone or as normal text.
/// </summary>
public sealed class StyledTextBuilder
{
    private readonly StringBuilder _text = new();
    private readonly List<ToneSpan> _spans = [];

    /// <summary>The length of the text so far, in UTF-16 units.</summary>
    public int Length => _text.Length;

    /// <summary>Adds text at the end, in <paramref name="tone"/>, or as normal text when the tone is null. Empty text adds nothing.</summary>
    /// <param name="text">The text to add.</param>
    /// <param name="tone">The tone of the text, or null for normal text.</param>
    public StyledTextBuilder Add(string text, TextTone? tone = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length == 0)
        {
            return this;
        }

        if (tone is not null)
        {
            _spans.Add(new ToneSpan(_text.Length, text.Length, tone));
        }

        _text.Append(text);
        return this;
    }

    /// <summary>Adds a styled text at the end, with its spans moved to the new place.</summary>
    /// <param name="styled">The styled text to add.</param>
    public StyledTextBuilder Add(StyledText styled)
    {
        ArgumentNullException.ThrowIfNull(styled);

        int offset = _text.Length;
        foreach (ToneSpan span in styled.Spans)
        {
            _spans.Add(span with { Start = span.Start + offset });
        }

        _text.Append(styled.Text);
        return this;
    }

    /// <summary>
    /// Adds a path in two parts: the directory, up to and including its last <c>/</c> or <c>\</c>, in <see cref="TextTone.Directory"/>, and the
    /// rest, the name, in <see cref="TextTone.Name"/>. A path with no separator is all name.
    /// </summary>
    /// <param name="path">The path to add.</param>
    public StyledTextBuilder AddPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        int cut = path.LastIndexOfAny(['/', '\\']) + 1;
        return Add(path[..cut], TextTone.Directory).Add(path[cut..], TextTone.Name);
    }

    /// <summary>The styled text of what has been added.</summary>
    public StyledText Build() => new(_text.ToString(), _spans.ToArray());
}
