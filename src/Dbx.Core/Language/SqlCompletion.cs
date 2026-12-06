using Dbx.Core.Schema;
using Dbx.Core.Templates;

namespace Dbx.Core.Language;

/// <summary>What an item of a completion is: a word of the dialect, a placeholder's name, or a name of the schema.</summary>
public enum CompletionItemKind
{
    /// <summary>A keyword of the dialect (and <c>now</c>, <c>true</c>, <c>false</c> after <c>{{^</c>).</summary>
    Keyword,

    /// <summary>A built-in function of the dialect.</summary>
    Function,

    /// <summary>A type name of the dialect.</summary>
    Type,

    /// <summary>A connection variable, after <c>{{.</c>.</summary>
    Variable,

    /// <summary>A parameter the text uses, after <c>{{@</c>.</summary>
    Parameter,

    /// <summary>A schema of the database.</summary>
    Schema,

    /// <summary>A table.</summary>
    Table,

    /// <summary>A view.</summary>
    View,

    /// <summary>A column of a table or view the statement uses.</summary>
    Column,

    /// <summary>An alias or a subquery's alias defined in the statement.</summary>
    Alias,

    /// <summary>A routine (a function or a procedure) of a schema.</summary>
    Routine,
}

/// <summary>One item of a completion: the text to insert (already quoted or cased as it is inserted) and what it is.</summary>
/// <param name="Text">The text to insert.</param>
/// <param name="Kind">What the item is.</param>
public sealed record CompletionItem(string Text, CompletionItemKind Kind);

/// <summary>
/// What the editor offers at a caret of query text: the range that an item replaces, the items, and whether the popup opens by itself.
/// </summary>
/// <param name="Start">The offset where the replaced range starts: the word before the caret, or the name after a placeholder sigil.</param>
/// <param name="Length">The length of the replaced range, up to the caret. May be zero.</param>
/// <param name="Items">The items, in display order, never empty.</param>
/// <param name="OpensAutomatically">Whether the popup opens by itself: in a placeholder always, in code once two letters are typed.</param>
public sealed record CompletionResult(int Start, int Length, IReadOnlyList<CompletionItem> Items, bool OpensAutomatically);

/// <summary>
/// The completion offered at a caret of query text (Dbx.Core, pure: no Terminal.Gui). Two contexts: a template placeholder, and code.
/// </summary>
/// <remarks>
/// <para>
/// <b>Placeholder context</b> comes first, whatever the lexical state, because placeholders work inside strings and comments too. The
/// caret is in it when the nearest <c>{{</c> on its line that is not written <c>\{{</c> has no <c>}}</c> between it and the caret. The
/// text after <c>{{</c> is a sigil and a name: <c>.</c>, <c>.#</c> and <c>.^</c> offer the connection's variables (kind
/// <see cref="CompletionItemKind.Variable"/>); <c>@</c> offers the parameter names used elsewhere in the text as <c>{{@name</c> (the one
/// at the caret excluded; kind <see cref="CompletionItemKind.Parameter"/>); <c>^</c> offers <c>now</c>, <c>true</c> and <c>false</c> (kind
/// <see cref="CompletionItemKind.Keyword"/>). A bare <c>{{</c>, <c>{{#</c> and a name with a character other than a letter, digit or
/// underscore offer nothing, and inside a placeholder the code context is never used. The popup is wanted in a placeholder as soon as the
/// sigil is typed, so <see cref="CompletionResult.OpensAutomatically"/> is always true there.
/// </para>
/// <para>
/// <b>Code context</b>: the scanner's state at the caret is code, and the caret ends a word (letters, digits and underscores, not starting
/// with a digit, with no word character after the caret). Without a schema the items are the dialect's keywords, functions and types that
/// start with the word, ignoring case, upper case when the word has letters and all of them are upper case, else lower case. A word in
/// several lists is one item: a keyword, else a function, else a type. The popup opens by itself at two or more letters. An empty word offers nothing.
/// </para>
/// <para>
/// <b>With a schema</b>, in code, the context is chosen by the tokens around the caret. <i>Member</i>: the word (possibly empty) follows a
/// dot that follows a name <c>x</c>. <c>x</c> resolves to the columns of the statement's reference that defines it (an alias, or a table
/// written by name), when that object's columns are loaded; else to the tables, views and routines of the schema <c>x</c>; else nothing. A
/// name that defines a subquery or a CTE has no columns. A name two dots back (<c>a.b.</c>) offers nothing. The popup always opens by
/// itself. <i>Table</i>: the token before the word is <c>FROM</c>, <c>JOIN</c>, <c>UPDATE</c>, <c>INTO</c>, or a comma of a <c>FROM</c> list;
/// the items are the tables and views of the search path and the schema names. It opens by itself at two letters, and an empty word is
/// offered. <i>Elsewhere</i>: the vocabulary, the loaded columns of the statement's references, the aliases the statement defines, the
/// tables and views of the search path, and the schema names; an empty word offers nothing.
/// </para>
/// <para>
/// Items are sorted by their unquoted name in lower case, then ordinally, then by kind, and are distinct by text and kind. Schema
/// names are quoted with the dialect's <see cref="ISqlDialect.QuoteIdentifier"/> when they need it: not a plain word, a keyword of the
/// dialect, or (PostgreSQL) containing an upper-case letter. The word is matched against the unquoted name.
/// </para>
/// <para>
/// Nothing is offered when there are no items, or when the only item equals the typed word ignoring case.
/// </para>
/// </remarks>
public static class SqlCompletion
{
    /// <summary>The words that the placeholder context offers after the <c>^</c> sigil.</summary>
    private static readonly string[] KeywordPlaceholders = ["now", "true", "false"];

