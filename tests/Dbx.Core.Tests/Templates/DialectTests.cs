using Dbx.Core.Templates;

namespace Dbx.Core.Tests.Templates;

/// <summary>
/// Tests of the dialects. The expected texts are those of the Go <c>sqla</c> dialect tests
/// (<c>dialects_test.go</c>) and of the dialect functions in <c>dialects.go</c>.
/// </summary>
public sealed class DialectTests
{
    [Fact]
    public void QuoteIdentifierOracle()
    {
        Assert.Equal("\"a\"\"b\"", OracleDialect.Instance.QuoteIdentifier("a\"b"));
    }

    [Fact]
    public void QuoteIdentifierPostgres_DoublesDoubleQuotes()
    {
        Assert.Equal("\"na\"\"me\"", PostgresDialect.Instance.QuoteIdentifier("na\"me"));
    }

    [Fact]
    public void QuoteIdentifierSqlServer_DoublesClosingBracketOnly()
    {
        Assert.Equal("[na]]me]", SqlServerDialect.Instance.QuoteIdentifier("na]me"));
        Assert.Equal("[it's \"x\" [y]]]", SqlServerDialect.Instance.QuoteIdentifier("it's \"x\" [y]"));
    }

    [Fact]
    public void QuoteIdentifierPostgres_LeavesSingleQuoteAndBracketsAlone()
    {
        Assert.Equal("\"it's [x]\"", PostgresDialect.Instance.QuoteIdentifier("it's [x]"));
    }

    [Fact]
    public void QuoteIdentifier_KeepsNulAndSurrogatePairs()
    {
        const string name = "a\0b\U0001F600";

        Assert.Equal("\"a\0b\U0001F600\"", PostgresDialect.Instance.QuoteIdentifier(name));
        Assert.Equal("[a\0b\U0001F600]", SqlServerDialect.Instance.QuoteIdentifier(name));
        Assert.Equal("\"a\0b\U0001F600\"", OracleDialect.Instance.QuoteIdentifier(name));
    }

    [Fact]
    public void QuoteIdentifier_EmptyNameIsEmptyQuotes()
    {
        Assert.Equal("\"\"", PostgresDialect.Instance.QuoteIdentifier(string.Empty));
        Assert.Equal("[]", SqlServerDialect.Instance.QuoteIdentifier(string.Empty));
        Assert.Equal("\"\"", OracleDialect.Instance.QuoteIdentifier(string.Empty));
    }

    [Fact]
    public void QuoteValue_DoublesSingleQuotes()
    {
        Assert.Equal("'O''Brien'", PostgresDialect.Instance.QuoteValue("O'Brien"));
        Assert.Equal("N'O''Brien'", SqlServerDialect.Instance.QuoteValue("O'Brien"));
        Assert.Equal("'O''Brien'", OracleDialect.Instance.QuoteValue("O'Brien"));
    }

    [Fact]
    public void QuoteValue_LeavesDoubleQuotesAndBackslashesAlone()
    {
        Assert.Equal("'a''b\"c\\d'", PostgresDialect.Instance.QuoteValue("a'b\"c\\d"));
        Assert.Equal("N'a''b\"c\\d'", SqlServerDialect.Instance.QuoteValue("a'b\"c\\d"));
    }

    [Fact]
    public void QuoteValue_KeepsNulAndSurrogatePairs()
    {
        const string value = "x\0\U0001F600";

        Assert.Equal("'x\0\U0001F600'", PostgresDialect.Instance.QuoteValue(value));
        Assert.Equal("N'x\0\U0001F600'", SqlServerDialect.Instance.QuoteValue(value));
    }

    [Fact]
    public void QuoteValue_EmptyIsEmptyLiteral()
    {
        Assert.Equal("''", PostgresDialect.Instance.QuoteValue(string.Empty));
        Assert.Equal("N''", SqlServerDialect.Instance.QuoteValue(string.Empty));
    }

    [Fact]
    public void MapKeyword_NowIsTheDialectTimestamp_IgnoringCase()
    {
        Assert.Equal("SYSUTCDATETIME()", SqlServerDialect.Instance.MapKeyword("now"));
        Assert.Equal("SYSUTCDATETIME()", SqlServerDialect.Instance.MapKeyword("NOW"));
        Assert.Equal("(statement_timestamp() AT TIME ZONE 'UTC')", PostgresDialect.Instance.MapKeyword("Now"));
    }

    [Fact]
    public void MapKeyword_OracleHasNoMappings()
    {
        Assert.Equal("now", OracleDialect.Instance.MapKeyword("now"));
        Assert.Equal("true", OracleDialect.Instance.MapKeyword("true"));
    }

