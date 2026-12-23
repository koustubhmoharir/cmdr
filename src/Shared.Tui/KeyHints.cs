using System.Text;
using Terminal.Gui.Input;

namespace Shared.Tui;

/// <summary>
/// A span of a hint's text that a click performs a key for: the span in characters of the text, and the key.
/// </summary>
/// <param name="Start">The index of the span's first character in the hint's text.</param>
/// <param name="Length">The number of characters in the span.</param>
/// <param name="Key">The key that a click on the span performs.</param>
public readonly record struct HintTarget(int Start, int Length, Key Key);

/// <summary>
/// A key hint: its text, as the bottom row shows it, and the spans of the text that a click performs a key for. Text outside the spans
/// does nothing when it is clicked.
/// </summary>
/// <param name="Text">The text of the hint.</param>
/// <param name="Targets">The spans of the text, in order and not overlapping.</param>
public sealed record Hint(string Text, IReadOnlyList<HintTarget> Targets);

/// <summary>
/// Builders of key hints: each hint's text is built from its parts, so the text and the click targets cannot differ. Pure.
/// </summary>
public static class KeyHints
{
    /// <summary>The separator between the hints on the row.</summary>
    public const string Separator = "  ";

    /// <summary>A hint whose whole text performs <paramref name="key"/>: a key and its label, such as <c>f filter</c>.</summary>
    /// <param name="key">The key the text performs.</param>
    /// <param name="text">The text of the hint.</param>
    public static Hint Bound(Key key, string text) => new(text, [new HintTarget(0, text.Length, key)]);

    // Recognize key notation at the start of a target, including spaced arrow combinations.
    internal static int KeyTextLength(ReadOnlySpan<char> label)
    {
        int end = label.IndexOf(' ');
        if (end < 0) end = label.Length;
        ReadOnlySpan<char> first = label[..end];
        bool arrow = first.IndexOfAny("←→↑↓") >= 0;
        bool functionKey = first.Length > 1 && (first[0] == 'F' || first[0] == 'f');
        for (int i = 1; functionKey && i < first.Length; i++) functionKey = char.IsAsciiDigit(first[i]);
        bool key = arrow || first.Length == 1 || first.StartsWith("^", StringComparison.Ordinal)
            || first.StartsWith("Alt+", StringComparison.OrdinalIgnoreCase) || first.StartsWith("Ctrl+", StringComparison.OrdinalIgnoreCase)
            || first.StartsWith("⇧", StringComparison.Ordinal) || functionKey || IsNamedKey(first);
        if (!key) return 0;
        while (arrow && end + 1 < label.Length && label[end] == ' ' && "←→↑↓".Contains(label[end + 1]))
        {
            end++;
            while (end < label.Length && "←→↑↓".Contains(label[end])) end++;
        }
        return end;
    }

    private static bool IsNamedKey(ReadOnlySpan<char> text) =>
        text.Equals("Enter", StringComparison.OrdinalIgnoreCase) || text.Equals("Esc", StringComparison.OrdinalIgnoreCase)
        || text.Equals("Escape", StringComparison.OrdinalIgnoreCase) || text.Equals("Space", StringComparison.OrdinalIgnoreCase)
        || text.Equals("Ins", StringComparison.OrdinalIgnoreCase) || text.Equals("Insert", StringComparison.OrdinalIgnoreCase)
        || text.Equals("Del", StringComparison.OrdinalIgnoreCase) || text.Equals("Delete", StringComparison.OrdinalIgnoreCase)
        || text.Equals("Tab", StringComparison.OrdinalIgnoreCase) || text.Equals("Backspace", StringComparison.OrdinalIgnoreCase)
        || text.Equals("Home", StringComparison.OrdinalIgnoreCase) || text.Equals("End", StringComparison.OrdinalIgnoreCase)
        || text.Equals("PageUp", StringComparison.OrdinalIgnoreCase) || text.Equals("PageDown", StringComparison.OrdinalIgnoreCase);

    /// <summary>A hint with no targets: text that a click does nothing for.</summary>
    /// <param name="text">The text of the hint.</param>
    public static Hint Plain(string text) => new(text, []);

    /// <summary>
    /// Joins hints end to end, without a separator. The targets of each part move with it, so a part can be split into bound and plain text.
    /// </summary>
    /// <param name="parts">The parts, in order.</param>
    public static Hint Concat(params Hint[] parts)
    {
        var text = new StringBuilder();
        var targets = new List<HintTarget>();
        foreach (Hint part in parts)
        {
            foreach (HintTarget target in part.Targets)
            {
                targets.Add(target with { Start = target.Start + text.Length });
            }

            text.Append(part.Text);
        }

        return new Hint(text.ToString(), targets);
    }

    /// <summary>Joins hints with <see cref="Separator"/>, as the row shows them.</summary>
    /// <param name="hints">The hints, in order.</param>
    public static Hint Join(params Hint[] hints)
    {
        var parts = new List<Hint>(Math.Max(0, hints.Length * 2 - 1));
        for (int i = 0; i < hints.Length; i++)
        {
            if (i > 0)
            {
                parts.Add(Plain(Separator));
            }

            parts.Add(hints[i]);
        }

        return Concat([.. parts]);
    }
}
