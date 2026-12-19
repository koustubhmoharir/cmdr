using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml;
using Dbx.Core.Language;
using Dbx.Core.Providers;
using Terminal.Gui.Editor.Highlighting;
using Terminal.Gui.Editor.Highlighting.Xshd;

namespace Dbx.Tui;

/// <summary>
/// The SQL highlighting definitions of the query editors: one per dialect, built from the embedded lexical grammar of the dialect
/// (<c>SqlServer.xshd</c>, <c>PostgreSql.xshd</c>, <c>Oracle.xshd</c>) and the dialect's <see cref="SqlVocabulary"/>. The vocabulary is added to the grammar's
/// main rule set in code, so that the word lists exist once. The definitions are built once per process and are not registered in the
/// global <see cref="HighlightingManager"/>.
/// </summary>
internal static class SqlHighlighting
{
    /// <summary>
    /// The common PostgreSQL dollar tags, each an exact span that ends only at the same tag (the engine cannot repeat a begin tag in an end
    /// regex). <c>$$</c> is always one too. Tag matching is case-sensitive in PostgreSQL, so the spans are case-sensitive.
    /// </summary>
    internal static readonly IReadOnlyList<string> DollarTags =
    [
        "function", "body", "fn", "func", "proc", "sql", "q", "_", "do", "code",
    ];

    /// <summary>The SQL Server definition, built on first use.</summary>
    private static readonly Lazy<IHighlightingDefinition> SqlServerDefinition =
        new(() => Build(SqlVocabulary.SqlServer, "SqlServer.xshd", dollarTags: false));

    /// <summary>The PostgreSQL definition, built on first use.</summary>
    private static readonly Lazy<IHighlightingDefinition> PostgreSqlDefinition =
        new(() => Build(SqlVocabulary.PostgreSql, "PostgreSql.xshd", dollarTags: true));

    private static readonly Lazy<IHighlightingDefinition> OracleDefinition =
        new(() => Build(SqlVocabulary.Oracle, "Oracle.xshd", dollarTags: false));

    /// <summary>
    /// The highlighting definition of the provider's SQL dialect. The same instance is returned on every call.
    /// </summary>
    /// <param name="provider">The provider of a connection.</param>
    /// <returns>The definition, or null when the provider has no dialect with a vocabulary (its editor is not highlighted).</returns>
    /// <exception cref="InvalidOperationException">The grammar of the dialect is not embedded (a broken installation).</exception>
    internal static IHighlightingDefinition? For(ProviderInfo provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return SqlVocabulary.For(provider.Dialect)?.Dialect switch
        {
            SqlDialectKind.SqlServer => SqlServerDefinition.Value,
            SqlDialectKind.PostgreSql => PostgreSqlDefinition.Value,
            SqlDialectKind.Oracle => OracleDefinition.Value,
            _ => null,
        };
    }

    /// <summary>
    /// Builds a definition: the embedded grammar, with the vocabulary and (for PostgreSQL) the common dollar tags added to its main rule set
    /// before the rules that the grammar has there, so that they win where they start at the same place.
    /// </summary>
    /// <param name="vocabulary">The words of the dialect.</param>
    /// <param name="grammar">The file name of the grammar, embedded under <c>Dbx.Tui.Highlighting</c>.</param>
    /// <param name="dollarTags">Whether the dollar tag spans of <see cref="DollarTags"/> are added.</param>
    /// <returns>The compiled definition.</returns>
    private static IHighlightingDefinition Build(SqlVocabulary vocabulary, string grammar, bool dollarTags)
    {
        XshdSyntaxDefinition xshd = ReadGrammar(grammar);
        XshdRuleSet main = xshd.Elements.OfType<XshdRuleSet>().Single(rules => rules.Name is null);

        var added = new List<XshdElement>();
        if (dollarTags)
        {
            added.AddRange(DollarTagSpans());
        }

        added.Add(WordList(vocabulary.Keywords, "Keyword"));
        added.Add(WordList(vocabulary.Types, "Type"));
        added.Add(FunctionRule(vocabulary.Functions));
        for (int index = 0; index < added.Count; index++)
        {
            main.Elements.Insert(index, added[index]);
        }

        // The grammar refers to its rule sets by name only, all in this file, so no reference resolver is needed.
        return HighlightingLoader.Load(xshd, null!);
    }

    /// <summary>Reads an embedded grammar.</summary>
    /// <param name="grammar">The file name of the grammar.</param>
    /// <returns>The parsed grammar.</returns>
    /// <exception cref="InvalidOperationException">The grammar is not embedded.</exception>
    private static XshdSyntaxDefinition ReadGrammar(string grammar)
    {
        string name = "Dbx.Tui.Highlighting." + grammar;
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The SQL highlighting grammar '{name}' is not embedded in the application.");
        using XmlReader reader = XmlReader.Create(stream);
        return HighlightingLoader.LoadXshd(reader);
    }

    /// <summary>A keyword list: its words in the colour of the given name.</summary>
    /// <param name="words">The words, lower case.</param>
    /// <param name="colour">The name of the colour the words take.</param>
    /// <returns>The element for the rule set.</returns>
    private static XshdKeywords WordList(IEnumerable<string> words, string colour)
    {
        var keywords = new XshdKeywords { ColorReference = new XshdReference<XshdColor>(null, colour) };
        foreach (string word in words)
        {
            keywords.Words.Add(word);
        }

        return keywords;
    }

    /// <summary>
    /// The rule for the built-in functions: a word of the list followed by an opening parenthesis (optional white space between), with the
    /// parenthesis itself not coloured. A column named like a function is not coloured.
    /// </summary>
    /// <param name="functions">The function names, lower case.</param>
    /// <returns>The element for the rule set.</returns>
    private static XshdRule FunctionRule(IEnumerable<string> functions)
    {
        string alternatives = string.Join("|", functions.Select(Regex.Escape));
        return new XshdRule
        {
            Regex = @"\b(?:" + alternatives + @")(?=\s*\()",
            ColorReference = new XshdReference<XshdColor>(null, "Function"),
        };
    }

    /// <summary>
    /// One exact span per tag in <see cref="DollarTags"/>, and one for <c>$$</c>. Each begins and ends with the same literal tag, in
    /// case-sensitive matching, and holds the placeholders only.
    /// </summary>
    /// <returns>The spans, in the order they must be placed before the generic dollar span.</returns>
    private static IEnumerable<XshdSpan> DollarTagSpans()
    {
        foreach (string tag in DollarTags.Prepend(string.Empty))
        {
            string literal = @"\$" + Regex.Escape(tag) + @"\$";
            yield return new XshdSpan
            {
                BeginRegex = @"(?<![\w$])(?-i:" + literal + ")",
                EndRegex = "(?-i:" + literal + ")",
                Multiline = true,
                SpanColorReference = new XshdReference<XshdColor>(null, "String"),
                RuleSetReference = new XshdReference<XshdRuleSet>(null, "Placeholders"),
            };
        }
    }
}