    [Fact]
    public void MapKeyword_SqlServerMapsBooleansToBits()
    {
        Assert.Equal("1", SqlServerDialect.Instance.MapKeyword("TRUE"));
        Assert.Equal("0", SqlServerDialect.Instance.MapKeyword("false"));
        Assert.Equal("1", SqlServerDialect.Instance.MapKeyword("tRuE"));
    }

    [Fact]
    public void MapKeyword_PostgresKeepsBooleansAsWritten()
    {
        Assert.Equal("TRUE", PostgresDialect.Instance.MapKeyword("TRUE"));
        Assert.Equal("false", PostgresDialect.Instance.MapKeyword("false"));
    }

    [Fact]
    public void MapKeyword_UnknownKeywordIsReturnedUnchanged()
    {
        Assert.Equal("DESC", PostgresDialect.Instance.MapKeyword("DESC"));
        Assert.Equal("DESC", SqlServerDialect.Instance.MapKeyword("DESC"));
        Assert.Equal("DESC", OracleDialect.Instance.MapKeyword("DESC"));
    }

    [Fact]
    public void MakeParameter_SqlServerIsAtName()
    {
        Assert.Equal("@q", SqlServerDialect.Instance.MakeParameter("q", 0));
    }

    [Fact]
    public void MakeParameter_PostgresIsNumberedFromOne()
    {
        Assert.Equal("$1", PostgresDialect.Instance.MakeParameter("ignored", 0));
        Assert.Equal("$10", PostgresDialect.Instance.MakeParameter("ignored", 9));
    }

    [Fact]
    public void MakeParameter_OracleIsColonName()
    {
        Assert.Equal(":v", OracleDialect.Instance.MakeParameter("v", 3));
    }

    [Fact]
    public void ParameterStyle_IsNamedForSqlServerAndOracleAndPositionalForPostgres()
    {
        Assert.Equal(ParameterStyle.Named, SqlServerDialect.Instance.ParameterStyle);
        Assert.Equal(ParameterStyle.Positional, PostgresDialect.Instance.ParameterStyle);
        Assert.Equal(ParameterStyle.Named, OracleDialect.Instance.ParameterStyle);
    }

    [Fact]
    public void Names_AreTheProductNames()
    {
        Assert.Equal("SQL Server", SqlServerDialect.Instance.Name);
        Assert.Equal("PostgreSQL", PostgresDialect.Instance.Name);
        Assert.Equal("Oracle", OracleDialect.Instance.Name);
    }

    [Fact]
    public void Instances_AreShared()
    {
        Assert.Same(SqlServerDialect.Instance, SqlServerDialect.Instance);
        Assert.Same(PostgresDialect.Instance, PostgresDialect.Instance);
        Assert.Same(OracleDialect.Instance, OracleDialect.Instance);
    }

    [Fact]
    public void MakeLikePattern_BoundValueKeepsSingleQuotes()
    {
        // Deliberately unlike the Go original, which drops the apostrophe from a bound value.
        Assert.Equal("%O'Brien", PostgresDialect.Instance.MakeLikePattern("O'Brien", LikePattern.Suffix, false));
        Assert.Equal(@"O'Brien\%%", SqlServerDialect.Instance.MakeLikePattern("O'Brien%", LikePattern.Prefix, false));
    }

    [Fact]
    public void MakeLikePattern_SqlServerEscapesBrackets_PostgresDoesNot()
    {
        Assert.Equal(@"\[a\]", SqlServerDialect.Instance.MakeLikePattern("[a]", LikePattern.None, false));
        Assert.Equal("[a]", PostgresDialect.Instance.MakeLikePattern("[a]", LikePattern.None, false));
        Assert.Equal("[a]", OracleDialect.Instance.MakeLikePattern("[a]", LikePattern.None, false));
    }

    [Fact]
    public void MakeLikePattern_SurrogatePairsAndNulPassThrough()
    {
        Assert.Equal("%\U0001F600\0%", PostgresDialect.Instance.MakeLikePattern("\U0001F600\0", LikePattern.Contains, false));
    }

    [Fact]
    public void MakeLikePattern_LoneSurrogateIsNotEscaped()
    {
        Assert.Equal("a\uD800b%", PostgresDialect.Instance.MakeLikePattern("a\uD800b", LikePattern.Prefix, false));
    }

