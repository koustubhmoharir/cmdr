namespace Dbx.Core.Language;

/// <summary>What a reference defines in a statement.</summary>
public enum SqlReferenceKind
{
    /// <summary>A table or view, written <c>name</c>, <c>schema.name</c>, with an optional alias.</summary>
    Table,

    /// <summary>A subquery with an alias, <c>(…) alias</c>: the alias is a known name without columns.</summary>
    Subquery,

    /// <summary>A common table expression, <c>WITH name AS (…)</c>: a known name without columns.</summary>
    Cte,
}

/// <summary>
/// A name that a statement defines: a table reference, or a subquery or common table expression.
/// </summary>
/// <param name="Kind">What the reference is.</param>
/// <param name="Schema">The schema as written, or null when the name is not qualified (always null for a subquery or a CTE).</param>
/// <param name="Name">The table's name, the subquery's alias or the CTE's name, unquoted.</param>
/// <param name="Alias">The table reference's alias, unquoted, or null; always null for a subquery or a CTE.</param>
/// <param name="Start">The offset of the reference's first token (the subquery's opening parenthesis).</param>
public sealed record SqlReference(SqlReferenceKind Kind, string? Schema, string Name, string? Alias, int Start);

/// <summary>
/// The statement around a caret: its span in the text, the names it defines and the commas that continue a <c>FROM</c> list.
/// </summary>
/// <param name="Start">The offset where the statement starts (the text's start, after the previous <c>;</c> or <c>GO</c> line).</param>
/// <param name="End">The offset where the statement ends (the text's end, before the next <c>;</c> or <c>GO</c> line).</param>
/// <param name="References">The names the span defines, in text order.</param>
/// <param name="FromListCommas">The offsets of the commas that continue a <c>FROM</c> list, so that the next item is a table.</param>
public sealed record StatementAnalysis(int Start, int End, IReadOnlyList<SqlReference> References, IReadOnlySet<int> FromListCommas);

/// <summary>
/// The statement around a caret of query text, and the table references in it. There is no SQL parser: the analysis reads the code tokens
/// of <see cref="SqlScanner"/> and recognises the few shapes that name a table, an alias or a known name.
/// </summary>
/// <remarks>
/// <para>
/// <b>Span.</b> The statement is the text between the last <c>;</c> that ends at or before the caret and the first <c>;</c> that starts at or
/// after it. On SQL Server a line that holds only <c>GO</c> (case-insensitive, optionally followed by a number, surrounding white space
/// allowed) ends a statement too; a <c>GO</c> in PostgreSQL text is a word. A caret on a <c>GO</c> line is after it.
/// </para>
/// <para>
/// <b>References.</b> A table reference follows <c>FROM</c>, <c>JOIN</c>, <c>UPDATE</c> or <c>INTO</c>, or a comma of a <c>FROM</c> list at the
/// same parenthesis depth (the list ends at a keyword other than <c>AS</c> at that depth, at a <c>;</c>, or at the <c>)</c> that closes the
/// depth). It is <c>part(.part)*</c>, each part a word or a quoted name (with three or more parts the last two are the schema and the
/// name), then an optional <c>AS</c>, then an optional alias: a word that is not a keyword of the dialect, or a quoted name. A name followed
/// by a dot is not a reference (the caret is in it). <c>(…) [AS] alias</c> after a source defines the alias as a subquery; <c>WITH [RECURSIVE]
/// name [(cols)] AS (</c> and <c>, name AS (</c> at the WITH's depth define a CTE name. A <c>WITH (</c> is a table hint.
/// </para>
/// <para>
/// <b>Aliases.</b> A statement may hold several statements (SQL Server texts often have no semicolons), so a name may be defined more than
/// once; the definition nearest the caret wins, and when two are equally near, the earlier one.
/// </para>
/// </remarks>
public static class SqlStatement
{
    /// <summary>The keywords of SQL Server, compared ignoring case.</summary>
    private static readonly HashSet<string> SqlServerKeywords = new(SqlVocabulary.SqlServer.Keywords, StringComparer.OrdinalIgnoreCase);

