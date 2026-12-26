using System.Collections.Immutable;

namespace Mdedit.Core.Editing;

/// <summary>Mutually exclusive AsciiDoc colour roles shared by documents and scratchpads.</summary>
public static class AsciidocColors
{
    public static ImmutableArray<string> Names { get; } = ["red", "orange", "yellow", "green", "teal", "blue", "purple", "gray"];
    public static InlineFormat Format { get; } = InlineFormat.OneOf(Names);
}