    [Fact]
    public void MakeLikePatternGolden()
    {
        string[] inputs =
        {
            "",
            "abc",
            "%",
            "_",
            "\\",
            "[",
            "]",
            "^",
            "a%b_c\\d[e]f^g",
            "漢字%",
        };

        var pg = PostgresDialect.Instance;
        var ms = SqlServerDialect.Instance;
        var ora = OracleDialect.Instance;
        var rows = new (ISqlDialect Dialect, LikePattern Mode, bool Quoted, string[] Want)[]
        {
            // PostgreSQL, None
            (pg, LikePattern.None, false, new[] { "", "abc", "\\%", "\\_", "\\\\", "[", "]", "^", "a\\%b\\_c\\\\d[e]f^g", "漢字\\%" }),
            (pg, LikePattern.None, true, new[] { "'' escape '\\'", "'abc' escape '\\'", "'\\%' escape '\\'", "'\\_' escape '\\'", "'\\\\' escape '\\'", "'[' escape '\\'", "']' escape '\\'", "'^' escape '\\'", "'a\\%b\\_c\\\\d[e]f^g' escape '\\'", "'漢字\\%' escape '\\'" }),
            // PostgreSQL, Suffix
            (pg, LikePattern.Suffix, false, new[] { "%", "%abc", "%\\%", "%\\_", "%\\\\", "%[", "%]", "%^", "%a\\%b\\_c\\\\d[e]f^g", "%漢字\\%" }),
            (pg, LikePattern.Suffix, true, new[] { "'%' escape '\\'", "'%abc' escape '\\'", "'%\\%' escape '\\'", "'%\\_' escape '\\'", "'%\\\\' escape '\\'", "'%[' escape '\\'", "'%]' escape '\\'", "'%^' escape '\\'", "'%a\\%b\\_c\\\\d[e]f^g' escape '\\'", "'%漢字\\%' escape '\\'" }),
            // PostgreSQL, Prefix
            (pg, LikePattern.Prefix, false, new[] { "%", "abc%", "\\%%", "\\_%", "\\\\%", "[%", "]%", "^%", "a\\%b\\_c\\\\d[e]f^g%", "漢字\\%%" }),
            (pg, LikePattern.Prefix, true, new[] { "'%' escape '\\'", "'abc%' escape '\\'", "'\\%%' escape '\\'", "'\\_%' escape '\\'", "'\\\\%' escape '\\'", "'[%' escape '\\'", "']%' escape '\\'", "'^%' escape '\\'", "'a\\%b\\_c\\\\d[e]f^g%' escape '\\'", "'漢字\\%%' escape '\\'" }),
            // PostgreSQL, Contains
            (pg, LikePattern.Contains, false, new[] { "%%", "%abc%", "%\\%%", "%\\_%", "%\\\\%", "%[%", "%]%", "%^%", "%a\\%b\\_c\\\\d[e]f^g%", "%漢字\\%%" }),
            (pg, LikePattern.Contains, true, new[] { "'%%' escape '\\'", "'%abc%' escape '\\'", "'%\\%%' escape '\\'", "'%\\_%' escape '\\'", "'%\\\\%' escape '\\'", "'%[%' escape '\\'", "'%]%' escape '\\'", "'%^%' escape '\\'", "'%a\\%b\\_c\\\\d[e]f^g%' escape '\\'", "'%漢字\\%%' escape '\\'" }),

            // SQL Server, None
            (ms, LikePattern.None, false, new[] { "", "abc", "\\%", "\\_", "\\\\", "\\[", "\\]", "^", "a\\%b\\_c\\\\d\\[e\\]f^g", "漢字\\%" }),
            (ms, LikePattern.None, true, new[] { "N'' escape '\\'", "N'abc' escape '\\'", "N'\\%' escape '\\'", "N'\\_' escape '\\'", "N'\\\\' escape '\\'", "N'\\[' escape '\\'", "N'\\]' escape '\\'", "N'^' escape '\\'", "N'a\\%b\\_c\\\\d\\[e\\]f^g' escape '\\'", "N'漢字\\%' escape '\\'" }),
            // SQL Server, Suffix
            (ms, LikePattern.Suffix, false, new[] { "%", "%abc", "%\\%", "%\\_", "%\\\\", "%\\[", "%\\]", "%^", "%a\\%b\\_c\\\\d\\[e\\]f^g", "%漢字\\%" }),
            (ms, LikePattern.Suffix, true, new[] { "N'%' escape '\\'", "N'%abc' escape '\\'", "N'%\\%' escape '\\'", "N'%\\_' escape '\\'", "N'%\\\\' escape '\\'", "N'%\\[' escape '\\'", "N'%\\]' escape '\\'", "N'%^' escape '\\'", "N'%a\\%b\\_c\\\\d\\[e\\]f^g' escape '\\'", "N'%漢字\\%' escape '\\'" }),
            // SQL Server, Prefix
            (ms, LikePattern.Prefix, false, new[] { "%", "abc%", "\\%%", "\\_%", "\\\\%", "\\[%", "\\]%", "^%", "a\\%b\\_c\\\\d\\[e\\]f^g%", "漢字\\%%" }),
            (ms, LikePattern.Prefix, true, new[] { "N'%' escape '\\'", "N'abc%' escape '\\'", "N'\\%%' escape '\\'", "N'\\_%' escape '\\'", "N'\\\\%' escape '\\'", "N'\\[%' escape '\\'", "N'\\]%' escape '\\'", "N'^%' escape '\\'", "N'a\\%b\\_c\\\\d\\[e\\]f^g%' escape '\\'", "N'漢字\\%%' escape '\\'" }),
            // SQL Server, Contains
            (ms, LikePattern.Contains, false, new[] { "%%", "%abc%", "%\\%%", "%\\_%", "%\\\\%", "%\\[%", "%\\]%", "%^%", "%a\\%b\\_c\\\\d\\[e\\]f^g%", "%漢字\\%%" }),
            (ms, LikePattern.Contains, true, new[] { "N'%%' escape '\\'", "N'%abc%' escape '\\'", "N'%\\%%' escape '\\'", "N'%\\_%' escape '\\'", "N'%\\\\%' escape '\\'", "N'%\\[%' escape '\\'", "N'%\\]%' escape '\\'", "N'%^%' escape '\\'", "N'%a\\%b\\_c\\\\d\\[e\\]f^g%' escape '\\'", "N'%漢字\\%%' escape '\\'" }),

            // Oracle, None
            (ora, LikePattern.None, false, new[] { "", "abc", "\\%", "\\_", "\\\\", "[", "]", "^", "a\\%b\\_c\\\\d[e]f^g", "漢字\\%" }),
            (ora, LikePattern.None, true, new[] { "'' ESCAPE '\\'", "'abc' ESCAPE '\\'", "'\\%' ESCAPE '\\'", "'\\_' ESCAPE '\\'", "'\\\\' ESCAPE '\\'", "'[' ESCAPE '\\'", "']' ESCAPE '\\'", "'^' ESCAPE '\\'", "'a\\%b\\_c\\\\d[e]f^g' ESCAPE '\\'", "'漢字\\%' ESCAPE '\\'" }),
            // Oracle, Suffix
            (ora, LikePattern.Suffix, false, new[] { "%", "%abc", "%\\%", "%\\_", "%\\\\", "%[", "%]", "%^", "%a\\%b\\_c\\\\d[e]f^g", "%漢字\\%" }),
            (ora, LikePattern.Suffix, true, new[] { "'%' ESCAPE '\\'", "'%abc' ESCAPE '\\'", "'%\\%' ESCAPE '\\'", "'%\\_' ESCAPE '\\'", "'%\\\\' ESCAPE '\\'", "'%[' ESCAPE '\\'", "'%]' ESCAPE '\\'", "'%^' ESCAPE '\\'", "'%a\\%b\\_c\\\\d[e]f^g' ESCAPE '\\'", "'%漢字\\%' ESCAPE '\\'" }),
            // Oracle, Prefix
            (ora, LikePattern.Prefix, false, new[] { "%", "abc%", "\\%%", "\\_%", "\\\\%", "[%", "]%", "^%", "a\\%b\\_c\\\\d[e]f^g%", "漢字\\%%" }),
            (ora, LikePattern.Prefix, true, new[] { "'%' ESCAPE '\\'", "'abc%' ESCAPE '\\'", "'\\%%' ESCAPE '\\'", "'\\_%' ESCAPE '\\'", "'\\\\%' ESCAPE '\\'", "'[%' ESCAPE '\\'", "']%' ESCAPE '\\'", "'^%' ESCAPE '\\'", "'a\\%b\\_c\\\\d[e]f^g%' ESCAPE '\\'", "'漢字\\%%' ESCAPE '\\'" }),
            // Oracle, Contains
            (ora, LikePattern.Contains, false, new[] { "%%", "%abc%", "%\\%%", "%\\_%", "%\\\\%", "%[%", "%]%", "%^%", "%a\\%b\\_c\\\\d[e]f^g%", "%漢字\\%%" }),
            (ora, LikePattern.Contains, true, new[] { "'%%' ESCAPE '\\'", "'%abc%' ESCAPE '\\'", "'%\\%%' ESCAPE '\\'", "'%\\_%' ESCAPE '\\'", "'%\\\\%' ESCAPE '\\'", "'%[%' ESCAPE '\\'", "'%]%' ESCAPE '\\'", "'%^%' ESCAPE '\\'", "'%a\\%b\\_c\\\\d[e]f^g%' ESCAPE '\\'", "'%漢字\\%%' ESCAPE '\\'" }),
        };

        var failures = new List<string>();
        foreach (var row in rows)
        {
            for (int i = 0; i < inputs.Length; i++)
            {
                string got = row.Dialect.MakeLikePattern(inputs[i], row.Mode, row.Quoted);
                if (got != row.Want[i])
                {
                    failures.Add(row.Dialect.Name + " mode=" + row.Mode + " quoted=" + row.Quoted
                        + " input=[" + inputs[i] + "]: got [" + got + "] want [" + row.Want[i] + "]");
                }
            }
        }

        Assert.Empty(failures);
    }
}