    /// <summary>The keywords of Oracle, compared ignoring case.</summary>
    private static readonly HashSet<string> OracleKeywords = new(SqlVocabulary.Oracle.Keywords, StringComparer.OrdinalIgnoreCase);

    /// <summary>The keywords of PostgreSQL, compared ignoring case.</summary>
    private static readonly HashSet<string> PostgreSqlKeywords = new(SqlVocabulary.PostgreSql.Keywords, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The statement at a caret and the names it defines.
    /// </summary>
    /// <param name="text">The text, as the whole document.</param>
    /// <param name="caret">The caret offset, from 0 to the text's length.</param>
    /// <param name="dialect">The dialect whose rules apply.</param>
    /// <returns>The analysis.</returns>
    public static StatementAnalysis Analyze(string text, int caret, SqlDialectKind dialect)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegative(caret);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(caret, text.Length);

        return Analyze(text, SqlScanner.TokenList(text, dialect), caret, dialect);
    }

    /// <summary>The table references of the statement at a caret, in text order.</summary>
    /// <param name="text">The text, as the whole document.</param>
    /// <param name="caret">The caret offset, from 0 to the text's length.</param>
    /// <param name="dialect">The dialect whose rules apply.</param>
    /// <returns>The references.</returns>
    public static IReadOnlyList<SqlReference> ReferencesAt(string text, int caret, SqlDialectKind dialect) => Analyze(text, caret, dialect).References;

    /// <summary>The analysis of a text whose tokens are already known.</summary>
    /// <param name="text">The text.</param>
    /// <param name="tokens">The code tokens of <paramref name="text"/>, as <see cref="SqlScanner.Tokens"/> gives them.</param>
    /// <param name="caret">The caret offset.</param>
    /// <param name="dialect">The dialect whose rules apply.</param>
    /// <returns>The analysis.</returns>
    internal static StatementAnalysis Analyze(string text, IReadOnlyList<SqlToken> tokens, int caret, SqlDialectKind dialect)
    {
        (int start, int end) = Span(text, tokens, caret, dialect);

        var span = new List<SqlToken>();
        foreach (SqlToken token in tokens)
        {
            if (token.Start >= start && token.End <= end)
            {
                span.Add(token);
            }
        }

        var walk = new Walk(span, dialect switch
        {
            SqlDialectKind.SqlServer => SqlServerKeywords,
            SqlDialectKind.Oracle => OracleKeywords,
            _ => PostgreSqlKeywords,
        });
        walk.Run();
        return new StatementAnalysis(start, end, walk.References, walk.FromListCommas);
    }

    /// <summary>The span of the statement around a caret.</summary>
    /// <param name="text">The text.</param>
    /// <param name="tokens">The code tokens of the text.</param>
    /// <param name="caret">The caret offset.</param>
    /// <param name="dialect">The dialect whose rules apply.</param>
    /// <returns>The start and the end offsets.</returns>
    private static (int Start, int End) Span(string text, IReadOnlyList<SqlToken> tokens, int caret, SqlDialectKind dialect)
    {
        int start = 0;
        int end = text.Length;
        foreach (SqlToken token in tokens)
        {
            if (token.Kind != SqlTokenKind.Semicolon)
            {
                continue;
            }

            if (token.End <= caret)
            {
                start = Math.Max(start, token.End);
            }
            else if (token.Start >= caret)
            {
                end = Math.Min(end, token.Start);
            }
        }

        if (dialect == SqlDialectKind.SqlServer)
        {
            foreach ((int lineStart, int lineEnd) in GoLines(text, tokens))
            {
                if (lineEnd <= caret)
                {
                    start = Math.Max(start, lineEnd);
                }
                else if (lineStart >= caret)
                {
                    end = Math.Min(end, lineStart);
                }
            }
        }

        return (start, end);
    }

