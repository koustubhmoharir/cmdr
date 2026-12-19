using Dbx.Core.Language;
using Dbx.Core.Providers;
using Dbx.Tui;
using Microsoft.Data.SqlClient;
using Terminal.Gui.Drawing;
using Terminal.Gui.Editor.Document;
using Terminal.Gui.Editor.Highlighting;

namespace Dbx.Tests;

/// <summary>
/// The SQL highlighting grammars, tested without a terminal: a <see cref="DocumentHighlighter"/> over a <see cref="TextDocument"/>, with the
/// colour name of each run of text asserted per line. Where sections overlap (nested comments), the innermost section (the last one that
/// covers a character) gives the colour of the character.
/// </summary>
public sealed class SqlHighlightingTests
{
    /// <summary>The SQL Server definition, from the provider the application uses for it.</summary>
    private static readonly IHighlightingDefinition SqlServer = SqlHighlighting.For(KnownProviders.SqlServer)!;

    /// <summary>The PostgreSQL definition, from the provider the application uses for it.</summary>
    private static readonly IHighlightingDefinition PostgreSql = SqlHighlighting.For(KnownProviders.PostgreSql)!;

    [Fact]
    public void Oracle_highlights_vocabulary_and_quoted_text()
    {
        var oracle = SqlHighlighting.For(KnownProviders.Oracle)!;
        Assert.Equal(new[] { ("select", "Keyword"), ("nvl", "Function"), ("'x'", "String"), ("from", "Keyword"), ("\"Table\"", "QuotedName"), ("-- comment", "Comment") },
            Single(oracle, "select nvl('x', col) from \"Table\" -- comment"));
    }

    /// <summary>The colour names of the grammars, each with the Terminal.Gui role it names.</summary>
    public static TheoryData<string, VisualRole> ColourRoles => new()
    {
        { "Comment", VisualRole.CodeComment },
        { "String", VisualRole.CodeString },
        { "QuotedName", VisualRole.CodeIdentifier },
        { "Number", VisualRole.CodeNumber },
        { "Keyword", VisualRole.CodeKeyword },
        { "Function", VisualRole.CodeFunctionName },
        { "Type", VisualRole.CodeType },
        { "Variable", VisualRole.CodeAttribute },
        { "Placeholder", VisualRole.CodePreprocessor },
    };

    [Theory]
    [MemberData(nameof(ColourRoles))]
    public void Each_colour_names_its_role_in_both_grammars(string colour, VisualRole role)
    {
        Assert.Equal(role, SqlServer.GetNamedColor(colour)?.Role);
        Assert.Equal(role, PostgreSql.GetNamedColor(colour)?.Role);
    }

    [Fact]
    public void The_example_of_the_design_is_highlighted()
    {
        Assert.Equal(
            new[] { ("select", "Keyword"), ("N'a''b'", "String"), ("-- x", "Comment") },
            Single(SqlServer, "select N'a''b' -- x"));
    }

    [Fact]
    public void Keywords_match_in_any_case()
    {
        Assert.Equal(
            new[] { ("SELECT", "Keyword"), ("Select", "Keyword"), ("sElEcT", "Keyword") },
            Single(SqlServer, "SELECT Select sElEcT"));
    }

    [Fact]
    public void A_function_is_coloured_only_when_a_parenthesis_follows_and_the_parenthesis_is_not()
    {
        Assert.Equal(new[] { ("count", "Function") }, Single(SqlServer, "count(x)"));
        Assert.Equal(new[] { ("count", "Function") }, Single(SqlServer, "count (x)"));
        Assert.Equal(new[] { ("count", "Function") }, Single(SqlServer, "count  \t("));
        Assert.Equal(new[] { ("select", "Keyword"), ("from", "Keyword") }, Single(SqlServer, "select count from t"));
        Assert.Equal(new[] { ("select", "Keyword"), ("from", "Keyword") }, Single(PostgreSql, "select count from t"));
    }

    [Fact]
    public void A_type_and_a_number_inside_a_cast()
    {
        Assert.Equal(
            new[] { ("cast", "Function"), ("as", "Keyword"), ("nvarchar", "Type"), ("10", "Number") },
            Single(SqlServer, "cast(x as nvarchar(10))"));
    }

