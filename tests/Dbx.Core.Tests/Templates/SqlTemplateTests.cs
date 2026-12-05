using Dbx.Core;
using Dbx.Core.Templates;

namespace Dbx.Core.Tests.Templates;

/// <summary>
/// Tests of the SQL template processor. The expected texts are those of the Go <c>sqla</c> tests
/// (<c>sql_builder_test.go</c>), with the same strings. The Go-only cases are listed in the report.
/// </summary>
public sealed class SqlTemplateTests
{
    // A character that never occurs in SQL text, used to split the static parts apart.
    private const string Sep = "\u0001";

    private static ISqlDialect DialectOf(string key) => key switch
    {
        "pg" => PostgresDialect.Instance,
        "ms" => SqlServerDialect.Instance,
        "ora" => OracleDialect.Instance,
        _ => throw new ArgumentException("unknown dialect key " + key, nameof(key)),
    };

    /// <summary>The static parts of a template, as the Go <c>staticParts</c> list.</summary>
    private static string[] Statics(SqlTemplate template) => template.Transform(_ => Sep).Split(Sep);

    /// <summary>The placeholders of a template, as the Go <c>placeholders</c> list, in order.</summary>
    private static List<string> Placeholders(SqlTemplate template)
    {
        var list = new List<string>();
        template.Transform(placeholder =>
        {
            list.Add(placeholder);
            return null;
        });
        return list;
    }

    private static Dictionary<string, string> Vars(params (string Key, string Value)[] pairs) =>
        pairs.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

    private static SqlRender Render(string text, ISqlDialect dialect, params (string Key, string Value)[] pairs) =>
        SqlTemplate.Parse(text).Render(dialect, Vars(pairs));

    /// <summary>Splits a comma-separated list of names; an empty string is no names.</summary>
    private static string[] Names(string list) => list.Length == 0 ? Array.Empty<string>() : list.Split(',');

    // ── Parsing: the Go TestNewSqlTemplate cases ─────────────────────────────

    [Fact]
    public void NewSqlTemplate_CommentExample()
    {
        var t = SqlTemplate.Parse("select t.{{key}}, t.{{value}} from {{$schemaName}}.{{table1}} where t.{{key}} = {{@value1}}");

        Assert.Equal(new[] { "select t.", ", t.", " from ", ".", " where t.", " = ", "" }, Statics(t));
        Assert.Equal(new[] { "key", "value", "$schemaName", "table1", "key", "@value1" }, Placeholders(t));
    }

    [Fact]
    public void NewSqlTemplate_NoPlaceholders()
    {
        var t = SqlTemplate.Parse("select * from table1");

        Assert.Equal(new[] { "select * from table1" }, Statics(t));
        Assert.Empty(Placeholders(t));
    }

    [Fact]
    public void NewSqlTemplate_AdjacentPlaceholdersAndEmptyStaticParts()
    {
        var t = SqlTemplate.Parse("{{a}}{{b}}");

        Assert.Equal(new[] { "", "", "" }, Statics(t));
        Assert.Equal(new[] { "a", "b" }, Placeholders(t));
    }

    [Fact]
    public void NewSqlTemplate_EmptyPlaceholderAllowed()
    {
        var t = SqlTemplate.Parse("x{{}}y");

        Assert.Equal(new[] { "x", "y" }, Statics(t));
        Assert.Equal(new[] { "" }, Placeholders(t));
    }

    [Fact]
    public void NewSqlTemplate_EscapedPlaceholderIsLiteral()
    {
        var t = SqlTemplate.Parse(@"before \{{ignored}} after");

        Assert.Equal(new[] { "before {{ignored}} after" }, Statics(t));
        Assert.Empty(Placeholders(t));
    }

    [Fact]
    public void NewSqlTemplate_EscapedAndUnescapedMixed()
    {
        var t = SqlTemplate.Parse(@"\{{ignored}} + {{used}}");

        Assert.Equal(new[] { "{{ignored}} + ", "" }, Statics(t));
        Assert.Equal(new[] { "used" }, Placeholders(t));
    }

    [Fact]
    public void NewSqlTemplate_DoubleBackslashBeforePlaceholder()
    {
        var t = SqlTemplate.Parse(@"\\{{value}}");

        Assert.Equal(new[] { @"\{{value}}" }, Statics(t));
        Assert.Empty(Placeholders(t));
    }

    [Fact]
    public void NewSqlTemplate_UnmatchedPlaceholderOpeningThrows()
    {
        var ex = Assert.Throws<SqlTemplateException>(() => SqlTemplate.Parse("x {{notClosed"));

        Assert.Equal("unclosed placeholder '{{' at line 1, column 3", ex.Message);
        Assert.Equal(2, ex.Offset);
    }