    /// <summary>The lines of a text that hold only <c>GO</c>, optionally followed by a number, with white space around.</summary>
    /// <param name="text">The text.</param>
    /// <param name="tokens">The code tokens of the text.</param>
    /// <returns>The start of each such line and the offset of its line break (or the text's end).</returns>
    private static List<(int Start, int End)> GoLines(string text, IReadOnlyList<SqlToken> tokens)
    {
        var lines = new List<(int Start, int End)>();
        for (int i = 0; i < tokens.Count; i++)
        {
            SqlToken go = tokens[i];
            if (go.Kind != SqlTokenKind.Word || !string.Equals(go.Value, "GO", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int lineStart = go.Start == 0 ? 0 : text.LastIndexOf('\n', go.Start - 1) + 1;
            int newline = text.IndexOf('\n', go.End);
            int lineEnd = newline < 0 ? text.Length : newline;

            int last = go.End;
            int k = i + 1;
            if (k < tokens.Count && tokens[k].Start < lineEnd)
            {
                if (tokens[k].Kind != SqlTokenKind.Other || !tokens[k].Value.All(char.IsAsciiDigit))
                {
                    continue;
                }

                last = tokens[k].End;
                k++;
            }

            if ((k < tokens.Count && tokens[k].Start < lineEnd) || (i > 0 && tokens[i - 1].End > lineStart))
            {
                continue;
            }

            if (IsBlank(text, lineStart, go.Start) && IsBlank(text, last, lineEnd))
            {
                lines.Add((lineStart, lineEnd));
            }
        }

        return lines;
    }

    /// <summary>Whether the characters from <paramref name="from"/> to <paramref name="to"/> are all white space.</summary>
    /// <param name="text">The text.</param>
    /// <param name="from">The first offset.</param>
    /// <param name="to">The offset after the last one.</param>
    /// <returns>True when there is no other character between.</returns>
    private static bool IsBlank(string text, int from, int to)
    {
        for (int p = from; p < to; p++)
        {
            if (!char.IsWhiteSpace(text[p]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The walk over the tokens of a span: finds the references and the list commas.</summary>
    private sealed class Walk
    {
        /// <summary>The kind of a list that is open: a <c>FROM</c> list of tables, or a <c>WITH</c> list of CTEs.</summary>
        /// <param name="Depth">The parenthesis depth of the list.</param>
        /// <param name="Cte">True for a CTE list.</param>
        private readonly record struct OpenList(int Depth, bool Cte);

        /// <summary>An open parenthesis: its index in the span, its offset, and whether it opens a subquery source.</summary>
        /// <param name="Index">The index in the span.</param>
        /// <param name="Start">The offset of the parenthesis.</param>
        /// <param name="Subquery">Whether it opens a subquery that may be followed by an alias.</param>
        private readonly record struct OpenParen(int Index, int Start, bool Subquery);

        private readonly List<SqlToken> span;
        private readonly HashSet<string> keywords;
        private readonly List<OpenList> lists = [];
        private readonly List<OpenParen> parens = [];
        private readonly HashSet<int> subqueryOpens = [];

        /// <summary>Creates the walk.</summary>
        /// <param name="span">The tokens of the statement.</param>
        /// <param name="keywords">The keywords of the dialect, compared ignoring case.</param>
        public Walk(List<SqlToken> span, HashSet<string> keywords)
        {
            this.span = span;
            this.keywords = keywords;
        }

        /// <summary>The references found, in text order.</summary>
        public List<SqlReference> References { get; } = [];

        /// <summary>The offsets of the commas that continue a <c>FROM</c> list.</summary>
        public HashSet<int> FromListCommas { get; } = [];

        /// <summary>Reads every token of the span.</summary>
        public void Run()
        {
            for (int i = 0; i < span.Count; i++)
            {
                SqlToken token = span[i];
                int depth = parens.Count;
                switch (token.Kind)
                {
                    case SqlTokenKind.OpenParen:
                        parens.Add(new OpenParen(i, token.Start, subqueryOpens.Contains(i)));
                        break;

                    case SqlTokenKind.CloseParen:
                        if (parens.Count > 0)
                        {
                            OpenParen open = parens[^1];
                            parens.RemoveAt(parens.Count - 1);
                            PopLists(parens.Count);
                            if (open.Subquery)
                            {
                                AddSubqueryAlias(i + 1, open.Start);
                            }
                        }

                        break;

                    case SqlTokenKind.Comma:
                        if (lists.Count > 0 && lists[^1].Depth == depth)
                        {
                            if (lists[^1].Cte)
                            {
                                ParseCte(i + 1);
                            }
                            else
                            {
                                FromListCommas.Add(token.Start);
                                ParseSource(i + 1);
                            }
                        }

                        break;

                    case SqlTokenKind.Word:
                        KeywordAt(i, depth);
                        break;
                }
            }
        }

        /// <summary>Handles a word at an index: a keyword ends the lists at its depth, and some keywords start a reference.</summary>
        /// <param name="i">The index of the word.</param>
        /// <param name="depth">The parenthesis depth of the word.</param>
        private void KeywordAt(int i, int depth)
        {
            string word = span[i].Value;
            if (!keywords.Contains(word) || string.Equals(word, "AS", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            // The RECURSIVE of WITH RECURSIVE starts the CTE list; it does not end it.
            if (string.Equals(word, "RECURSIVE", StringComparison.OrdinalIgnoreCase) && i > 0 && IsWord(span[i - 1], "WITH"))
            {
                return;
            }

            if (string.Equals(word, "WITH", StringComparison.OrdinalIgnoreCase) && i + 1 < span.Count && span[i + 1].Kind == SqlTokenKind.OpenParen)
            {
                return;
            }

            PopLists(depth, popAtDepth: true);
            switch (word.ToUpperInvariant())
            {
                case "FROM":
                    lists.Add(new OpenList(depth, Cte: false));
                    ParseSource(i + 1);
                    break;

                case "JOIN" or "UPDATE" or "INTO":
                    ParseSource(i + 1);
                    break;

                case "WITH":
                    lists.Add(new OpenList(depth, Cte: true));
                    ParseCte(IsWord(span.ElementAtOrDefault(i + 1), "RECURSIVE") ? i + 2 : i + 1);
                    break;
            }
        }

        /// <summary>
        /// Removes the open lists below a depth, or, with <paramref name="popAtDepth"/>, the lists at exactly that depth (a keyword ends them).
        /// </summary>
        /// <param name="depth">The depth.</param>
        /// <param name="popAtDepth">Whether the lists at the depth are removed rather than those deeper than it.</param>
        private void PopLists(int depth, bool popAtDepth = false)
        {
            while (lists.Count > 0 && (popAtDepth ? lists[^1].Depth == depth : lists[^1].Depth > depth))
            {
                lists.RemoveAt(lists.Count - 1);
            }
        }

        /// <summary>Reads the source that follows <c>FROM</c>, <c>JOIN</c>, <c>UPDATE</c>, <c>INTO</c> or a list comma.</summary>
        /// <param name="j">The index of the first token of the source.</param>
        private void ParseSource(int j)
        {
            if (j >= span.Count)
            {
                return;
            }

            SqlToken first = span[j];
            if (first.Kind == SqlTokenKind.OpenParen)
            {
                subqueryOpens.Add(j);
                return;
            }

            if (IsWord(first, "LATERAL") && j + 1 < span.Count && span[j + 1].Kind == SqlTokenKind.OpenParen)
            {
                subqueryOpens.Add(j + 1);
                return;
            }

            if (!IsName(first))
            {
                return;
            }

            var parts = new List<SqlToken> { first };
            int last = j;
            while (last + 2 < span.Count && span[last + 1].Kind == SqlTokenKind.Dot && IsNamePart(span[last + 2]))
            {
                parts.Add(span[last + 2]);
                last += 2;
            }

            // A dot after the name means the name is still being typed (the caret is after the dot), so it is not a reference.
            if (last + 1 < span.Count && span[last + 1].Kind == SqlTokenKind.Dot)
            {
                return;
            }

            string? alias = ReadAlias(last + 1);
            string? schema = parts.Count >= 2 ? parts[^2].Value : null;
            References.Add(new SqlReference(SqlReferenceKind.Table, schema, parts[^1].Value, alias, first.Start));
        }

        /// <summary>Reads the alias of a closing parenthesis that closes a subquery source, which defines the alias as a known name.</summary>
        /// <param name="j">The index of the token after the parenthesis.</param>
        /// <param name="start">The offset of the opening parenthesis.</param>
        private void AddSubqueryAlias(int j, int start)
        {
            string? alias = ReadAlias(j);
            if (alias is not null)
            {
                References.Add(new SqlReference(SqlReferenceKind.Subquery, null, alias, null, start));
            }
        }

        /// <summary>Reads a CTE definition <c>name [(cols)] AS (</c> at an index.</summary>
        /// <param name="j">The index of the CTE's name.</param>
        private void ParseCte(int j)
        {
            if (j >= span.Count || !IsName(span[j]))
            {
                return;
            }

            SqlToken name = span[j];
            int k = j + 1;
            if (k < span.Count && span[k].Kind == SqlTokenKind.OpenParen)
            {
                int close = MatchingClose(k);
                if (close < 0)
                {
                    return;
                }

                k = close + 1;
            }

            if (k + 1 < span.Count && IsWord(span[k], "AS") && span[k + 1].Kind == SqlTokenKind.OpenParen)
            {
                References.Add(new SqlReference(SqlReferenceKind.Cte, null, name.Value, null, name.Start));
            }
        }

        /// <summary>Reads an optional <c>AS</c> and an alias at an index.</summary>
        /// <param name="j">The index after the name or the parenthesis.</param>
        /// <returns>The alias, unquoted, or null.</returns>
        private string? ReadAlias(int j)
        {
            if (j < span.Count && IsWord(span[j], "AS"))
            {
                j++;
            }

            return j < span.Count && IsName(span[j]) ? span[j].Value : null;
        }

        /// <summary>The index of the parenthesis that closes the one at an index, or -1.</summary>
        /// <param name="open">The index of the opening parenthesis.</param>
        /// <returns>The index of the closing one.</returns>
        private int MatchingClose(int open)
        {
            int depth = 0;
            for (int j = open; j < span.Count; j++)
            {
                if (span[j].Kind == SqlTokenKind.OpenParen)
                {
                    depth++;
                }
                else if (span[j].Kind == SqlTokenKind.CloseParen && --depth == 0)
                {
                    return j;
                }
            }

            return -1;
        }

        /// <summary>Whether a token is a word that is not a keyword, or a quoted name: a name that can start a reference.</summary>
        /// <param name="token">The token.</param>
        /// <returns>True for a name.</returns>
        private bool IsName(SqlToken token) => token.Kind == SqlTokenKind.QuotedName || (token.Kind == SqlTokenKind.Word && !keywords.Contains(token.Value));

        /// <summary>Whether a token can be a later part of a qualified name: a word (keyword or not) or a quoted name.</summary>
        /// <param name="token">The token.</param>
        /// <returns>True for a name part.</returns>
        private static bool IsNamePart(SqlToken token) => token.Kind is SqlTokenKind.Word or SqlTokenKind.QuotedName;

        /// <summary>Whether a token is the unquoted word, ignoring case.</summary>
        /// <param name="token">The token; may be null.</param>
        /// <param name="word">The word.</param>
        /// <returns>True when the token is that word.</returns>
        private static bool IsWord(SqlToken? token, string word) =>
            token is { Kind: SqlTokenKind.Word } t && string.Equals(t.Value, word, StringComparison.OrdinalIgnoreCase);
    }
}
