using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Mdedit.Core.Render;

namespace Mdedit.Core.Editing;

/// <summary>What an <see cref="InlineFormat"/> writes.</summary>
public enum InlineFormatKind
{
    /// <summary>Strong text.</summary>
    Bold,

    /// <summary>Emphasised text.</summary>
    Italic,

    /// <summary>AsciiDoc text with one of some roles, such as <c>[.red]#text#</c>.</summary>
    Role,
}

/// <summary>A pair of marks that formats the text between them.</summary>
/// <param name="Open">The opening mark, without an attribute list.</param>
/// <param name="Close">The closing mark.</param>
/// <param name="AtWordEdges">Whether the marks work only where no letter or digit is beside them on the outside.</param>
public sealed record InlineMark(string Open, string Close, bool AtWordEdges);

/// <summary>
/// A format of a part of a text. A character has one value of it or none: the role for <see cref="InlineFormatKind.Role"/>, and
/// <see cref="On"/> for the others.
/// </summary>
public sealed partial class InlineFormat
{
    /// <summary>The value of bold and of italic text.</summary>
    public const string On = "";

    private InlineFormat(InlineFormatKind kind, params ImmutableArray<string> roles)
    {
        Kind = kind;
        Roles = roles;
    }

    /// <summary>Bold text.</summary>
    public static InlineFormat Bold { get; } = new(InlineFormatKind.Bold);

    /// <summary>Italic text.</summary>
    public static InlineFormat Italic { get; } = new(InlineFormatKind.Italic);

    /// <summary>What the format writes.</summary>
    public InlineFormatKind Kind { get; }

    /// <summary>The roles that exclude each other; empty for the other kinds.</summary>
    public ImmutableArray<string> Roles { get; }

    /// <summary>A format whose values are roles, of which a text has one at a time.</summary>
    public static InlineFormat OneOf(ImmutableArray<string> roles) => new(InlineFormatKind.Role, roles);

    /// <summary>The first of the roles in the source before a text, such as <c>[.red]#</c>, or null.</summary>
    /// <param name="opener">The source from the start of the marked text to its content.</param>
    public string? RoleOf(string opener)
    {
        ArgumentNullException.ThrowIfNull(opener);

        return RolePattern().Matches(opener[..AttributesEnd(opener)]).Select(match => match.Groups[1].Value).FirstOrDefault(Roles.Contains);
    }

    /// <summary>An attribute list without the roles of this format; empty when nothing is left in it.</summary>
    internal string WithoutRoles(string attributes)
    {
        string left = RolePattern().Replace(attributes, match => Roles.Contains(match.Groups[1].Value) ? string.Empty : match.Value);
        return left == "[]" ? string.Empty : left;
    }

    /// <summary>The length of the attribute list that an opener starts with, or 0.</summary>
    internal static int AttributesEnd(string opener) => opener.StartsWith('[') ? opener.IndexOf(']') + 1 : 0;

    /// <summary>The value that marks give their content, or null when they are not of this format.</summary>
    internal string? ValueOf(InlineSpanKind kind, string opener) => Kind switch
    {
        InlineFormatKind.Bold => kind == InlineSpanKind.Strong ? On : null,
        InlineFormatKind.Italic => kind == InlineSpanKind.Emphasis ? On : null,
        _ => RoleOf(opener),
    };

    internal InlineStyle Flag => Kind switch
    {
        InlineFormatKind.Bold => InlineStyle.Strong,
        InlineFormatKind.Italic => InlineStyle.Emphasis,
        _ => InlineStyle.None,
    };

    // A role of the shorthand, in the first value of the list.
    [GeneratedRegex(@"(?<=^\[[^,\]""=]*)\.([^.#%,\]\s]+)")]
    private static partial Regex RolePattern();
}
