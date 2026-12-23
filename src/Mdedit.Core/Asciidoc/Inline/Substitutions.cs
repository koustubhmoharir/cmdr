namespace Mdedit.Core.Asciidoc;

/// <summary>
/// The substitutions of Asciidoctor that a block's text goes through. Special characters are only named: every text is shown
/// as written.
/// </summary>
[Flags]
internal enum Substitutions
{
    None = 0,
    SpecialCharacters = 1,
    Quotes = 2,
    Attributes = 4,
    Replacements = 8,
    Macros = 16,
    PostReplacements = 32,
    Callouts = 64,

    /// <summary>What a paragraph gets.</summary>
    Normal = SpecialCharacters | Quotes | Attributes | Replacements | Macros | PostReplacements,

    /// <summary>What a listing or a literal block gets.</summary>
    Verbatim = SpecialCharacters | Callouts,
}

/// <summary>Reads the <c>subs</c> of a block.</summary>
internal static class BlockSubstitutions
{
    /// <summary>
    /// The substitutions of a block whose <c>subs</c> attribute is <paramref name="value"/>: a list of names and groups, or
    /// changes to <paramref name="defaults"/> with <c>+x</c>, <c>x+</c> and <c>-x</c>. An unknown name does nothing.
    /// </summary>
    public static Substitutions Resolve(string? value, Substitutions defaults)
    {
        if (string.IsNullOrEmpty(value))
        {
            return defaults;
        }

        string[] keys = value.Replace(" ", string.Empty, StringComparison.Ordinal).Split(',', StringSplitOptions.RemoveEmptyEntries);
        Substitutions result = keys.Any(key => key[0] is '+' or '-' || key[^1] == '+') ? defaults : Substitutions.None;
        foreach (string key in keys)
        {
            bool remove = key[0] == '-';
            Substitutions named = Named(key.Trim('+', '-'));
            result = remove ? result & ~named : result | named;
        }

        return result;
    }

    private static Substitutions Named(string name) => name switch
    {
        "normal" => Substitutions.Normal,
        "verbatim" => Substitutions.Verbatim,
        "specialchars" or "specialcharacters" => Substitutions.SpecialCharacters,
        "quotes" => Substitutions.Quotes,
        "attributes" => Substitutions.Attributes,
        "replacements" => Substitutions.Replacements,
        "macros" => Substitutions.Macros,
        "post_replacements" => Substitutions.PostReplacements,
        "callouts" => Substitutions.Callouts,
        _ => Substitutions.None,
    };
}