    [Fact]
    public void A_keyword_inside_a_longer_name_is_not_coloured()
    {
        Assert.Empty(Single(SqlServer, "selection fromage"));
        Assert.Empty(Single(PostgreSql, "selection fromage"));
    }

    [Fact]
    public void Line_comments_run_to_the_end_of_their_line()
    {
        Assert.Equal(
            new[] { ("select", "Keyword"), ("-- a comment", "Comment") },
            Single(SqlServer, "select -- a comment"));
        var lines = Lines(SqlServer, "-- one\nselect");
        Assert.Equal(new[] { ("-- one", "Comment") }, lines[0]);
        Assert.Equal(new[] { ("select", "Keyword") }, lines[1]);
    }

    [Fact]
    public void A_block_comment_spans_lines()
    {
        var lines = Lines(SqlServer, "/* a\n b */ select");
        Assert.Equal(new[] { ("/* a", "Comment") }, lines[0]);
        Assert.Equal(new[] { (" b */", "Comment"), ("select", "Keyword") }, lines[1]);
    }

    [Fact]
    public void Block_comments_nest()
    {
        Assert.Equal(
            new[] { ("/* a /* b */ c */", "Comment"), ("select", "Keyword") },
            Single(SqlServer, "/* a /* b */ c */ select"));
        Assert.Equal(
            new[] { ("/* a /* b /* c */ d */ e */", "Comment") },
            Single(PostgreSql, "/* a /* b /* c */ d */ e */"));
    }

    [Fact]
    public void A_string_spans_lines_and_ends_at_its_quote()
    {
        var lines = Lines(SqlServer, "select 'a\nb' x");
        Assert.Equal(new[] { ("select", "Keyword"), ("'a", "String") }, lines[0]);
        Assert.Equal(new[] { ("b'", "String") }, lines[1]);
    }

    [Fact]
    public void A_doubled_quote_does_not_end_a_string()
    {
        Assert.Equal(new[] { ("'it''s'", "String") }, Single(SqlServer, "'it''s' x"));
        Assert.Equal(new[] { ("'it''s'", "String") }, Single(PostgreSql, "'it''s' x"));
        Assert.Equal(new[] { ("'a'' b'", "String") }, Single(SqlServer, "'a'' b' x"));
        Assert.Equal(new[] { ("''", "String") }, Single(SqlServer, "'' x"));
    }

    [Fact]
    public void SQL_Server_national_strings_include_the_N()
    {
        Assert.Equal(new[] { ("N'a''b'", "String") }, Single(SqlServer, "N'a''b'"));
        Assert.Equal(new[] { ("n'x'", "String") }, Single(SqlServer, "n'x'"));
    }

    [Fact]
    public void SQL_Server_bracketed_names_double_the_closing_bracket()
    {
        Assert.Equal(new[] { ("[a]]b]", "QuotedName") }, Single(SqlServer, "[a]]b] x"));
        Assert.Equal(new[] { ("[]]]", "QuotedName") }, Single(SqlServer, "[]]] x"));
        Assert.Equal(new[] { ("[a]]]", "QuotedName"), ("[b]", "QuotedName") }, Single(SqlServer, "[a]]] [b]"));
    }

    [Fact]
    public void A_quoted_name_that_is_only_an_escaped_quote_ends_after_it()
    {
        Assert.Equal(new[] { ("\"\"\"\"", "QuotedName") }, Single(SqlServer, "\"\"\"\" x"));
        Assert.Equal(new[] { ("\"\"\"\"", "QuotedName") }, Single(PostgreSql, "\"\"\"\" x"));
    }

    [Fact]
    public void PostgreSQL_empty_and_quote_only_E_strings_end_at_their_quote()
    {
        Assert.Equal(new[] { ("E''", "String"), ("from", "Keyword") }, Single(PostgreSql, "E'' from"));
        Assert.Equal(new[] { ("E''''", "String"), ("from", "Keyword") }, Single(PostgreSql, "E'''' from"));
        Assert.Equal(new[] { ("E'\\\\'", "String"), ("from", "Keyword") }, Single(PostgreSql, "E'\\\\' from"));
    }