    [Fact]
    public void NewSqlTemplate_NestedPlaceholdersThrow()
    {
        var ex = Assert.Throws<SqlTemplateException>(() => SqlTemplate.Parse("outer{{inner{{nested}}end}}"));

        Assert.Equal(
            "nested placeholders are not supported: the placeholder at line 1, column 6 contains '{{'",
            ex.Message);
        Assert.Equal(5, ex.Offset);
    }

    [Fact]
    public void NewSqlTemplate_AbsorbLeadingPercentForParam()
    {
        var t = SqlTemplate.Parse("where name like %{{@q}}");

        Assert.Equal(new[] { "where name like ", "" }, Statics(t));
        Assert.Equal(new[] { "%@q" }, Placeholders(t));
    }

    [Fact]
    public void NewSqlTemplate_AbsorbTrailingPercentForParam()
    {
        var t = SqlTemplate.Parse("where name like {{@q}}%");

        Assert.Equal(new[] { "where name like ", "" }, Statics(t));
        Assert.Equal(new[] { "@q%" }, Placeholders(t));
    }

    [Fact]
    public void NewSqlTemplate_AbsorbBothPercentForParam()
    {
        var t = SqlTemplate.Parse("where name like %{{@q}}%");

        Assert.Equal(new[] { "where name like ", "" }, Statics(t));
        Assert.Equal(new[] { "%@q%" }, Placeholders(t));
    }

    [Fact]
    public void NewSqlTemplate_AbsorbLeadingPercentForText()
    {
        var t = SqlTemplate.Parse("where name like %{{#user}}");

        Assert.Equal(new[] { "where name like ", "" }, Statics(t));
        Assert.Equal(new[] { "%#user" }, Placeholders(t));
    }

    [Fact]
    public void NewSqlTemplate_AbsorbTrailingPercentForDotHash()
    {
        var t = SqlTemplate.Parse("where name like {{.#val}}%");

        Assert.Equal(new[] { "where name like ", "" }, Statics(t));
        Assert.Equal(new[] { ".#val%" }, Placeholders(t));
    }

    [Fact]
    public void NewSqlTemplate_DoNotAbsorbPercentForDotKey()
    {
        var t = SqlTemplate.Parse("where name like %{{.key}}%");

        Assert.Equal(new[] { "where name like %", "%" }, Statics(t));
        Assert.Equal(new[] { ".key" }, Placeholders(t));
    }

    // ── Parsing: escapes, stray characters and the boundaries of the escape ──

    [Fact]
    public void Parse_EscapeAtVeryStart_IsLiteral()
    {
        var t = SqlTemplate.Parse(@"\{{a}}");

        Assert.Equal(new[] { "{{a}}" }, Statics(t));
        Assert.Empty(Placeholders(t));
        Assert.Equal("{{a}}", Render(@"\{{a}}", PostgresDialect.Instance).Sql);
    }

    [Fact]
    public void Parse_EscapeAtVeryEnd_IsLiteral()
    {
        // The escape reads three characters, so it applies when they are the last three of the text.
        Assert.Equal("x{{", Render(@"x\{{", PostgresDialect.Instance).Sql);
        Assert.Equal("{{", Render(@"\{{", SqlServerDialect.Instance).Sql);
    }

    [Fact]
    public void Parse_LoneBackslashBeforeSingleBrace_IsKept()
    {
        var t = SqlTemplate.Parse(@"x\{");

        Assert.Equal(new[] { @"x\{" }, Statics(t));
        Assert.Equal(@"x\{", Render(@"x\{", PostgresDialect.Instance).Sql);
    }

    [Fact]
    public void Parse_LoneBackslashBeforePlaceholder_IsKept()
    {
        Assert.Equal(@"a\b ""c""", Render(@"a\b {{c}}", PostgresDialect.Instance).Sql);
    }