    /// <summary>The SQL Server keywords, compared ignoring case, for quoting.</summary>
    private static readonly HashSet<string> SqlServerKeywordSet = new(SqlVocabulary.SqlServer.Keywords, StringComparer.OrdinalIgnoreCase);

    /// <summary>The PostgreSQL keywords, compared ignoring case, for quoting.</summary>
    private static readonly HashSet<string> PostgreSqlKeywordSet = new(SqlVocabulary.PostgreSql.Keywords, StringComparer.OrdinalIgnoreCase);

    /// <summary>A candidate item before the word filter: the text to insert, the name it is matched by, and its kind.</summary>
    /// <param name="Text">The text to insert, or null for a name of the schema, which is quoted as it needs once it passes the filter.</param>
    /// <param name="Name">The unquoted name, which the typed word is matched against.</param>
    /// <param name="Kind">The kind.</param>
    private readonly record struct Candidate(string? Text, string Name, CompletionItemKind Kind);

    /// <summary>
    /// The completion at a caret, or null when nothing applies.
    /// </summary>
    /// <param name="text">The text of the editor, as the whole document.</param>
    /// <param name="caret">The caret offset, from 0 to the text's length.</param>
    /// <param name="vocabulary">The vocabulary of the dialect: <see cref="SqlVocabulary.SqlServer"/> or <see cref="SqlVocabulary.PostgreSql"/>.</param>
    /// <param name="variables">The connection's variable names, for <c>{{.key}}</c>.</param>
    /// <param name="schema">The schema of the connection, or null: without it the completion offers the vocabulary only.</param>
    /// <returns>The completion, or null.</returns>
    public static CompletionResult? Complete(
        string text,
        int caret,
        SqlVocabulary vocabulary,
        IReadOnlyCollection<string> variables,
        ISchemaInfo? schema = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(vocabulary);
        ArgumentNullException.ThrowIfNull(variables);
        ArgumentOutOfRangeException.ThrowIfNegative(caret);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(caret, text.Length);

        int open = FindOpenPlaceholder(text, caret);
        if (open >= 0)
        {
            return CompletePlaceholder(text, caret, open, variables);
        }

        return CompleteCode(text, caret, vocabulary, schema);
    }