    [Fact]
    public void A_bracketed_name_of_a_keyword_or_a_function_is_a_name()
    {
        Assert.Equal(new[] { ("[count]", "QuotedName"), ("from", "Keyword") }, Single(SqlServer, "[count] from"));
    }

    [Fact]
    public void SQL_Server_double_quoted_names_double_the_quote()
    {
        Assert.Equal(new[] { ("\"a\"\"b\"", "QuotedName") }, Single(SqlServer, "\"a\"\"b\" x"));
        Assert.Equal(new[] { ("\"a\"\"b\"", "QuotedName") }, Single(PostgreSql, "\"a\"\"b\" x"));
    }

    [Fact]
    public void SQL_Server_variables_and_the_rowcount_variable()
    {
        Assert.Equal(new[] { ("@v", "Variable"), ("@@rowcount", "Variable") }, Single(SqlServer, "@v @@rowcount"));
    }

    [Fact]
    public void SQL_Server_binary_literals_are_numbers()
    {
        Assert.Equal(new[] { ("0x1F", "Number") }, Single(SqlServer, "0x1F"));
    }

    [Fact]
    public void Numbers_include_fractions_exponents_and_leading_points()
    {
        Assert.Equal(
            new[] { ("12", "Number"), ("1.5", "Number"), (".5", "Number"), ("1e-3", "Number") },
            Single(SqlServer, "12 1.5 .5 1e-3"));
        Assert.Equal(
            new[] { ("12", "Number"), ("1.5", "Number"), (".5", "Number"), ("1e-3", "Number") },
            Single(PostgreSql, "12 1.5 .5 1e-3"));
    }

    [Fact]
    public void Digits_inside_a_name_are_not_numbers()
    {
        Assert.Empty(Single(SqlServer, "a1 t2.col"));
        Assert.Empty(Single(PostgreSql, "a1 t2.col"));
    }

    [Fact]
    public void PostgreSQL_E_strings_take_backslash_escapes()
    {
        Assert.Equal(new[] { ("E'a\\'b'", "String") }, Single(PostgreSql, "E'a\\'b' x"));
        Assert.Equal(new[] { ("e'a''b'", "String") }, Single(PostgreSql, "e'a''b' x"));
    }

    [Fact]
    public void PostgreSQL_plain_strings_end_at_the_second_quote_after_a_backslash()
    {
        Assert.Equal(new[] { ("'a\\'", "String") }, Single(PostgreSql, "'a\\' x"));
    }

    [Fact]
    public void PostgreSQL_double_dollar_quoting_ends_only_at_double_dollar()
    {
        Assert.Equal(new[] { ("$$ a $x$ b $$", "String") }, Single(PostgreSql, "$$ a $x$ b $$"));
    }

    [Fact]
    public void PostgreSQL_a_common_tag_spans_lines_and_ends_at_the_same_tag()
    {
        var lines = Lines(PostgreSql, "$function$ a\n$$ x $$ y\nz $function$ w");
        Assert.Equal(new[] { ("$function$ a", "String") }, lines[0]);
        Assert.Equal(new[] { ("$$ x $$ y", "String") }, lines[1]);
        Assert.Equal(new[] { ("z $function$", "String") }, lines[2]);
    }

    [Fact]
    public void PostgreSQL_a_common_tag_ends_at_the_second_occurrence_of_itself()
    {
        Assert.Equal(new[] { ("$fn$ a $fn$", "String") }, Single(PostgreSql, "$fn$ a $fn$"));
        Assert.Equal(new[] { ("$fn$ a $$ b $fn$", "String") }, Single(PostgreSql, "$fn$ a $$ b $fn$"));
    }

    [Fact]
    public void PostgreSQL_a_common_tag_is_case_sensitive()
    {
        Assert.Equal(new[] { ("$fn$ a $FN$ b $fn$", "String") }, Single(PostgreSql, "$fn$ a $FN$ b $fn$"));
    }

    [Fact]
    public void PostgreSQL_an_unknown_tag_in_other_case_is_a_generic_tag_that_ends_at_the_next_dollar_tag()
    {
        Assert.Equal(
            new[] { ("$Fn$ a $fn$", "String"), ("$Fn$", "String") },
            Single(PostgreSql, "$Fn$ a $fn$ b $Fn$"));
    }

