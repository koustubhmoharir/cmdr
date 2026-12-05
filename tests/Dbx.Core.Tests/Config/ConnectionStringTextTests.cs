using System.Data.Common;
using System.Text;
using Dbx.Core.Config;

namespace Dbx.Core.Tests.Config;

/// <summary>
/// The tokenizer of connection strings. Its keys and values must be the builder's for every string it reads, and the spans must
/// cover exactly the keyword and the raw value, so that editing the text changes only what is edited. The builder is the oracle.
/// </summary>
public class ConnectionStringTextTests
{
    /// <summary>Strings the builder reads. Each must tokenize, with the builder's keys and values.</summary>
    public static TheoryData<string> AcceptedCorpus => new()
    {
        "Server=db;Password=x",
        "Server = db ; Password = x ;",
        "a==b=c;d=e",
        "a==b=c",
        "==x=y",
        "Password;Host=x",
        ";;Host=x;;",
        "  ;  ;",
        "Host=x;   ",
        "Host=x;   ;",
        "Host=x  ;  ",
        "Host=x;  ;;  ;Port=1",
        "Password='a;b''c'",
        "Password='a;b''c';Host=x",
        "Password=\"a'b\";Host=x",
        "Password='a\"b';Host=x",
        "Password=\"a\"\"b\";Host=x",
        "Password=ab'c;Host=x",
        "Password=ab\"c",
        "Password=a=b;Host=x",
        "Password=a==b;Host=x",
        "Password=  spaced  ;Host=x",
        "Password=  'lead';Host=x",
        "Password='x'   ",
        "Password='x' ;Host=y",
        "Password= ;Host=x",
        "Password=;Host=x",
        "Host=x;Password=''",
        "Host=x;Password=\"\";Port=1",
        "Password=''''",
        "Password='''';Host=x",
        "Password=\"''\"",
        "Password='\"\"'",
        "Host=é;Ünï=ß",
        "Host=😀;Pass😀=x",
        "Host=x\t;Port=1",
        "\tHost=x",
        "Host=x\u000b;Port=1",
        "Host=x ;Port=1",
        "Host=x;Host=y",
        "Host=x;HOST=y;host=z",
        "Host='x';Host=y",
        "Host=a ;Host=b ;Host=c",
        "User ID=a;User  ID=b",
        "User ID = a",
        "Pass word=x",
        "Host=x;Host=",
        "Host=;Host=x",
        "Host=x;Host=''",
        "Host=x;Host=  ;Port=1",
        "Password=x;Password='';Host=y",
        "Password=a\tb",
        "Password=x\"y",
        "Server=db;Password=${aws-secret:dev/db#password}",
        "Host=x;Password;Port=1",
        "Host = 'x' ; Port = 1",
    };

    /// <summary>Strings the builder rejects. The tokenizer must return null for each.</summary>
    public static TheoryData<string> RejectedCorpus => new()
    {
        "Password",
        "Host=x;Password",
        "=x",
        "   =x",
        "Host==x",
        "Password='abc",
        "Password=\"unterminated",
        "Password='a'b;Host=x",
        "Password='a' x;Host=x",
        "Password='a'\"\"",
        "Password=x'",
        "Password=x \"y\"",
        "Host=x;Password='a'\"\"",
        "Pass\tword=x",
        "Pass\u000bword=x",
        "Host=x;Password='a';Password",
    };

    [Theory]
    [MemberData(nameof(AcceptedCorpus))]
    public void Every_accepted_string_tokenizes_to_the_builder_keys_and_values(string text)
    {
        ConnectionStringText? parsed = ConnectionStringText.TryParse(text);

        Assert.NotNull(parsed);
        AssertAgreesWithBuilder(text, parsed);
    }

    [Theory]
    [MemberData(nameof(RejectedCorpus))]
    public void Every_string_the_builder_rejects_does_not_tokenize(string text)
    {
        Assert.Throws<ArgumentException>(() => new DbConnectionStringBuilder { ConnectionString = text });

        Assert.Null(ConnectionStringText.TryParse(text));
    }

    [Theory]
    [InlineData("Host=x\0")]
    [InlineData("Host=x;\0Port=1")]
    [InlineData("Password='a\0b'")]
    [InlineData("Host=a\u0001b")]
    [InlineData("Host=x\u007f")]
    public void Control_characters_other_than_white_space_are_not_tokenized(string text)
    {
        // The builder accepts some of these, so the tokenizer is stricter: the caller falls back to the builder.
        Assert.Null(ConnectionStringText.TryParse(text));
    }

    [Fact]
    public void Keyword_and_raw_value_spans_cover_exactly_the_keyword_and_the_value_with_its_quotes()
    {
        // S=0 e=1 r=2 v=3 e=4 r=5 ' '=6 '='=7 ' '=8 d=9 b=10 ' '=11 ';'=12 ' '=13 Password=14..21 ' '=22 '='=23 ' '=24 'a;b''c'=25..32 ' '=33 ';'=34
        const string text = "Server = db ; Password = 'a;b''c' ;";

        ConnectionStringText parsed = ConnectionStringText.TryParse(text)!;

        Assert.Equal(2, parsed.Entries.Count);
        ConnectionStringEntry server = parsed.Entries[0];
        Assert.Equal("Server", server.Keyword);
        Assert.Equal("server", server.Key);
        Assert.Equal("db", server.Value);
        Assert.Equal(new TextSpan(0, 6), server.KeywordSpan);
        Assert.Equal(new TextSpan(9, 2), server.ValueSpan);
        Assert.Equal(12, server.PairEnd);

        ConnectionStringEntry password = parsed.Entries[1];
        Assert.Equal("Password", password.Keyword);
        Assert.Equal(new TextSpan(14, 8), password.KeywordSpan);
        Assert.Equal("a;b'c", password.Value);
        Assert.Equal(new TextSpan(25, 8), password.ValueSpan);
        Assert.Equal(text.Length - 1, password.PairEnd);
        Assert.Equal("'a;b''c'", text.Substring(password.ValueSpan.Start, password.ValueSpan.Length));
    }

