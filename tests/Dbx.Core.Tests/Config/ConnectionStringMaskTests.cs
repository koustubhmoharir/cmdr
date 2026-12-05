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
        // The builder rebuilds the string: keywords come out lower-cased, which is the same keyword.
        Assert.Equal("server=db;password=********", ConnectionStringMask.Mask(KnownProviders.SqlServer, "Server=db;Password=s3cret-value"));
    }

    [Fact]
    public void A_value_with_semicolons_and_both_quote_kinds_is_hidden()
    {
        string masked = ConnectionStringMask.Mask(KnownProviders.SqlServer, "Server=db;Password='x;y\"z';User Id=sa");

        Assert.Equal("server=db;password=********;user id=sa", masked);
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
        Assert.Equal("password=********;host=db", masked);
    }

    [Fact]
    public void The_synonym_PWD_is_hidden_for_SQL_Server_and_by_the_name_rule_for_any_provider()
    {
        Assert.Equal("server=db;pwd=********", ConnectionStringMask.Mask(KnownProviders.SqlServer, "Server=db;PWD=pwd-value"));
        Assert.Equal("host=db;pwd=********", ConnectionStringMask.Mask(null, "Host=db;Pwd=pwd-value"));
    }

    [Fact]
    public void Sensitive_looking_keywords_that_no_provider_lists_are_hidden()
    {
        string text = "Host=db;ApiToken=tok-value;Client Secret=sec-value;AccessKeyId=key-value;pass=pass-value;Host2=visible";

        string masked = ConnectionStringMask.Mask(KnownProviders.PostgreSql, text);

        Assert.Equal("host=db;apitoken=********;client secret=********;accesskeyid=********;pass=********;host2=visible", masked);
        foreach (string secret in new[] { "tok-value", "sec-value", "key-value", "pass-value" })
        {
            Assert.DoesNotContain(secret, masked, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_single_placeholder_is_shown_as_written()
    {
        Assert.Equal(
            "host=db;password=${aws-secret:dev/db#password}",
            ConnectionStringMask.Mask(KnownProviders.PostgreSql, "Host=db;Password=${aws-secret:dev/db#password}"));
    }

    [Fact]
    public void A_value_that_mixes_a_placeholder_with_text_is_hidden()
    {
        string masked = ConnectionStringMask.Mask(KnownProviders.PostgreSql, "Host=db;Password=prefix-${aws-secret:dev/db#password}");

        Assert.Equal("host=db;password=********", masked);
        Assert.DoesNotContain("prefix", masked, StringComparison.Ordinal);
    }

    [Fact]
    public void A_value_with_two_placeholders_is_hidden()
    {
        string masked = ConnectionStringMask.Mask(KnownProviders.PostgreSql, "Password=${aws-secret:a#b}${aws-secret:c#d}");

        Assert.Equal("password=********", masked);
    }

    [Fact]
    public void An_empty_value_has_nothing_to_hide_and_the_builder_rebuilds_the_string_without_it()
    {
        // The generic builder drops a keyword whose value is empty when it rebuilds the string. Nothing is shown for it, and nothing leaks.
        Assert.Equal("host=db", ConnectionStringMask.Mask(KnownProviders.PostgreSql, "Host=db;Password="));
    }

    [Fact]
    public void A_host_and_other_keywords_are_shown()
    {
        Assert.Equal(
            "host=db.example;database=sk;port=5432",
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
        Assert.Equal("host=db;password=********", ConnectionStringMask.Mask(null, "Host=db;Password=nul-provider-value"));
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
        var provider = new ProviderInfo("Test.Provider", "Test", ["Account Code"], null);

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
}