    [Fact]
    public void PostgreSQL_an_unknown_tag_ends_at_its_second_occurrence()
    {
        Assert.Equal(new[] { ("$zz$ a $zz$", "String") }, Single(PostgreSql, "$zz$ a $zz$"));
    }

    [Fact]
    public void PostgreSQL_a_positional_parameter_is_a_variable_and_not_a_dollar_quote()
    {
        Assert.Equal(new[] { ("$1", "Variable") }, Single(PostgreSql, "$1"));
        Assert.Equal(new[] { ("$1", "Variable"), ("$12", "Variable") }, Single(PostgreSql, "$1 $12"));
    }

    [Fact]
    public void Placeholders_in_code_are_coloured()
    {
        Assert.Equal(
            new[] { ("select", "Keyword"), ("{{x}}", "Placeholder") },
            Single(SqlServer, "select {{x}}"));
        Assert.Equal(
            new[] { ("select", "Keyword"), ("{{.schema}}", "Placeholder") },
            Single(PostgreSql, "select {{.schema}}"));
    }

    [Fact]
    public void Placeholders_in_a_string_are_coloured()
    {
        Assert.Equal(
            new[] { ("'a ", "String"), ("{{x}}", "Placeholder"), (" b'", "String") },
            Single(SqlServer, "'a {{x}} b'"));
        Assert.Equal(
            new[] { ("N'", "String"), ("{{x}}", "Placeholder"), ("'", "String") },
            Single(SqlServer, "N'{{x}}'"));
    }

    [Fact]
    public void Placeholders_in_a_comment_are_coloured()
    {
        Assert.Equal(
            new[] { ("-- ", "Comment"), ("{{x}}", "Placeholder") },
            Single(SqlServer, "-- {{x}}"));
        Assert.Equal(
            new[] { ("/* ", "Comment"), ("{{x}}", "Placeholder"), (" */", "Comment") },
            Single(SqlServer, "/* {{x}} */"));
    }

    [Fact]
    public void Placeholders_in_a_quoted_name_are_coloured()
    {
        Assert.Equal(
            new[] { ("[a ", "QuotedName"), ("{{x}}", "Placeholder"), ("]", "QuotedName") },
            Single(SqlServer, "[a {{x}}]"));
        Assert.Equal(
            new[] { ("\"a ", "QuotedName"), ("{{x}}", "Placeholder"), ("\"", "QuotedName") },
            Single(PostgreSql, "\"a {{x}}\""));
    }

    [Fact]
    public void Placeholders_in_a_PostgreSQL_dollar_body_are_coloured()
    {
        Assert.Equal(
            new[] { ("$$ ", "String"), ("{{x}}", "Placeholder"), (" $$", "String") },
            Single(PostgreSql, "$$ {{x}} $$"));
        Assert.Equal(
            new[] { ("$fn$ ", "String"), ("{{x}}", "Placeholder"), (" $fn$", "String") },
            Single(PostgreSql, "$fn$ {{x}} $fn$"));
    }

    [Fact]
    public void An_escaped_placeholder_is_not_one()
    {
        Assert.Empty(Single(SqlServer, "\\{{x}}"));
        Assert.Equal(new[] { ("'\\{{x}}'", "String") }, Single(SqlServer, "'\\{{x}}'"));
    }

    [Fact]
    public void An_unclosed_placeholder_runs_to_the_end_of_its_line()
    {
        Assert.Equal(new[] { ("select", "Keyword"), ("{{x y", "Placeholder") }, Single(SqlServer, "select {{x y"));
        Assert.Equal(
            new[] { ("{{x", "Placeholder") },
            Lines(SqlServer, "{{x\nselect").First());
    }

    [Fact]
    public void Each_SQL_Server_keyword_is_a_keyword_in_any_case()
    {
        foreach (string word in SqlVocabulary.SqlServer.Keywords)
        {
            Assert.Equal(new[] { (word, "Keyword") }, Single(SqlServer, word));
            Assert.Equal(new[] { (word.ToUpperInvariant(), "Keyword") }, Single(SqlServer, word.ToUpperInvariant()));
        }
    }

