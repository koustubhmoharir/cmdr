using System.Globalization;

namespace Cfgedit.Core.Schema;

/// <summary>
/// The Unicode properties of <c>\p{…}</c> in ECMA-262 patterns that .NET can supply, and the names of those it cannot.
/// <list type="bullet">
/// <item>General_Category values, long and short names and the aliases ECMA-262 lists (<c>L</c>, <c>Letter</c>, <c>gc=Lu</c>,
/// <c>General_Category=Lu</c>, <c>digit</c>, <c>punct</c>, <c>cntrl</c>). Their sets come from .NET's Unicode data, one pass over every code point.</item>
/// <item>The lone values <c>Any</c>, <c>ASCII</c> and <c>Assigned</c>.</item>
/// <item>Script, Script_Extensions (<c>sc</c>, <c>scx</c>) and the binary properties of ECMA-262's table: they are recognised but untranslatable,
/// because .NET has no data for them. A pattern that uses one is a schema warning, not a syntax error.</item>
/// </list>
/// Names are case-sensitive, as ECMA-262 has them. A name in neither list is a syntax error.
/// </summary>
internal static class EcmaProperties
{
    private static readonly Lazy<CodePointSet[]> Categories = new(BuildCategories);

    // The General_Category values ECMA-262 accepts, each with its .NET categories.
    private static readonly (string[] Names, UnicodeCategory[] Categories)[] GeneralCategoryNames =
    [
        (["L", "Letter"], [UnicodeCategory.UppercaseLetter, UnicodeCategory.LowercaseLetter, UnicodeCategory.TitlecaseLetter, UnicodeCategory.ModifierLetter, UnicodeCategory.OtherLetter]),
        (["LC", "Cased_Letter"], [UnicodeCategory.UppercaseLetter, UnicodeCategory.LowercaseLetter, UnicodeCategory.TitlecaseLetter]),
        (["Lu", "Uppercase_Letter"], [UnicodeCategory.UppercaseLetter]),
        (["Ll", "Lowercase_Letter"], [UnicodeCategory.LowercaseLetter]),
        (["Lt", "Titlecase_Letter"], [UnicodeCategory.TitlecaseLetter]),
        (["Lm", "Modifier_Letter"], [UnicodeCategory.ModifierLetter]),
        (["Lo", "Other_Letter"], [UnicodeCategory.OtherLetter]),
        (["M", "Mark", "Combining_Mark"], [UnicodeCategory.NonSpacingMark, UnicodeCategory.SpacingCombiningMark, UnicodeCategory.EnclosingMark]),
        (["Mn", "Nonspacing_Mark"], [UnicodeCategory.NonSpacingMark]),
        (["Mc", "Spacing_Mark"], [UnicodeCategory.SpacingCombiningMark]),
        (["Me", "Enclosing_Mark"], [UnicodeCategory.EnclosingMark]),
        (["N", "Number"], [UnicodeCategory.DecimalDigitNumber, UnicodeCategory.LetterNumber, UnicodeCategory.OtherNumber]),
        (["Nd", "Decimal_Number", "digit"], [UnicodeCategory.DecimalDigitNumber]),
        (["Nl", "Letter_Number"], [UnicodeCategory.LetterNumber]),
        (["No", "Other_Number"], [UnicodeCategory.OtherNumber]),
        (["P", "Punctuation", "punct"], [UnicodeCategory.ConnectorPunctuation, UnicodeCategory.DashPunctuation, UnicodeCategory.OpenPunctuation, UnicodeCategory.ClosePunctuation, UnicodeCategory.InitialQuotePunctuation, UnicodeCategory.FinalQuotePunctuation, UnicodeCategory.OtherPunctuation]),
        (["Pc", "Connector_Punctuation"], [UnicodeCategory.ConnectorPunctuation]),
        (["Pd", "Dash_Punctuation"], [UnicodeCategory.DashPunctuation]),
        (["Ps", "Open_Punctuation"], [UnicodeCategory.OpenPunctuation]),
        (["Pe", "Close_Punctuation"], [UnicodeCategory.ClosePunctuation]),
        (["Pi", "Initial_Punctuation"], [UnicodeCategory.InitialQuotePunctuation]),
        (["Pf", "Final_Punctuation"], [UnicodeCategory.FinalQuotePunctuation]),
        (["Po", "Other_Punctuation"], [UnicodeCategory.OtherPunctuation]),
        (["S", "Symbol"], [UnicodeCategory.MathSymbol, UnicodeCategory.CurrencySymbol, UnicodeCategory.ModifierSymbol, UnicodeCategory.OtherSymbol]),
        (["Sm", "Math_Symbol"], [UnicodeCategory.MathSymbol]),
        (["Sc", "Currency_Symbol"], [UnicodeCategory.CurrencySymbol]),
        (["Sk", "Modifier_Symbol"], [UnicodeCategory.ModifierSymbol]),
        (["So", "Other_Symbol"], [UnicodeCategory.OtherSymbol]),
        (["Z", "Separator"], [UnicodeCategory.SpaceSeparator, UnicodeCategory.LineSeparator, UnicodeCategory.ParagraphSeparator]),
        (["Zs", "Space_Separator"], [UnicodeCategory.SpaceSeparator]),
        (["Zl", "Line_Separator"], [UnicodeCategory.LineSeparator]),
        (["Zp", "Paragraph_Separator"], [UnicodeCategory.ParagraphSeparator]),
        (["C", "Other"], [UnicodeCategory.Control, UnicodeCategory.Format, UnicodeCategory.Surrogate, UnicodeCategory.PrivateUse, UnicodeCategory.OtherNotAssigned]),
        (["Cc", "Control", "cntrl"], [UnicodeCategory.Control]),
        (["Cf", "Format"], [UnicodeCategory.Format]),
        (["Cs", "Surrogate"], [UnicodeCategory.Surrogate]),
        (["Co", "Private_Use"], [UnicodeCategory.PrivateUse]),
        (["Cn", "Unassigned"], [UnicodeCategory.OtherNotAssigned]),
    ];

