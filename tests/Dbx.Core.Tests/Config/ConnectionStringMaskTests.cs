using Microsoft.Data.SqlClient;
using Dbx.Core.Config;
using Dbx.Core.Providers;

namespace Dbx.Core.Tests.Config;

/// <summary>
/// Masking a connection string before it is shown. The password values must not appear in the output for any shape of input; a single
/// placeholder is shown as written, an empty value stays empty, and a string that does not parse is shown as a fixed text.
/// </summary>
public class ConnectionStringMaskTests
{
    private const string Hidden = "********";

    [Fact]
    public void A_password_value_is_hidden()
    {
        // The text is kept as written: the keywords keep their case and only the value is replaced.
        Assert.Equal("Server=db;Password=********", ConnectionStringMask.Mask(KnownProviders.SqlServer, "Server=db;Password=s3cret-value"));
    }

    [Fact]
    public void A_value_with_semicolons_and_both_quote_kinds_is_hidden()
    {
        string masked = ConnectionStringMask.Mask(KnownProviders.SqlServer, "Server=db;Password='x;y\"z';User Id=sa");

        Assert.Equal("Server=db;Password=********;User Id=sa", masked);
        Assert.DoesNotContain("x;y", masked, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("PASSWORD=p-one-value")]
    [InlineData("password=p-one-value")]
    [InlineData("Password=p-one-value")]
    [InlineData("  Password  =p-one-value")]
    [InlineData("Password=p-one-value ")]
    public void Keyword_case_and_spaces_around_the_keyword_do_not_stop_the_hiding(string part)
    {
        string masked = ConnectionStringMask.Mask(KnownProviders.PostgreSql, $"Host=db;{part}");

        Assert.DoesNotContain("p-one-value", masked, StringComparison.Ordinal);
        Assert.Contains(Hidden, masked, StringComparison.Ordinal);
    }

    [Fact]
    public void Duplicate_keywords_hide_every_value_the_builder_keeps_and_the_one_it_drops()
    {
        string masked = ConnectionStringMask.Mask(KnownProviders.PostgreSql, "Password=dup-first;Host=db;Password=dup-second");

        Assert.DoesNotContain("dup-first", masked, StringComparison.Ordinal);
        Assert.DoesNotContain("dup-second", masked, StringComparison.Ordinal);
        Assert.Equal("Password=********;Host=db;Password=********", masked);
    }

    [Fact]
    public void The_synonym_PWD_is_hidden_for_SQL_Server_and_by_the_name_rule_for_any_provider()
    {
        Assert.Equal("Server=db;PWD=********", ConnectionStringMask.Mask(KnownProviders.SqlServer, "Server=db;PWD=pwd-value"));
        Assert.Equal("Host=db;Pwd=********", ConnectionStringMask.Mask(null, "Host=db;Pwd=pwd-value"));
    }

    [Fact]
    public void Sensitive_looking_keywords_that_no_provider_lists_are_hidden()
    {
        string text = "Host=db;ApiToken=tok-value;Client Secret=sec-value;AccessKeyId=key-value;pass=pass-value;Host2=visible";

        string masked = ConnectionStringMask.Mask(KnownProviders.PostgreSql, text);

        Assert.Equal("Host=db;ApiToken=********;Client Secret=********;AccessKeyId=********;pass=********;Host2=visible", masked);
        foreach (string secret in new[] { "tok-value", "sec-value", "key-value", "pass-value" })
        {
            Assert.DoesNotContain(secret, masked, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_single_placeholder_is_shown_as_written()
    {
        Assert.Equal(
            "Host=db;Password=${aws-secret:dev/db#password}",
            ConnectionStringMask.Mask(KnownProviders.PostgreSql, "Host=db;Password=${aws-secret:dev/db#password}"));
    }

    [Fact]
    public void A_value_that_mixes_a_placeholder_with_text_is_hidden()
    {
        string masked = ConnectionStringMask.Mask(KnownProviders.PostgreSql, "Host=db;Password=prefix-${aws-secret:dev/db#password}");

        Assert.Equal("Host=db;Password=********", masked);
        Assert.DoesNotContain("prefix", masked, StringComparison.Ordinal);
    }

    [Fact]
    public void A_value_with_two_placeholders_is_hidden()
    {
        string masked = ConnectionStringMask.Mask(KnownProviders.PostgreSql, "Password=${aws-secret:a#b}${aws-secret:c#d}");

        Assert.Equal("Password=********", masked);
    }

    [Fact]
    public void An_empty_value_stays_as_written_so_the_user_sees_that_no_password_is_set()
    {
        Assert.Equal("Host=db;Password=", ConnectionStringMask.Mask(KnownProviders.PostgreSql, "Host=db;Password="));
    }

    [Fact]
    public void A_host_and_other_keywords_are_shown()
    {
        Assert.Equal(
            "Host=db.example;Database=sk;Port=5432",
            ConnectionStringMask.Mask(KnownProviders.PostgreSql, "Host=db.example;Database=sk;Port=5432"));
    }

    [Theory]
    [InlineData("Host=db;Password")]
    [InlineData("Password=\"unterminated")]
    public void A_string_that_does_not_parse_is_shown_as_the_fixed_text(string text)
    {
        string masked = ConnectionStringMask.Mask(KnownProviders.PostgreSql, text);

        Assert.Equal("(invalid connection string)", masked);
        Assert.Equal("(invalid connection string)", ConnectionStringMask.Invalid);
    }

    [Fact]
    public void The_null_provider_still_hides_the_name_rule_keywords()
    {
        Assert.Equal("Host=db;Password=********", ConnectionStringMask.Mask(null, "Host=db;Password=nul-provider-value"));
    }

    [Theory]
    [InlineData("Password", true)]
    [InlineData("  password  ", true)]
    [InlineData("PWD", true)]
    [InlineData("pass", true)]
    [InlineData("Pass", true)]
    [InlineData("pwd", true)]
    [InlineData("Passfile", false)]
    [InlineData("Passwd2x", false)]
    [InlineData("secret", true)]
    [InlineData("client_secret", true)]
    [InlineData("x-token", true)]
    [InlineData("AccessKey", true)]
    [InlineData("access key", true)]
    [InlineData("access", false)]
    [InlineData("key", false)]
    [InlineData("Host", false)]
    [InlineData("Database", false)]
    [InlineData("", false)]
    public void IsSensitiveKeyword_follows_the_provider_list_and_the_name_rule(string keyword, bool expected)
    {
        Assert.Equal(expected, ConnectionStringMask.IsSensitiveKeyword(KnownProviders.PostgreSql, keyword));
        Assert.Equal(expected, ConnectionStringMask.IsSensitiveKeyword(null, keyword));
    }

    [Fact]
    public void The_provider_list_adds_its_own_password_keywords_to_the_name_rule()
    {
        // The known providers' keywords all match the name rule too, so a keyword that the rule does not match shows the list's effect.
        var provider = new ProviderInfo("Test.Provider", "Test", ["Account Code"], null, SqlClientFactory.Instance);

        Assert.True(ConnectionStringMask.IsSensitiveKeyword(provider, " account code "));
        Assert.False(ConnectionStringMask.IsSensitiveKeyword(null, "Account Code"));
        Assert.False(ConnectionStringMask.IsSensitiveKeyword(KnownProviders.PostgreSql, "Account Code"));
    }

    [Fact]
    public void PlainTextPasswordKeywords_names_the_sensitive_keywords_whose_value_is_plain_text()
    {
        IReadOnlyList<string> keywords = ConnectionStringMask.PlainTextPasswordKeywords(
            KnownProviders.SqlServer,
            "Server=db;Password=plain-one;PWD=${aws-secret:a#b};ApiToken=;Database=plain-two;Pass=plain-three");

        Assert.Equal(new[] { "password", "pass" }, keywords);
    }

    [Fact]
    public void PlainTextPasswordKeywords_of_an_unparsable_string_is_empty()
    {
        Assert.Empty(ConnectionStringMask.PlainTextPasswordKeywords(KnownProviders.PostgreSql, "Password"));
    }

    [Fact]
    public void Mask_keeps_the_text_as_written_and_replaces_only_the_hidden_raw_value()
    {
        Assert.Equal(
            "Server=db; User ID=sa; Password=********",
            ConnectionStringMask.Mask(KnownProviders.SqlServer, "Server=db; User ID=sa; Password='a;b''c'"));
        Assert.Equal(
            "  server = db ;Password = ******** ; Port=5432  ",
            ConnectionStringMask.Mask(KnownProviders.PostgreSql, "  server = db ;Password = \"x'y\" ; Port=5432  "));
    }

    [Fact]
    public void Mask_shows_a_placeholder_and_an_empty_password_as_written_in_the_kept_text()
    {
        Assert.Equal(
            "Server=db;Password=;User ID=${aws-secret:dev/db}",
            ConnectionStringMask.Mask(KnownProviders.SqlServer, "Server=db;Password=;User ID=${aws-secret:dev/db}"));
    }

    public static TheoryData<string, string> SecretCorpus => new()
    {
        { "Server=db; User ID=sa; Password='SECRET-1;a''b'", "SECRET-1" },
        { "Password=SECRET-2;Password=SECRET-2b", "SECRET-2" },
        { "Password=\"SECRET-3\"\t;Host=x;Password=\"SECRET-3\"", "SECRET-3" },
        { "  Password  =  'SECRET-4' ;", "SECRET-4" },
        { "Password=SECRET-5\tx;Port=1", "SECRET-5" },
        { "Host=x;Pwd=SECRET-6;;;Port=1", "SECRET-6" },
        { "Host=x;ApiSecret=SECRET-7 ;Port=1", "SECRET-7" },
        { "Password=SECRET-8;Password=", "SECRET-8" },
        { "Password=SECRET-9;Password=''", "SECRET-9" },
        { "Password=SECRET-10  ;Host=x", "SECRET-10" },
        { "Password=\"SECRET-11'\"\"x\"", "SECRET-11" },
        { "Host=x; Password = 'SECRET-12' ;Host2=y", "SECRET-12" },
        { "Server=db;Password=SECRET-13'x", "SECRET-13" },
        { "Server=db;Password==SECRET-14", "SECRET-14" },
        { "Api==Password=SECRET-15;Host=x", "SECRET-15" },
    };

    [Theory]
    [MemberData(nameof(SecretCorpus))]
    public void No_secret_value_appears_in_the_masked_text(string text, string secret)
    {
        string masked = ConnectionStringMask.Mask(KnownProviders.SqlServer, text);

        Assert.DoesNotContain(secret, masked, StringComparison.Ordinal);
    }

    [Fact]
    public void Unmask_of_the_unchanged_masked_text_returns_the_stored_string_byte_for_byte()
    {
        const string stored = "Server = db ; Password = 'a;b''c' ;";
        string masked = ConnectionStringMask.Mask(KnownProviders.SqlServer, stored);

        Assert.Equal(stored, ConnectionStringMask.Unmask(KnownProviders.SqlServer, stored, masked));
    }

    [Fact]
    public void Editing_another_keyword_keeps_the_stored_password_raw_text_with_its_quoting()
    {
        Assert.Equal(
            "Server=other;Password='a;b''c'",
            ConnectionStringMask.Unmask(KnownProviders.SqlServer, "Server=db;Password='a;b''c'", "Server=other;Password=********"));
    }

    [Fact]
    public void A_typed_password_replaces_the_stored_one()
    {
        Assert.Equal(
            "Server=db;Password=new-pw",
            ConnectionStringMask.Unmask(KnownProviders.SqlServer, "Server=db;Password='a;b''c'", "Server=db;Password=new-pw"));
    }

    [Fact]
    public void Removing_the_keyword_removes_the_password()
    {
        Assert.Equal("Server=db", ConnectionStringMask.Unmask(KnownProviders.SqlServer, "Server=db;Password='a;b''c'", "Server=db"));
    }

    [Fact]
    public void Hidden_text_is_substituted_only_for_sensitive_keywords_and_other_text_is_kept_as_typed()
    {
        Assert.Equal(
            "Host=********;Password='a;b''c'",
            ConnectionStringMask.Unmask(KnownProviders.SqlServer, "Server=db;Password='a;b''c'", "Host=********;Password=********"));
    }

    [Fact]
    public void A_duplicate_hidden_value_takes_the_stored_password_unless_a_later_value_is_typed()
    {
        Assert.Equal(
            "Password='a;b''c';Password=typed",
            ConnectionStringMask.Unmask(KnownProviders.SqlServer, "Password='a;b''c'", "Password=********;Password=typed"));
    }

    [Fact]
    public void Hidden_value_for_a_keyword_without_a_stored_password_is_an_error_that_names_the_keyword()
    {
        var absent = Assert.Throws<DbxException>(
            () => ConnectionStringMask.Unmask(KnownProviders.SqlServer, "Server=db", "Server=db;Password=********"));
        Assert.Equal(
            "keyword 'Password' shows ******** but no password is stored for it; type the password or remove the keyword",
            absent.Message);

        var empty = Assert.Throws<DbxException>(
            () => ConnectionStringMask.Unmask(KnownProviders.SqlServer, "Server=db;Password=", "Server=db;Password=********"));
        Assert.Equal(absent.Message, empty.Message);
    }

    [Fact]
    public void Keyword_case_may_differ_between_the_edited_and_the_stored_text()
    {
        Assert.Equal(
            "Server=db;password='p;w'",
            ConnectionStringMask.Unmask(KnownProviders.SqlServer, "Server=db;PASSWORD='p;w'", "Server=db;password=********"));
    }

    [Fact]
    public void Error_messages_contain_no_password_text()
    {
        const string stored = "Server=db;Password=sekret-pw";

        var invalid = Assert.Throws<DbxException>(
            () => ConnectionStringMask.Unmask(KnownProviders.SqlServer, stored, "Server=db;Password='sekret-pw"));
        Assert.Equal("the connection string is not a valid connection string", invalid.Message);
        Assert.DoesNotContain("sekret", invalid.Message, StringComparison.Ordinal);

        var absent = Assert.Throws<DbxException>(
            () => ConnectionStringMask.Unmask(KnownProviders.SqlServer, "Server=db", "Server=db;Password=********"));
        Assert.DoesNotContain("sekret", absent.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WithValue_replaces_the_last_occurrence_and_removes_the_earlier_ones_with_their_separators()
    {
        Assert.Equal("Host=db;Password=c", ConnectionStringMask.WithValue("Password=a;Host=db;Password=b", "Password", "c"));
    }

    [Fact]
    public void WithValue_replaces_in_place_and_matches_the_keyword_ignoring_case_and_spaces()
    {
        Assert.Equal("Server=db;Password=new;Port=1", ConnectionStringMask.WithValue("Server=db;Password=old;Port=1", "Password", "new"));
        Assert.Equal("Server=db;PASSWORD=new", ConnectionStringMask.WithValue("Server=db;PASSWORD=old", " password ", "new"));
    }

    [Fact]
    public void WithValue_appends_with_one_separator_only_when_needed()
    {
        Assert.Equal("Server=db;Password=new", ConnectionStringMask.WithValue("Server=db", "Password", "new"));
        Assert.Equal("Server=db;Password=new", ConnectionStringMask.WithValue("Server=db;", "Password", "new"));
        Assert.Equal("Server=db;  Password=new", ConnectionStringMask.WithValue("Server=db;  ", "Password", "new"));
        Assert.Equal("Password=new", ConnectionStringMask.WithValue("", "Password", "new"));
    }

    [Fact]
    public void WithValue_quotes_a_value_that_needs_it_and_the_builder_reads_it_back()
    {
        Assert.Equal("Server=db;Password=\"a;b\"", ConnectionStringMask.WithValue("Server=db", "Password", "a;b"));
        Assert.Equal("Server=db;Password=\"it's\"", ConnectionStringMask.WithValue("Server=db", "Password", "it's"));
        Assert.Equal("Server=db;Password='a\"b'", ConnectionStringMask.WithValue("Server=db", "Password", "a\"b"));
        Assert.Equal("Server=db;Password=\" x\"", ConnectionStringMask.WithValue("Server=db", "Password", " x"));
        Assert.Equal("Server=db;Password=\"a'b\"\"c\"", ConnectionStringMask.WithValue("Server=db", "Password", "a'b\"c"));
    }

    [Fact]
    public void WithValue_escapes_an_equals_sign_in_the_keyword_and_an_empty_value_leaves_no_value()
    {
        Assert.Equal("Server=db;a==b=v", ConnectionStringMask.WithValue("Server=db", "a=b", "v"));
        Assert.Equal("Password=", ConnectionStringMask.WithValue("Password=old", "Password", ""));
    }

    [Fact]
    public void WithValue_of_a_string_that_does_not_parse_or_an_empty_keyword_is_an_error_without_text()
    {
        var invalid = Assert.Throws<DbxException>(() => ConnectionStringMask.WithValue("Password='secret-v", "Host", "x"));
        Assert.Equal("the connection string is not a valid connection string", invalid.Message);
        Assert.DoesNotContain("secret-v", invalid.Message, StringComparison.Ordinal);

        Assert.Throws<DbxException>(() => ConnectionStringMask.WithValue("Host=db", "  ", "x"));
    }
}