    /// <summary>
    /// The columns of the objects that the statement at a caret references and whose columns are not loaded yet, distinct, in text order.
    /// A name that is not in the schema is never returned. Unlike <see cref="Complete"/>, it does not depend on the lexical state at the caret.
    /// </summary>
    /// <param name="text">The text of the editor, as the whole document.</param>
    /// <param name="caret">The caret offset, from 0 to the text's length.</param>
    /// <param name="dialect">The dialect whose rules apply.</param>
    /// <param name="schema">The schema of the connection.</param>
    /// <returns>The objects whose columns should be loaded.</returns>
    public static IReadOnlyList<SchemaObject> ColumnsWanted(string text, int caret, SqlDialectKind dialect, ISchemaInfo schema)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentOutOfRangeException.ThrowIfNegative(caret);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(caret, text.Length);

        var wanted = new List<SchemaObject>();
        foreach (SqlReference reference in SqlStatement.ReferencesAt(text, caret, dialect))
        {
            if (reference.Kind != SqlReferenceKind.Table)
            {
                continue;
            }

            SchemaObject? obj = ResolveReference(reference, schema);
            if (obj is not null && schema.ColumnsOf(obj) is null && !wanted.Contains(obj))
            {
                wanted.Add(obj);
            }
        }

        return wanted;
    }

    /// <summary>
    /// The position of the <c>{{</c> that the caret is in, on the caret's line: the nearest one not written <c>\{{</c>, when no <c>}}</c> lies
    /// between it and the caret.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="caret">The caret offset.</param>
    /// <returns>The offset of the <c>{{</c>, or -1 when the caret is in no open placeholder.</returns>
    private static int FindOpenPlaceholder(string text, int caret)
    {
        int lineStart = caret > 0 ? text.LastIndexOf('\n', caret - 1) + 1 : 0;

        // Scanning back from the caret: a closing "}}" first means the placeholders before it are closed.
        for (int p = caret - 2; p >= lineStart; p--)
        {
            if (text[p] == '}' && text[p + 1] == '}')
            {
                return -1;
            }

            if (text[p] == '{' && text[p + 1] == '{' && (p == 0 || text[p - 1] != '\\'))
            {
                return p;
            }
        }

        return -1;
    }

    /// <summary>The completion in a placeholder whose <c>{{</c> is at <paramref name="open"/>.</summary>
    /// <param name="text">The text.</param>
    /// <param name="caret">The caret offset.</param>
    /// <param name="open">The offset of the open <c>{{</c>.</param>
    /// <param name="variables">The connection's variable names.</param>
    /// <returns>The completion, or null.</returns>
    private static CompletionResult? CompletePlaceholder(string text, int caret, int open, IReadOnlyCollection<string> variables)
    {
        int bodyStart = open + 2;
        string body = text.Substring(bodyStart, caret - bodyStart);

        string sigil;
        if (body.StartsWith(".#", StringComparison.Ordinal) || body.StartsWith(".^", StringComparison.Ordinal))
        {
            sigil = body[..2];
        }
        else if (body.Length > 0 && (body[0] == '.' || body[0] == '@' || body[0] == '^'))
        {
            sigil = body[..1];
        }
        else
        {
            return null;
        }

        string name = body[sigil.Length..];
        if (name.Any(c => !SqlScanner.IsWordChar(c)))
        {
            return null;
        }

        List<CompletionItem> items;
        switch (sigil)
        {
            case "." or ".#" or ".^":
                items = Finish(variables.Select(v => new Candidate(v, v, CompletionItemKind.Variable)), name);
                break;
            case "@":
                items = Finish(ParameterNames(text, open).Select(p => new Candidate(p, p, CompletionItemKind.Parameter)), name);
                break;
            default:
                // The keyword placeholders keep their order.
                items = KeywordPlaceholders
                    .Where(c => c.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                    .Select(c => new CompletionItem(c, CompletionItemKind.Keyword))
                    .ToList();
                break;
        }

        return Offer(bodyStart + sigil.Length, name.Length, items, name, opensAutomatically: true);
    }

    /// <summary>
    /// The parameter names used as <c>{{@name</c> in the text, except the placeholder that starts at <paramref name="exclude"/>. A form
    /// written <c>\{{@name</c> is not a use.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="exclude">The offset of the <c>{{</c> of the placeholder being completed, which is not counted.</param>
    /// <returns>The names, in text order, with repeats.</returns>
    private static List<string> ParameterNames(string text, int exclude)
    {
        var names = new List<string>();
        for (int p = 0; p + 3 < text.Length; p++)
        {
            if (p == exclude || text[p] != '{' || text[p + 1] != '{' || text[p + 2] != '@')
            {
                continue;
            }

            if (p > 0 && text[p - 1] == '\\')
            {
                continue;
            }

            int end = p + 3;
            while (end < text.Length && SqlScanner.IsWordChar(text[end]))
            {
                end++;
            }

            if (end > p + 3)
            {
                names.Add(text.Substring(p + 3, end - p - 3));
            }
        }

        return names;
    }

    /// <summary>The completion in code, at a caret that ends a word or follows a dot.</summary>
    /// <param name="text">The text.</param>
    /// <param name="caret">The caret offset.</param>
    /// <param name="vocabulary">The vocabulary of the dialect, whose lexical rules apply.</param>
    /// <param name="schema">The schema, or null.</param>
    /// <returns>The completion, or null.</returns>
    private static CompletionResult? CompleteCode(string text, int caret, SqlVocabulary vocabulary, ISchemaInfo? schema)
    {
        SqlDialectKind dialect = vocabulary.Dialect;
        if (SqlScanner.StateAt(text, caret, dialect) != SqlLexicalState.Code)
        {
            return null;
        }

        int start = caret;
        while (start > 0 && SqlScanner.IsWordChar(text[start - 1]))
        {
            start--;
        }

        string word = text.Substring(start, caret - start);
        if (word.Length > 0 && char.IsDigit(word[0]))
        {
            return null;
        }

        if (caret < text.Length && SqlScanner.IsWordChar(text[caret]))
        {
            return null;
        }

        // A word after one of these is not where a keyword goes: a variable (@v, @@v), a temporary table (#t, ##t) or a positional
        // parameter ($1).
        if (start > 0 && text[start - 1] is '@' or '#' or '$')
        {
            return null;
        }

        bool afterDot = start > 0 && text[start - 1] == '.';
        if (schema is null)
        {
            // A word after a dot is a member, which needs a schema.
            if (afterDot || word.Length == 0)
            {
                return null;
            }

            return CompleteVocabulary(caret, start, word, vocabulary);
        }

        var tokens = SqlScanner.TokenList(text, dialect);
        if (afterDot)
        {
            return CompleteMember(text, caret, start, word, vocabulary, schema, tokens);
        }

        StatementAnalysis analysis = SqlStatement.Analyze(text, tokens, caret, dialect);
        if (IsTableContext(tokens, start, analysis))
        {
            return Offer(start, caret - start, Finish(SearchPathObjects(schema, vocabulary).Concat(SchemaNames(schema, vocabulary)), word, vocabulary), word, word.Length >= 2);
        }

        if (word.Length == 0)
        {
            return null;
        }

        var candidates = Vocabulary(vocabulary, word).ToList();
        foreach (SqlReference reference in analysis.References)
        {
            if (reference.Kind == SqlReferenceKind.Table && ResolveReference(reference, schema) is { } obj && schema.ColumnsOf(obj) is { } columns)
            {
                candidates.AddRange(columns.Select(c => Column(c, vocabulary)));
            }

            string? alias = reference.Kind switch
            {
                SqlReferenceKind.Table => reference.Alias,
                SqlReferenceKind.Subquery => reference.Name,
                _ => null,
            };
            if (alias is not null)
            {
                candidates.Add(new Candidate(null, alias, CompletionItemKind.Alias));
            }
        }

        candidates.AddRange(SearchPathObjects(schema, vocabulary));
        candidates.AddRange(SchemaNames(schema, vocabulary));
        return Offer(start, caret - start, Finish(candidates, word, vocabulary), word, word.Length >= 2);
    }

    /// <summary>The completion of the keywords, functions and types, without a schema.</summary>
    /// <param name="caret">The caret offset.</param>
    /// <param name="start">The start of the word.</param>
    /// <param name="word">The typed word.</param>
    /// <param name="vocabulary">The vocabulary.</param>
    /// <returns>The completion, or null.</returns>
    private static CompletionResult? CompleteVocabulary(int caret, int start, string word, SqlVocabulary vocabulary)
    {
        List<CompletionItem> items = Order(Vocabulary(vocabulary, word));
        return Offer(start, caret - start, items, word, word.Length >= 2);
    }

    /// <summary>
    /// The completion after <c>x.</c>: the columns of the reference that defines <c>x</c>, or the contents of the schema <c>x</c>.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="caret">The caret offset.</param>
    /// <param name="start">The start of the typed word.</param>
    /// <param name="word">The typed word.</param>
    /// <param name="vocabulary">The vocabulary.</param>
    /// <param name="schema">The schema.</param>
    /// <param name="tokens">The code tokens of the text.</param>
    /// <returns>The completion, or null.</returns>
    private static CompletionResult? CompleteMember(
        string text,
        int caret,
        int start,
        string word,
        SqlVocabulary vocabulary,
        ISchemaInfo schema,
        IReadOnlyList<SqlToken> tokens)
    {
        int dot = start - 1;
        int xIndex = LastEndingAtOrBefore(tokens, dot);
        if (xIndex < 0)
        {
            return null;
        }

        SqlToken x = tokens[xIndex];
        if (x.End != dot || x.Kind is not (SqlTokenKind.Word or SqlTokenKind.QuotedName))
        {
            return null;
        }

        // a.b. is a member of a member, which is not offered.
        if (xIndex > 0 && tokens[xIndex - 1].Kind == SqlTokenKind.Dot && tokens[xIndex - 1].End == x.Start)
        {
            return null;
        }

        StatementAnalysis analysis = SqlStatement.Analyze(text, tokens, caret, vocabulary.Dialect);
        SqlReference? defined = analysis.References
            .Where(r => string.Equals(DefinedName(r), x.Value, StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => Math.Abs(r.Start - caret))
            .ThenBy(r => r.Start)
            .FirstOrDefault();

        List<Candidate> candidates;
        if (defined is not null)
        {
            // A subquery or a CTE is a known name without columns: nothing is offered for it.
            if (defined.Kind != SqlReferenceKind.Table)
            {
                return null;
            }

            SchemaObject? obj = ResolveReference(defined, schema);
            IReadOnlyList<SchemaColumn>? columns = obj is null ? null : schema.ColumnsOf(obj);
            if (columns is null)
            {
                return null;
            }

            candidates = columns.Select(c => Column(c, vocabulary)).ToList();
        }
        else
        {
            string? schemaName = schema.SchemaNamed(x.Value);
            if (schemaName is null)
            {
                return null;
            }

            candidates = ObjectsIn(schema, schemaName, vocabulary).ToList();
            candidates.AddRange(schema.RoutinesIn(schemaName).Select(r => new Candidate(null, r.Name, CompletionItemKind.Routine)));
        }

        return Offer(start, caret - start, Finish(candidates, word, vocabulary), word, opensAutomatically: true);
    }

    /// <summary>Whether the token before a word makes it a table: <c>FROM</c>, <c>JOIN</c>, <c>UPDATE</c>, <c>INTO</c>, or a comma of a <c>FROM</c> list.</summary>
    /// <param name="tokens">The code tokens.</param>
    /// <param name="start">The start of the word.</param>
    /// <param name="analysis">The statement analysis, which knows the commas of a <c>FROM</c> list.</param>
    /// <returns>True for a table position.</returns>
    private static bool IsTableContext(IReadOnlyList<SqlToken> tokens, int start, StatementAnalysis analysis)
    {
        int previous = LastEndingAtOrBefore(tokens, start);
        if (previous < 0)
        {
            return false;
        }

        SqlToken token = tokens[previous];
        if (token.Kind == SqlTokenKind.Word)
        {
            return token.Value.ToUpperInvariant() is "FROM" or "JOIN" or "UPDATE" or "INTO";
        }

        return token.Kind == SqlTokenKind.Comma && analysis.FromListCommas.Contains(token.Start);
    }

    /// <summary>The index of the last token that ends at or before an offset, or -1.</summary>
    /// <param name="tokens">The tokens, in text order.</param>
    /// <param name="offset">The offset.</param>
    /// <returns>The index.</returns>
    private static int LastEndingAtOrBefore(IReadOnlyList<SqlToken> tokens, int offset)
    {
        int low = 0;
        int high = tokens.Count - 1;
        int found = -1;
        while (low <= high)
        {
            int mid = (low + high) / 2;
            if (tokens[mid].End <= offset)
            {
                found = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return found;
    }

    /// <summary>The name a reference defines: its alias when it has one, else its name.</summary>
    /// <param name="reference">The reference.</param>
    /// <returns>The name.</returns>
    private static string DefinedName(SqlReference reference) => reference.Alias ?? reference.Name;

    /// <summary>The object that a table reference names: by its schema when written, else through the search path; or null.</summary>
    /// <param name="reference">The reference.</param>
    /// <param name="schema">The schema.</param>
    /// <returns>The object, or null when it is not in the schema.</returns>
    private static SchemaObject? ResolveReference(SqlReference reference, ISchemaInfo schema) =>
        reference.Schema is null ? schema.ResolveObject(reference.Name) : schema.FindObject(reference.Schema, reference.Name);

    /// <summary>The vocabulary's words that start with a word, as candidates whose text is cased as the typed word is.</summary>
    /// <param name="vocabulary">The vocabulary.</param>
    /// <param name="word">The typed word.</param>
    /// <returns>The candidates, unfiltered by the word's first letters but cased by it.</returns>
    private static IEnumerable<Candidate> Vocabulary(SqlVocabulary vocabulary, string word)
    {
        bool upper = word.Any(char.IsLetter) && word.Where(char.IsLetter).All(char.IsUpper);
        return vocabulary.Keywords.Select(w => new Candidate(Case(w, upper), w, CompletionItemKind.Keyword))
            .Concat(vocabulary.Functions.Select(w => new Candidate(Case(w, upper), w, CompletionItemKind.Function)))
            .Concat(vocabulary.Types.Select(w => new Candidate(Case(w, upper), w, CompletionItemKind.Type)))
            .Where(c => c.Name.StartsWith(word, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(c => c.Name, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A word cased as the typed word is: upper case when the typed word is upper case, else lower case.</summary>
    /// <param name="word">The vocabulary word, lower case.</param>
    /// <param name="upper">Whether the typed word is upper case.</param>
    /// <returns>The cased word.</returns>
    private static string Case(string word, bool upper) => upper ? word.ToUpperInvariant() : word.ToLowerInvariant();

    /// <summary>The candidate for a column.</summary>
    /// <param name="column">The column.</param>
    /// <param name="vocabulary">The vocabulary, which decides the quoting.</param>
    /// <returns>The candidate.</returns>
    private static Candidate Column(SchemaColumn column, SqlVocabulary vocabulary) =>
        new(null, column.Name, CompletionItemKind.Column);

    /// <summary>The candidates for the tables and views of a schema.</summary>
    /// <param name="schema">The schema.</param>
    /// <param name="schemaName">The schema's name as the database spells it.</param>
    /// <param name="vocabulary">The vocabulary, which decides the quoting.</param>
    /// <returns>The candidates.</returns>
    private static IEnumerable<Candidate> ObjectsIn(ISchemaInfo schema, string schemaName, SqlVocabulary vocabulary) =>
        schema.ObjectsIn(schemaName).Select(o => new Candidate(null, o.Name, ObjectKind(o)));

    /// <summary>The candidates for the tables and views of the search path's schemas.</summary>
    /// <param name="schema">The schema.</param>
    /// <param name="vocabulary">The vocabulary, which decides the quoting.</param>
    /// <returns>The candidates.</returns>
    private static IEnumerable<Candidate> SearchPathObjects(ISchemaInfo schema, SqlVocabulary vocabulary) =>
        schema.SearchPath.Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(s => ObjectsIn(schema, s, vocabulary));

    /// <summary>The candidates for the schemas of the database.</summary>
    /// <param name="schema">The schema.</param>
    /// <param name="vocabulary">The vocabulary, which decides the quoting.</param>
    /// <returns>The candidates.</returns>
    private static IEnumerable<Candidate> SchemaNames(ISchemaInfo schema, SqlVocabulary vocabulary) =>
        schema.Schemas.Select(s => new Candidate(null, s, CompletionItemKind.Schema));

    /// <summary>The kind of an object: a table or a view.</summary>
    /// <param name="obj">The object.</param>
    /// <returns>The item kind.</returns>
    private static CompletionItemKind ObjectKind(SchemaObject obj) => obj.Kind == SchemaObjectKind.View ? CompletionItemKind.View : CompletionItemKind.Table;

    /// <summary>
    /// A name as the editor inserts it: as it is when it is a plain word (a letter or underscore, then letters, digits and underscores), not a
    /// keyword of the dialect, and (PostgreSQL) without an upper-case letter; else quoted with the dialect's quoting.
    /// </summary>
    /// <param name="name">The unquoted name.</param>
    /// <param name="vocabulary">The vocabulary, which gives the dialect.</param>
    /// <returns>The text to insert.</returns>
    private static string Quote(string name, SqlVocabulary vocabulary)
    {
        bool plain = name.Length > 0
            && (char.IsLetter(name[0]) || name[0] == '_')
            && name.All(SqlScanner.IsWordChar);
        HashSet<string> keywords = vocabulary.Dialect == SqlDialectKind.SqlServer ? SqlServerKeywordSet : PostgreSqlKeywordSet;
        bool upperOnPostgres = vocabulary.Dialect == SqlDialectKind.PostgreSql && name.Any(char.IsUpper);
        if (plain && !keywords.Contains(name) && !upperOnPostgres)
        {
            return name;
        }

        ISqlDialect dialect = vocabulary.Dialect == SqlDialectKind.SqlServer ? SqlServerDialect.Instance : PostgresDialect.Instance;
        return dialect.QuoteIdentifier(name);
    }

    /// <summary>
    /// The items whose names start with the typed word (ignoring case), distinct by text and kind, in <see cref="Order"/>. A schema name is
    /// quoted only once it has passed the filter, so a large schema costs a comparison per name.
    /// </summary>
    /// <param name="candidates">The candidates.</param>
    /// <param name="word">The typed word.</param>
    /// <param name="vocabulary">The vocabulary, which decides the quoting of schema names; null when there are none.</param>
    /// <returns>The items.</returns>
    private static List<CompletionItem> Finish(IEnumerable<Candidate> candidates, string word, SqlVocabulary? vocabulary = null) => Order(candidates
        .Where(c => c.Name.StartsWith(word, StringComparison.OrdinalIgnoreCase))
        .Select(c => c with { Text = c.Text ?? Quote(c.Name, vocabulary ?? throw new InvalidOperationException("A schema name needs the vocabulary.")) }));

    /// <summary>
    /// The items distinct by text and kind, in the one order of every list: by the unquoted name in lower case, ordinally (so
    /// <c>date_bucket</c> comes before <c>datediff</c> however the words are cased, and <c>[order]</c> sorts as <c>order</c>), then by the name
    /// ordinally, then by kind.
    /// </summary>
    /// <param name="candidates">The candidates, each with its text.</param>
    /// <returns>The ordered items.</returns>
    private static List<CompletionItem> Order(IEnumerable<Candidate> candidates) => candidates
        .DistinctBy(c => (c.Text, c.Kind))
        .OrderBy(c => c.Name.ToLowerInvariant(), StringComparer.Ordinal)
        .ThenBy(c => c.Name, StringComparer.Ordinal)
        .ThenBy(c => c.Kind)
        .Select(c => new CompletionItem(c.Text!, c.Kind))
        .ToList();

    /// <summary>
    /// The result for the items, or null when there are none or the only one equals the typed word ignoring case.
    /// </summary>
    /// <param name="start">The start of the replaced range.</param>
    /// <param name="length">The length of the replaced range.</param>
    /// <param name="items">The items.</param>
    /// <param name="typed">The typed word, the text of the replaced range.</param>
    /// <param name="opensAutomatically">Whether the popup opens by itself.</param>
    /// <returns>The result, or null.</returns>
    private static CompletionResult? Offer(int start, int length, IReadOnlyList<CompletionItem> items, string typed, bool opensAutomatically)
    {
        if (items.Count == 0 || (items.Count == 1 && string.Equals(items[0].Text, typed, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        return new CompletionResult(start, length, items, opensAutomatically);
    }
}