    // The binary property names of ECMA-262's table, long names and their short aliases.
    private static readonly HashSet<string> BinaryNames = new(StringComparer.Ordinal)
    {
        "ASCII_Hex_Digit", "AHex", "Alphabetic", "Alpha", "Bidi_Control", "Bidi_C", "Bidi_Mirrored", "Bidi_M", "Case_Ignorable", "CI",
        "Cased", "Changes_When_Casefolded", "CWCF", "Changes_When_Casemapped", "CWCM", "Changes_When_Lowercased", "CWL",
        "Changes_When_NFKC_Casefolded", "CWKCF", "Changes_When_Titlecased", "CWT", "Changes_When_Uppercased", "CWU", "Dash",
        "Default_Ignorable_Code_Point", "DI", "Deprecated", "Dep", "Diacritic", "Dia", "Emoji", "Emoji_Component", "EComp",
        "Emoji_Modifier", "EMod", "Emoji_Modifier_Base", "EBase", "Emoji_Presentation", "EPres", "Extended_Pictographic", "ExtPict",
        "Extender", "Ext", "Grapheme_Base", "Gr_Base", "Grapheme_Extend", "Gr_Ext", "Hex_Digit", "Hex", "IDS_Binary_Operator", "IDSB",
        "IDS_Trinary_Operator", "IDST", "ID_Continue", "IDC", "ID_Start", "IDS", "Ideographic", "Ideo", "Join_Control", "Join_C",
        "Logical_Order_Exception", "LOE", "Lowercase", "Lower", "Math", "Noncharacter_Code_Point", "NChar", "Pattern_Syntax", "Pat_Syn",
        "Pattern_White_Space", "Pat_WS", "Quotation_Mark", "QMark", "Radical", "Regional_Indicator", "RI", "Sentence_Terminal", "STerm",
        "Soft_Dotted", "SD", "Terminal_Punctuation", "Term", "Unified_Ideograph", "UIdeo", "Uppercase", "Upper", "Variation_Selector", "VS",
        "White_Space", "space", "XID_Continue", "XIDC", "XID_Start", "XIDS",
    };

    /// <summary>The outcome of resolving a <c>\p{…}</c> body.</summary>
    /// <param name="Set">The set, when .NET can supply it.</param>
    /// <param name="Unsupported">The reason, when the property is valid ECMA-262 but .NET has no data for it.</param>
    public readonly record struct Resolution(CodePointSet? Set, string? Unsupported);

    /// <summary>
    /// Resolves the body of <c>\p{…}</c>. Returns a resolution with a set, or with an unsupported reason, or null when the name is not an
    /// ECMA-262 property at all.
    /// </summary>
    public static Resolution? Resolve(string body)
    {
        int equals = body.IndexOf('=', StringComparison.Ordinal);
        if (equals >= 0)
        {
            string name = body[..equals];
            string value = body[(equals + 1)..];
            if (name is "General_Category" or "gc")
            {
                return TryGeneralCategory(value, out CodePointSet? set) ? new Resolution(set, null) : null;
            }

            if (name is "Script" or "sc" or "Script_Extensions" or "scx")
            {
                return new Resolution(null, $"the {name} property (a script) is not available in .NET");
            }

            return null;
        }

        if (TryGeneralCategory(body, out CodePointSet? category))
        {
            return new Resolution(category, null);
        }

        switch (body)
        {
            case "Any":
                return new Resolution(CodePointSet.All, null);
            case "ASCII":
                return new Resolution(CodePointSet.Range(0, 0x7F), null);
            case "Assigned":
                return new Resolution(Categories.Value[(int)UnicodeCategory.OtherNotAssigned].Complement(), null);
        }

        if (BinaryNames.Contains(body))
        {
            return new Resolution(null, $"the binary property {body} is not available in .NET");
        }

        return null;
    }

    // The set of a General_Category value (long or short name), or false when the value is not one.
    private static bool TryGeneralCategory(string name, out CodePointSet? set)
    {
        foreach ((string[] names, UnicodeCategory[] categories) in GeneralCategoryNames)
        {
            if (Array.IndexOf(names, name) < 0)
            {
                continue;
            }

            CodePointSet union = CodePointSet.Empty;
            foreach (UnicodeCategory category in categories)
            {
                union = union.Union(Categories.Value[(int)category]);
            }

            set = union;
            return true;
        }

        set = null;
        return false;
    }

    // One pass over every code point, grouping the runs of each category. Indexed by the category's enum value.
    private static CodePointSet[] BuildCategories()
    {
        int size = Enum.GetValues<UnicodeCategory>().Max(category => (int)category) + 1;
        var runs = new List<(int Lo, int Hi)>[size];
        for (int index = 0; index < size; index++)
        {
            runs[index] = [];
        }

        UnicodeCategory current = CharUnicodeInfo.GetUnicodeCategory(0);
        int start = 0;
        for (int codePoint = 1; codePoint <= CodePointSet.MaxCodePoint; codePoint++)
        {
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(codePoint);
            if (category != current)
            {
                runs[(int)current].Add((start, codePoint - 1));
                current = category;
                start = codePoint;
            }
        }

        runs[(int)current].Add((start, CodePointSet.MaxCodePoint));

        var sets = new CodePointSet[size];
        for (int index = 0; index < size; index++)
        {
            sets[index] = CodePointSet.FromRanges(runs[index]);
        }

        return sets;
    }
}