    [Fact]
    public void Parse_TrailingBackslash_IsKept()
    {
        Assert.Equal(@"abc\", Render(@"abc\", PostgresDialect.Instance).Sql);
    }

    [Fact]
    public void Parse_ClosingBracesWithoutOpening_AreKept()
    {
        Assert.Equal("a}}b", Render("a}}b", PostgresDialect.Instance).Sql);
        Assert.Equal(@"""a""}", Render("{{a}}}", PostgresDialect.Instance).Sql);
    }

    [Fact]
    public void Parse_SingleBraces_AreKept()
    {
        Assert.Equal("{a}", Render("{a}", PostgresDialect.Instance).Sql);
    }

    [Fact]
    public void Parse_EmptyPlaceholder_QuotesEmptyIdentifier()
    {
        Assert.Equal(@"x""""y", Render("x{{}}y", PostgresDialect.Instance).Sql);
        Assert.Equal("x[]y", Render("x{{}}y", SqlServerDialect.Instance).Sql);
        Assert.Equal(@"x""""y", Render("x{{}}y", OracleDialect.Instance).Sql);
    }

    [Fact]
    public void Parse_EmptyPlaceholderBesidePercent_IsNotAbsorbed()
    {
        Assert.Equal(@"%""""%", Render("%{{}}%", PostgresDialect.Instance).Sql);
    }

    [Fact]
    public void Parse_UnclosedAtEndOfText_ThrowsAtThatBrace()
    {
        var ex = Assert.Throws<SqlTemplateException>(() => SqlTemplate.Parse("abc{{"));

        Assert.Equal("unclosed placeholder '{{' at line 1, column 4", ex.Message);
        Assert.Equal(3, ex.Offset);
    }

    [Fact]
    public void Parse_UnclosedWithOnlyOneCloseBrace_Throws()
    {
        var ex = Assert.Throws<SqlTemplateException>(() => SqlTemplate.Parse("{{a}"));

        Assert.Equal("unclosed placeholder '{{' at line 1, column 1", ex.Message);
        Assert.Equal(0, ex.Offset);
    }

    [Fact]
    public void Parse_ErrorIsADbxException()
    {
        var ex = Assert.Throws<SqlTemplateException>(() => SqlTemplate.Parse("{{"));

        Assert.IsAssignableFrom<DbxException>(ex);
    }

    [Fact]
    public void Parse_NullTextThrows()
    {
        Assert.Throws<ArgumentNullException>(() => SqlTemplate.Parse(null!));
    }

    [Fact]
    public void Text_IsTheParsedText()
    {
        const string text = "SELECT {{a}}";

        Assert.Equal(text, SqlTemplate.Parse(text).Text);
    }

    // ── Parsing: positions in the messages ───────────────────────────────────

    [Fact]
    public void Unclosed_PositionAfterLf_IsLineTwo()
    {
        var ex = Assert.Throws<SqlTemplateException>(() => SqlTemplate.Parse("x\n{{abc"));

        Assert.Equal("unclosed placeholder '{{' at line 2, column 1", ex.Message);
        Assert.Equal(2, ex.Offset);
    }

    [Fact]
    public void Unclosed_PositionAfterCrLf_CountsTheCrLfAsOneBreak()
    {
        var ex = Assert.Throws<SqlTemplateException>(() => SqlTemplate.Parse("a\r\nb\r\n{{x"));

        Assert.Equal("unclosed placeholder '{{' at line 3, column 1", ex.Message);
        Assert.Equal(6, ex.Offset);
    }

    [Fact]
    public void Unclosed_PositionAfterLoneCr_CountsTheCrAsABreak()
    {
        var ex = Assert.Throws<SqlTemplateException>(() => SqlTemplate.Parse("a\rb\r{{x"));

        Assert.Equal("unclosed placeholder '{{' at line 3, column 1", ex.Message);
        Assert.Equal(4, ex.Offset);
    }

    [Fact]
    public void Unclosed_ColumnAfterCrLfCountsFromTheLineStart()
    {
        var ex = Assert.Throws<SqlTemplateException>(() => SqlTemplate.Parse("x\r\ny{{a"));

        Assert.Equal("unclosed placeholder '{{' at line 2, column 2", ex.Message);
        Assert.Equal(4, ex.Offset);
    }

    [Fact]
    public void Unclosed_ColumnCountsUtf16CharsAcrossSurrogatePairs()
    {
        // The emoji is two UTF-16 characters, so the brace is at index 2 and column 3.
        var ex = Assert.Throws<SqlTemplateException>(() => SqlTemplate.Parse("\U0001F600{{a"));

        Assert.Equal("unclosed placeholder '{{' at line 1, column 3", ex.Message);
        Assert.Equal(2, ex.Offset);
    }

    [Fact]
    public void Nested_PositionAfterCrLf_IsLineTwo()
    {
        var ex = Assert.Throws<SqlTemplateException>(() => SqlTemplate.Parse("x\r\ny{{a{{b}}"));

        Assert.Equal(
            "nested placeholders are not supported: the placeholder at line 2, column 2 contains '{{'",
            ex.Message);
        Assert.Equal(4, ex.Offset);
    }

    [Fact]
    public void Nested_PositionAfterLoneCrAndCrLfMix_IsLineThree()
    {
        // "\r" then "\r\n" are two breaks, so the brace is on line 3 at column 1.
        var ex = Assert.Throws<SqlTemplateException>(() => SqlTemplate.Parse("\r\r\n{{a{{b}}"));

        Assert.Equal(
            "nested placeholders are not supported: the placeholder at line 3, column 1 contains '{{'",
            ex.Message);
        Assert.Equal(3, ex.Offset);
    }

    [Fact]
    public void Nested_InsideAFirstPlaceholder_ReportsTheFirstBrace()
    {
        // The second "{{" is inside the first placeholder, so the error is at the first brace.
        var ex = Assert.Throws<SqlTemplateException>(() => SqlTemplate.Parse("{{a{{b}}"));

        Assert.Equal(0, ex.Offset);
    }

    // ── Transform: the Go TestSqlTemplateTransform cases ─────────────────────

    [Fact]
    public void Transform_ReplacesKnownPlaceholdersAndKeepsUnknown()
    {
        var t = SqlTemplate.Parse("select {{col}} from {{table}} where {{col}} = {{value}}");

        string output = t.Transform(placeholder => placeholder switch
        {
            "col" => "id",
            "table" => "users",
            _ => null,
        });

        Assert.Equal("select id from users where id = {{value}}", output);
    }

    [Fact]
    public void Transform_EscapedPlaceholdersAreNotPassedToReplacer()
    {
        var t = SqlTemplate.Parse(@"\{{notAPlaceholder}} and {{real}}");
        var seen = new List<string>();

        string output = t.Transform(placeholder =>
        {
            seen.Add(placeholder);
            return placeholder == "real" ? "ok" : null;
        });

        Assert.Equal("{{notAPlaceholder}} and ok", output);
        Assert.Equal(new[] { "real" }, seen);
    }

    [Fact]
    public void Transform_AllPlaceholdersUnresolved_KeepsThemAll()
    {
        var t = SqlTemplate.Parse("{{a}}{{b}}{{c}}");

        Assert.Equal("{{a}}{{b}}{{c}}", t.Transform(_ => null));
    }

    [Fact]
    public void Transform_KeepsTheAbsorbedPercentInTheKeptPlaceholder()
    {
        var t = SqlTemplate.Parse("x %{{@q}}% y {{#a}}%");

        Assert.Equal("x {{%@q%}} y {{#a%}}", t.Transform(_ => null));
    }

    [Fact]
    public void Transform_EmptyReplacementIsNotKept()
    {
        var t = SqlTemplate.Parse("a{{b}}c");

        Assert.Equal("ac", t.Transform(_ => string.Empty));
    }

    // ── Render: the Go TestSqlTemplate_ToSql cases ───────────────────────────

    private static object[] ToSqlCase(
        string name,
        string template,
        string dialectKey,
        string sql,
        (string Key, string Value)[]? subs = null,
        string missing = "",
        string unused = "",
        string parameters = "") =>
        new object[]
        {
            name,
            template,
            dialectKey,
            Vars(subs ?? Array.Empty<(string Key, string Value)>()),
            sql,
            Names(missing),
            Names(unused),
            Names(parameters),
        };

    /// <summary>
    /// The Go <c>TestSqlTemplate_ToSql</c> table. Each row: name, template, dialect (pg, ms or ora), the
    /// substitutions, the expected SQL, the missing names, the unused names (sorted) and the parameter
    /// names in registration order.
    /// </summary>
    public static IEnumerable<object[]> ToSqlCases()
    {
        yield return ToSqlCase("all substitutions used, postgres identifier", "SELECT {{.schema}}.{{.table}}", "pg",
            @"SELECT ""public"".""users""", new[] { ("schema", "public"), ("table", "users") });
        yield return ToSqlCase("all substitutions used, sqlserver identifier", "SELECT {{.schema}}.{{.table}}", "ms",
            "SELECT [dbo].[users]", new[] { ("schema", "dbo"), ("table", "users") });
        yield return ToSqlCase("value substitution (.#) quotes as SQL string", "WHERE name = {{.#name}}", "pg",
            "WHERE name = 'O''Brien'", new[] { ("name", "O'Brien") });
        yield return ToSqlCase("value substitution (.#) in like clause quotes as SQL string", "WHERE name like %{{.#name}}", "pg",
            @"WHERE name like '%O''Brien' escape '\'", new[] { ("name", "O'Brien") });
        yield return ToSqlCase("value substitution (.#) sqlserver prefixes N", "WHERE name = {{.#name}}", "ms",
            "WHERE name = N'O''Brien'", new[] { ("name", "O'Brien") });
        yield return ToSqlCase("value substitution (.#) in sqlserver like clause prefixes N", "WHERE name like {{.#name}}%", "ms",
            @"WHERE name like N'O''Brien%' escape '\'", new[] { ("name", "O'Brien") });
        yield return ToSqlCase("#text prepend % postgres", "WHERE name like %{{#prefix}}", "pg",
            @"WHERE name like '%prefix' escape '\'");
        yield return ToSqlCase("#text append % postgres", "WHERE name like {{#prefix}}%", "pg",
            @"WHERE name like 'prefix%' escape '\'");
        yield return ToSqlCase("#text both % postgres", "WHERE name like %{{#mid}}%", "pg",
            @"WHERE name like '%mid%' escape '\'");
        yield return ToSqlCase("#text both % sqlserver", "WHERE name like %{{#mid}}%", "ms",
            @"WHERE name like N'%mid%' escape '\'");
        yield return ToSqlCase("#text with LIKE special chars escaped", "WHERE path like {{#a%b_c}}%", "pg",
            @"WHERE path like 'a\%b\_c%' escape '\'");
        yield return ToSqlCase(".#key both % postgres special chars", "WHERE path like %{{.#val}}%", "pg",
            @"WHERE path like '%50\%\_off%' escape '\'", new[] { ("val", "50%_off") });
        yield return ToSqlCase(".#key append % sqlserver special chars", "WHERE path like {{.#val}}%", "ms",
            @"WHERE path like N'\[sale\]%' escape '\'", new[] { ("val", "[sale]") });
        yield return ToSqlCase(".#key no % is not a like clause", "WHERE name = {{.#name}}", "pg",
            "WHERE name = 'alice%bob'", new[] { ("name", "alice%bob") });
        yield return ToSqlCase("@param prepend % postgres", "WHERE name like %{{@q}}", "pg",
            @"WHERE name like $1 escape '\'", parameters: "q");
        yield return ToSqlCase("@param append % postgres", "WHERE name like {{@q}}%", "pg",
            @"WHERE name like $1 escape '\'", parameters: "q");
        yield return ToSqlCase("@param both % postgres", "WHERE name like %{{@q}}%", "pg",
            @"WHERE name like $1 escape '\'", parameters: "q");
        yield return ToSqlCase("@param both % sqlserver", "WHERE name like %{{@q}}%", "ms",
            @"WHERE name like @q escape '\'", parameters: "q");
        yield return ToSqlCase("@param no % is not a like clause", "WHERE name = {{@q}}", "pg",
            "WHERE name = $1", parameters: "q");
        yield return ToSqlCase("bare identifier adjacent % is not absorbed", "x%{{col}}%y", "pg",
            @"x%""col""%y");
        yield return ToSqlCase("dot-only substitution adjacent % is not absorbed", "%{{.schema}}%", "pg",
            @"%""pub""%", new[] { ("schema", "pub") });
        yield return ToSqlCase("literal substitution (.^) is not quoted", "ORDER BY {{.^direction}}", "pg",
            "ORDER BY ASC", new[] { ("direction", "ASC") });
        yield return ToSqlCase("@ parameter is treated as named param, not looked up in subs", "WHERE id = {{@id}}", "pg",
            "WHERE id = $1", parameters: "id");
        yield return ToSqlCase("@ parameter does not consume matching substitution key", "WHERE id = {{@id}}", "pg",
            "WHERE id = $1", new[] { ("id", "unused") }, unused: "id", parameters: "id");
        yield return ToSqlCase("duplicate @ placeholder registers param only once", "WHERE {{@x}} OR {{@x}}", "pg",
            "WHERE $1 OR $1", parameters: "x");
        yield return ToSqlCase("plain placeholder (no sigil) is quoted as identifier", "SELECT {{col}}", "pg",
            @"SELECT ""col""");
        yield return ToSqlCase("empty template", string.Empty, "pg", string.Empty);
        yield return ToSqlCase("template with no placeholders and empty subs", "SELECT 1", "pg", "SELECT 1");
        yield return ToSqlCase("literal text without substitution (#text)", "WHERE type = {{#user}}", "pg",
            "WHERE type = 'user'");
        yield return ToSqlCase("literal text sqlserver (#text)", "WHERE type = {{#user}}", "ms",
            "WHERE type = N'user'");
        yield return ToSqlCase("dialect mapped keyword postgres (^keyword)", "WHERE active = {{^TRUE}}", "pg",
            "WHERE active = TRUE");
        yield return ToSqlCase("dialect mapped keyword sqlserver (^keyword)", "WHERE active = {{^TRUE}} AND inactive = {{^false}}", "ms",
            "WHERE active = 1 AND inactive = 0");
        yield return ToSqlCase("missing identifier substitution (.) keeps placeholder", "SELECT {{.schema}}.t", "pg",
            "SELECT {{.schema}}.t", missing: "schema");
        yield return ToSqlCase("missing value substitution (.#) keeps placeholder", "WHERE x = {{.#val}}", "pg",
            "WHERE x = {{.#val}}", missing: "val");
        yield return ToSqlCase("missing literal substitution (.^) keeps placeholder", "ORDER BY {{.^dir}}", "pg",
            "ORDER BY {{.^dir}}", missing: "dir");
        yield return ToSqlCase("duplicate missing key is deduplicated", "{{.t}} JOIN {{.t}}", "pg",
            "{{.t}} JOIN {{.t}}", missing: "t");
        yield return ToSqlCase("multiple distinct missing keys are in order of occurrence", "{{.z}} {{.a}} {{.m}} {{.z}}", "pg",
            "{{.z}} \"a\" {{.m}} {{.z}}", new[] { ("a", "a") }, missing: "z,m");
        yield return ToSqlCase("unused substitution key", "SELECT 1", "pg",
            "SELECT 1", new[] { ("extra", "value") }, unused: "extra");
        yield return ToSqlCase("multiple unused keys are sorted", "SELECT 1", "pg",
            "SELECT 1", new[] { ("z", "1"), ("a", "2"), ("m", "3") }, unused: "a,m,z");
        yield return ToSqlCase("used key not in unused list", "SELECT {{.schema}}", "pg",
            @"SELECT ""public""", new[] { ("schema", "public") });
        yield return ToSqlCase("missing and unused together", "FROM {{.table}}", "pg",
            "FROM {{.table}}", new[] { ("extra", "x") }, missing: "table", unused: "extra");
        yield return ToSqlCase("postgres identifier with double-quote inside", "SELECT {{.col}}", "pg",
            @"SELECT ""na""""me""", new[] { ("col", "na\"me") });
        yield return ToSqlCase("sqlserver identifier with bracket inside", "SELECT {{.col}}", "ms",
            "SELECT [na]]me]", new[] { ("col", "na]me") });
        yield return ToSqlCase("all sigil types together",
            "SELECT {{.schema}}.t WHERE n={{.#name}} ORDER BY {{.^dir}} AND id={{@id}}", "pg",
            @"SELECT ""pub"".t WHERE n='Alice' ORDER BY DESC AND id=$1",
            new[] { ("schema", "pub"), ("name", "Alice"), ("dir", "DESC") }, parameters: "id");
        yield return ToSqlCase("same param name different like patterns",
            "SELECT * FROM t WHERE name LIKE %{{@q}} OR desc LIKE %{{@q}}% OR id = {{@q}} AND tag = {{@q}}", "pg",
            @"SELECT * FROM t WHERE name LIKE $1 escape '\' OR desc LIKE $2 escape '\' OR id = $3 AND tag = $3",
            parameters: "q,q,q");
    }

    [Theory]
    [MemberData(nameof(ToSqlCases))]
    public void Render_MatchesGoToSqlCase(
        string name,
        string template,
        string dialectKey,
        Dictionary<string, string> substitutions,
        string sql,
        string[] missing,
        string[] unused,
        string[] parameters)
    {
        SqlRender render = SqlTemplate.Parse(template).Render(DialectOf(dialectKey), substitutions);

        Assert.True(render.Sql == sql, $"{name}: got {render.Sql}, want {sql}");
        Assert.Equal(missing, render.MissingVariables);
        Assert.Equal(unused, render.UnusedVariables);
        Assert.Equal(parameters, render.Parameters.Slots.Select(slot => slot.Name));
        for (int i = 0; i < render.Parameters.Slots.Count; i++)
        {
            Assert.Equal(i, render.Parameters.Slots[i].Index);
        }

        Assert.Equal(render.Parameters.Slots.Select(slot => slot.SqlName), render.Parameters.RenderedNames);
    }

    // ── Render: missing and unused as reported lists ─────────────────────────

    [Fact]
    public void Render_MissingVariablesAreDistinctInOrderOfFirstUse()
    {
        SqlRender render = Render("{{.z}} {{.a}} {{.m}} {{.z}}", PostgresDialect.Instance, ("a", "a"));

        Assert.Equal(new[] { "z", "m" }, render.MissingVariables);
    }

    [Fact]
    public void Render_UnusedVariablesAreSortedOrdinal()
    {
        SqlRender render = Render("SELECT 1", PostgresDialect.Instance, ("z", "1"), ("a", "2"), ("B", "3"));

        Assert.Equal(new[] { "B", "a", "z" }, render.UnusedVariables);
    }

    [Fact]
    public void Render_MissingVariableIsNotAnError()
    {
        SqlRender render = Render("FROM {{.table}}", PostgresDialect.Instance);

        Assert.Equal("FROM {{.table}}", render.Sql);
        Assert.Equal(new[] { "table" }, render.MissingVariables);
    }

    [Fact]
    public void Render_KeptPlaceholderKeepsItsAbsorbedPercent()
    {
        SqlRender render = Render("x LIKE %{{.#v}}% and {{@q}}%", PostgresDialect.Instance);

        Assert.Equal("x LIKE {{%.#v%}} and $1 escape '\\'", render.Sql);
    }

    [Fact]
    public void Render_NullDialectThrows()
    {
        var t = SqlTemplate.Parse("SELECT 1");

        Assert.Throws<ArgumentNullException>(() => t.Render(null!, new Dictionary<string, string>()));
    }

    [Fact]
    public void Render_NullVariablesThrows()
    {
        var t = SqlTemplate.Parse("SELECT 1");

        Assert.Throws<ArgumentNullException>(() => t.Render(PostgresDialect.Instance, null!));
    }

    // ── Render: text without placeholders, and the dialect choice ────────────

    public static IEnumerable<object[]> DialectKeys()
    {
        yield return new object[] { "pg" };
        yield return new object[] { "ms" };
        yield return new object[] { "ora" };
    }

    [Theory]
    [MemberData(nameof(DialectKeys))]
    public void Render_TextWithoutBraces_IsReturnedUnchanged(string dialectKey)
    {
        const string text = "SELECT 'a' || \"b\" [c] \\ 100% ; -- x\r\nGO";

        SqlRender render = Render(text, DialectOf(dialectKey));

        Assert.Equal(text, render.Sql);
        Assert.Empty(render.MissingVariables);
        Assert.Empty(render.UnusedVariables);
        Assert.Empty(render.Parameters.Slots);
        Assert.Empty(render.Parameters.Names);
    }

    [Theory]
    [MemberData(nameof(DialectKeys))]
    public void Render_TextWithoutBraces_ReportsEverySuppliedVariableAsUnused(string dialectKey)
    {
        SqlRender render = Render("SELECT 1", DialectOf(dialectKey), ("zeta", "1"), ("alpha", "2"));

        Assert.Equal("SELECT 1", render.Sql);
        Assert.Equal(new[] { "alpha", "zeta" }, render.UnusedVariables);
    }

    [Fact]
    public void Render_DialectIsTheOneGiven()
    {
        const string text = "{{x}} {{#v}} {{@p}}";

        Assert.Equal(@"""x"" 'v' $1", Render(text, PostgresDialect.Instance).Sql);
        Assert.Equal("[x] N'v' @p", Render(text, SqlServerDialect.Instance).Sql);
        Assert.Equal(@"""x"" 'v' :p", Render(text, OracleDialect.Instance).Sql);
    }

    // ── Render: characters that need care ────────────────────────────────────

    [Fact]
    public void Render_IdentifierWithNulSurrogatePairAndQuotes_IsQuotedVerbatim()
    {
        const string name = "a\0b\U0001F600\"'";

        Assert.Equal("\"a\0b\U0001F600\"\"'\"", Render("{{.c}}", PostgresDialect.Instance, ("c", name)).Sql);
        Assert.Equal("[a\0b\U0001F600\"']", Render("{{.c}}", SqlServerDialect.Instance, ("c", name)).Sql);
        Assert.Equal("\"a\0b\U0001F600\"\"'\"", Render("{{.c}}", OracleDialect.Instance, ("c", name)).Sql);
    }

    [Fact]
    public void Render_IdentifierWithBracketsAndSingleQuote_OnlyDoublesTheDialectQuote()
    {
        Assert.Equal("\"it's [x]\"", Render("{{.c}}", PostgresDialect.Instance, ("c", "it's [x]")).Sql);
        Assert.Equal("[it's [x]]]", Render("{{.c}}", SqlServerDialect.Instance, ("c", "it's [x]")).Sql);
    }

    [Fact]
    public void Render_IdentifierWithLoneSurrogate_IsPassedThrough()
    {
        const string name = "a\uD800b";

        Assert.Equal("\"a\uD800b\"", Render("{{.c}}", PostgresDialect.Instance, ("c", name)).Sql);
    }

    [Fact]
    public void Render_TextValueWithBothKindsOfQuote_IsDoubledOnlyForSingle()
    {
        const string value = "a'b\"c";

        Assert.Equal("'a''b\"c'", Render("{{.#v}}", PostgresDialect.Instance, ("v", value)).Sql);
        Assert.Equal("N'a''b\"c'", Render("{{.#v}}", SqlServerDialect.Instance, ("v", value)).Sql);
        Assert.Equal("'a''b\"c'", Render("{{.#v}}", OracleDialect.Instance, ("v", value)).Sql);
    }

    [Fact]
    public void Render_TextValueWithNulSurrogatePairAndQuotes_IsKeptAndQuoted()
    {
        const string value = "x\0\U0001F600'";

        Assert.Equal("'x\0\U0001F600'''", Render("{{.#v}}", PostgresDialect.Instance, ("v", value)).Sql);
    }

    [Fact]
    public void Render_LiteralTextBesideSurrogatePair_IsQuotedVerbatim()
    {
        Assert.Equal("'\U0001F600'''", Render("{{#\U0001F600'}}", PostgresDialect.Instance).Sql);
    }

    [Fact]
    public void Render_TextWithPercentAndUnderscoreOutsideLike_IsNotEscaped()
    {
        Assert.Equal("'50%_off'", Render("{{#50%_off}}", PostgresDialect.Instance).Sql);
    }

    [Fact]
    public void Render_LikeValueWithSqlServerBracketsEscaped()
    {
        Assert.Equal(@"N'\[a\]\_\%\\%' escape '\'", Render(@"{{.#v}}%", SqlServerDialect.Instance, ("v", @"[a]_%\")).Sql);
    }

    [Fact]
    public void Render_LikeValueWithPostgresBracketsNotEscaped()
    {
        Assert.Equal(@"'[a]\_\%\\%' escape '\'", Render(@"{{.#v}}%", PostgresDialect.Instance, ("v", @"[a]_%\")).Sql);
    }

    // ── Render: the escape clause and \{{ with parameters ─────────────────────

    [Fact]
    public void Render_ParamEscapeClauseFollowsOnlyLikeUses()
    {
        // The LIKE use takes its own slot, so the plain use stays "a" and the LIKE use is "a_1".
        SqlRender render = Render("{{@a}} and %{{@a}}", OracleDialect.Instance);

        Assert.Equal(@":a and :a_1 escape '\'", render.Sql);
        Assert.Equal(new[] { "a", "a_1" }, render.Parameters.RenderedNames);
    }

    [Fact]
    public void Render_EscapedCurlyBracesAreNotAParameter()
    {
        SqlRender render = Render(@"\{{@p}} {{@p}}", PostgresDialect.Instance);

        Assert.Equal("{{@p}} $1", render.Sql);
        Assert.Single(render.Parameters.Slots);
    }

    // ── Parameters: the Go TestSqlTemplateLikeParameterNamesAvoidExplicitNames cases

    [Fact]
    public void Render_LikeParameterNameSkipsExplicitName()
    {
        // The explicit "q_1" is in the template, so the LIKE use of "q" must not take it.
        SqlRender render = Render(
            "SELECT {{@q}} AS a, {{@q_1}} AS b WHERE 'abc' LIKE %{{@q}}",
            SqlServerDialect.Instance);

        Assert.Equal(new[] { "q", "q_1", "q_2" }, render.Parameters.RenderedNames);
        Assert.Equal(new[] { "q", "q_1", "q" }, render.Parameters.Slots.Select(slot => slot.Name));
    }

    [Fact]
    public void Render_LikeParameterNameSkipsExplicitNameInAnyOrder()
    {
        SqlRender render = Render(
            "SELECT 'abc' LIKE %{{@q}} AS a, {{@q}} AS b, {{@q_1}} AS c",
            SqlServerDialect.Instance);

        Assert.Equal(new[] { "q", "q_2", "q_1" }, render.Parameters.RenderedNames);
    }

    [Fact]
    public void Render_SuffixAndPrefixUsesGetDistinctNames()
    {
        SqlRender render = Render("SELECT %{{@q}} AND {{@q}}%", SqlServerDialect.Instance);

        Assert.Equal(new[] { "q", "q_1" }, render.Parameters.RenderedNames);
    }

    [Fact]
    public void Render_LikeParameterNameSkipsNamesAlreadyAssigned()
    {
        // The Prefix use takes "q_2" (after "q_1" is skipped as explicit). The Contains use starts from the
        // same count, so it would also reach "q_2", which is already assigned, and must take "q_3".
        SqlRender render = Render(
            "SELECT %{{@q}}, {{@q}}%, %{{@q}}%, {{@q_1}}",
            PostgresDialect.Instance);

        Assert.Equal(new[] { "q", "q_2", "q_3", "q_1" }, render.Parameters.RenderedNames);
        Assert.Equal(@"SELECT $1 escape '\', $2 escape '\', $3 escape '\', $4", render.Sql);
    }

    [Fact]
    public void Render_ParenthesisedPercentFormIsALikeUse()
    {
        // "{{%@q}}" has the % inside the braces: the core is "@q" with a Suffix, and the explicit "q_1"
        // pushes the generated name to "q_2".
        SqlRender render = Render("{{@q_1}} {{@q}} {{%@q}}", PostgresDialect.Instance);

        Assert.Equal(new[] { "q_1", "q", "q_2" }, render.Parameters.RenderedNames);
        Assert.Equal(@"$1 $2 $3 escape '\'", render.Sql);
    }
}
