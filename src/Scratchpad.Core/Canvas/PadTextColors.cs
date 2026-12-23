using System.Collections.Immutable;
using Mdedit.Core.Editing;

namespace Scratchpad.Core.Canvas;

/// <summary>
/// The names of the colour combinations that a part of a text can have. In the file they are AsciiDoc roles, <c>[.red]#text#</c>, which other
/// AsciiDoc programs show in their own way or as plain text.
/// </summary>
public static class PadTextColors
{
    /// <summary>The names, in the order of the menu.</summary>
    public static ImmutableArray<string> Names { get; } = ["red", "orange", "yellow", "green", "teal", "blue", "purple", "gray"];

    /// <summary>The format whose values are the names.</summary>
    internal static InlineFormat Format { get; } = InlineFormat.OneOf(Names);
}