    [Fact]
    public void Each_SQL_Server_type_is_a_type()
    {
        foreach (string word in SqlVocabulary.SqlServer.Types)
        {
            Assert.Equal(new[] { (word, "Type") }, Single(SqlServer, word));
        }
    }

    [Fact]
    public void Each_SQL_Server_function_is_a_function_before_a_parenthesis()
    {
        foreach (string word in SqlVocabulary.SqlServer.Functions)
        {
            Assert.Equal(new[] { (word, "Function") }, Single(SqlServer, word + "("));
        }
    }

    [Fact]
    public void Each_PostgreSQL_keyword_is_a_keyword_in_any_case()
    {
        foreach (string word in SqlVocabulary.PostgreSql.Keywords)
        {
            Assert.Equal(new[] { (word, "Keyword") }, Single(PostgreSql, word));
            Assert.Equal(new[] { (word.ToUpperInvariant(), "Keyword") }, Single(PostgreSql, word.ToUpperInvariant()));
        }
    }

    [Fact]
    public void Each_PostgreSQL_type_is_a_type()
    {
        foreach (string word in SqlVocabulary.PostgreSql.Types)
        {
            Assert.Equal(new[] { (word, "Type") }, Single(PostgreSql, word));
        }
    }

    [Fact]
    public void Each_PostgreSQL_function_is_a_function_before_a_parenthesis()
    {
        foreach (string word in SqlVocabulary.PostgreSql.Functions)
        {
            Assert.Equal(new[] { (word, "Function") }, Single(PostgreSql, word + "("));
        }
    }

    [Fact]
    public void For_returns_the_same_definition_on_every_call()
    {
        Assert.Same(SqlHighlighting.For(KnownProviders.SqlServer), SqlHighlighting.For(KnownProviders.SqlServer));
        Assert.Same(SqlHighlighting.For(KnownProviders.PostgreSql), SqlHighlighting.For(KnownProviders.PostgreSql));
        Assert.NotSame(SqlHighlighting.For(KnownProviders.SqlServer), SqlHighlighting.For(KnownProviders.PostgreSql));
    }

    [Fact]
    public void For_returns_null_for_a_provider_without_a_dialect()
    {
        var provider = new ProviderInfo("Test", "Test", [], null, SqlClientFactory.Instance);
        Assert.Null(SqlHighlighting.For(provider));
    }

    /// <summary>The runs of the one line of a text, as (text, colour name) pairs.</summary>
    private static List<(string Text, string Colour)> Single(IHighlightingDefinition definition, string text)
    {
        Assert.DoesNotContain('\n', text);
        return Lines(definition, text).Single();
    }

    /// <summary>The runs of each line of a text, as (text, colour name) pairs.</summary>
    private static List<List<(string Text, string Colour)>> Lines(IHighlightingDefinition definition, string text)
    {
        var document = new TextDocument(text);
        using var highlighter = new DocumentHighlighter(document, definition);
        var lines = new List<List<(string Text, string Colour)>>();
        for (int number = 1; number <= document.LineCount; number++)
        {
            lines.Add(Runs(document, highlighter.HighlightLine(number)));
        }

        return lines;
    }

    /// <summary>
    /// The runs of coloured text of a line. Each character takes the colour of the last section that covers it, so that overlapping
    /// sections of nested spans give the innermost colour; adjacent characters of one colour form one run, and uncoloured text is left out.
    /// </summary>
    private static List<(string Text, string Colour)> Runs(TextDocument document, HighlightedLine line)
    {
        int start = line.DocumentLine.Offset;
        string text = document.GetText(start, line.DocumentLine.Length);
        var colours = new string?[text.Length];
        foreach (HighlightedSection section in line.Sections)
        {
            for (int index = section.Offset - start; index < section.Offset - start + section.Length; index++)
            {
                colours[index] = section.Color.Name;
            }
        }

        var runs = new List<(string Text, string Colour)>();
        int at = 0;
        while (at < text.Length)
        {
            if (colours[at] is not { } colour)
            {
                at++;
                continue;
            }

            int end = at;
            while (end < text.Length && colours[end] == colour)
            {
                end++;
            }

            runs.Add((text[at..end], colour));
            at = end;
        }

        return runs;
    }
}