    [Fact]
    public void An_escaped_equals_sign_is_written_in_the_keyword_and_read_as_one_in_the_key()
    {
        ConnectionStringText parsed = ConnectionStringText.TryParse("a==b=c;d=e")!;

        Assert.Equal("a==b", parsed.Entries[0].Keyword);
        Assert.Equal("a=b", parsed.Entries[0].Key);
        Assert.Equal("c", parsed.Entries[0].Value);
        Assert.Equal(new TextSpan(0, 4), parsed.Entries[0].KeywordSpan);
    }

    [Fact]
    public void An_empty_unquoted_value_has_an_empty_span_just_after_the_equals_sign()
    {
        // H=0 ... '='=15 at "Host=x;Password= ;": Password starts at 7, '=' at 15, the space at 16 and ';' at 17.
        ConnectionStringText parsed = ConnectionStringText.TryParse("Host=x;Password= ;")!;

        ConnectionStringEntry password = parsed.Last("password")!;
        Assert.Equal("", password.Value);
        Assert.Equal(new TextSpan(16, 0), password.ValueSpan);
        Assert.Equal(17, password.PairEnd);
    }

    [Fact]
    public void A_quoted_empty_value_keeps_its_quotes_in_the_span()
    {
        ConnectionStringText parsed = ConnectionStringText.TryParse("Host=x;Password=''")!;

        ConnectionStringEntry password = parsed.Last("password")!;
        Assert.Equal("", password.Value);
        Assert.Equal(2, password.ValueSpan.Length);
    }

    [Fact]
    public void A_duplicate_key_has_an_entry_per_occurrence_and_Last_is_the_one_the_builder_keeps()
    {
        ConnectionStringText parsed = ConnectionStringText.TryParse("Password=first;Host=db;Password=second")!;

        Assert.Equal(3, parsed.Entries.Count);
        Assert.Equal("second", parsed.Last("password")!.Value);
        Assert.Equal("first", parsed.Entries[0].Value);
    }

    [Fact]
    public void A_later_unquoted_empty_value_removes_the_key_as_the_builder_does()
    {
        ConnectionStringText parsed = ConnectionStringText.TryParse("Host=x;Host=")!;

        Assert.Empty(new DbConnectionStringBuilder { ConnectionString = "Host=x;Host=" }.Keys.Cast<string>());
        Assert.Equal(0, parsed.Last("host")!.ValueSpan.Length);
    }

    [Fact]
    public void Surrounding_spaces_of_a_keyword_are_not_part_of_it_but_inner_spaces_are()
    {
        ConnectionStringText parsed = ConnectionStringText.TryParse("  User  ID  =  sa  ")!;

        ConnectionStringEntry entry = parsed.Entries.Single();
        Assert.Equal("User  ID", entry.Keyword);
        Assert.Equal("user  id", entry.Key);
        Assert.Equal("sa", entry.Value);
        Assert.Equal("sa", parsed.Text.Substring(entry.ValueSpan.Start, entry.ValueSpan.Length));
    }

    [Fact]
    public void A_very_long_string_tokenizes_completely()
    {
        var text = new StringBuilder();
        for (int i = 0; i < 20000; i++)
        {
            text.Append("Host=h").Append(i).Append(';');
        }

        text.Append("Password='p;''q'");

        ConnectionStringText parsed = ConnectionStringText.TryParse(text.ToString())!;

        Assert.Equal(20001, parsed.Entries.Count);
        Assert.Equal("p;'q", parsed.Last("password")!.Value);
        AssertAgreesWithBuilder(text.ToString(), parsed);
    }

    [Fact]
    public void Text_is_kept_as_given()
    {
        const string text = "  Server=db ;;";

        Assert.Equal(text, ConnectionStringText.TryParse(text)!.Text);
    }

    /// <summary>The oracle: every builder key reads the value of its last entry, and the builder has no other keys.</summary>
    private static void AssertAgreesWithBuilder(string text, ConnectionStringText parsed)
    {
        var builder = new DbConnectionStringBuilder { ConnectionString = text };
        var builderKeys = builder.Keys.Cast<string>().ToList();

        foreach (string key in builderKeys)
        {
            ConnectionStringEntry? entry = parsed.Last(key);
            Assert.NotNull(entry);
            Assert.Equal(Convert.ToString(builder[key], System.Globalization.CultureInfo.InvariantCulture), entry!.Value);
        }

        Assert.Equal(builderKeys.Count, parsed.Entries.Select(entry => entry.Key).Distinct().Count(key => !(parsed.Last(key)!.ValueSpan.Length == 0)));
    }
}
