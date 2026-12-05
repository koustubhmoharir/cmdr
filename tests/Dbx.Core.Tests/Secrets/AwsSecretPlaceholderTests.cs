using Dbx.Core.Secrets;

namespace Dbx.Core.Tests.Secrets;

/// <summary>Placeholder syntax, the JSON key lookup, and the messages for malformed placeholders.</summary>
public sealed class AwsSecretPlaceholderTests : AwsSecretsTestBase
{
    private const string EntryKey = "sk-entry";
    private const string FilePath = "/home/u/.config/dbx/dbx.json";
    private const string Context = FilePath + " entry 'sk-entry'";

    private string Expand(string value) => Resolver.ExpandValue(value, Context);

    // Text without placeholders is returned unchanged and never fetched.
    [Theory]
    [InlineData("plain text")]
    [InlineData("protocol=sftp;host=h;username=u;password=p")]
    [InlineData("${env:X}")]
    [InlineData("${other}")]
    [InlineData("a=${env:X};b=${other}")]
    [InlineData("x=${env:X};y=pre${unknown}post")]
    public void TextWithoutAwsPlaceholdersIsReturnedUnchanged(string value)
    {
        Assert.Equal(value, Expand(value));
        Assert.Equal(0, Fetcher.CallCount);
    }

    // Key lookup in a JSON secret, and the whole SecretString when no key is given.
    [Fact]
    public void JsonKeyIsReadFromSecret()
    {
        Fetcher.SetCurrent("client/db", JsonVersion("v1", ("password", "pw-from-json"), ("username", "u1")));

        Assert.Equal("pw-from-json", Expand("${aws-secret:client/db#password}"));
        Assert.Equal(1, Fetcher.CallCount);
    }

    [Fact]
    public void JsonStringThatLooksLikeATimestampIsReturnedAsWritten()
    {
        Fetcher.SetCurrent("client/db", new AwsSecretVersion("v1", "{\"password\":\"2026-09-01T12:34:56Z\"}"));

        Assert.Equal("2026-09-01T12:34:56Z", Expand("${aws-secret:client/db#password}"));
        Assert.Equal(1, Fetcher.CallCount);
    }

    [Fact]
    public void WholeSecretStringIsReturnedWithoutKey()
    {
        Fetcher.SetCurrent("client/db", PlainVersion("v1", "plain-secret-text"));

        Assert.Equal("plain-secret-text", Expand("${aws-secret:client/db}"));
    }

    // $${ is a literal ${, and nothing is fetched.
    [Fact]
    public void DoubleDollarEscapeIsLiteralAndNotFetched()
    {
        Assert.Equal("${aws-secret:x}", Expand("$${aws-secret:x}"));
        Assert.Equal(0, Fetcher.CallCount);
    }

    // Malformed placeholders are errors that name the entry and the file.
    [Theory]
    [InlineData("${aws-secret:x")]
    [InlineData("${aws-secret:#k}")]
    [InlineData("${aws-secret:x#}")]
    [InlineData("${aws-secret:arn:aws:s3:::bucket}")]
    public void MalformedPlaceholderIsAnErrorNamingEntryAndFile(string value)
    {
        var ex = Assert.Throws<AwsSecretException>(() => Expand(value));

        Assert.Contains(EntryKey, ex.Message);
        Assert.Contains(FilePath, ex.Message);
        Assert.Equal(0, Fetcher.CallCount);
    }

    [Theory]
    [InlineData("", "example/path&password=ExampleOnly", 1)]
    [InlineData("Host=h;Username=", "example/path;Password=ExampleOnly", 17)]
    public void UnclosedPlaceholderErrorDoesNotShowTheRestOfTheValue(string prefix, string suffix, int position)
    {
        const string context = "Configuration key 'Db'";
        var value = prefix + "${aws-secret:" + suffix;

        var ex = Assert.Throws<AwsSecretException>(() => Resolver.ExpandValue(value, context));

        Assert.Equal($"{context} has an AWS secret placeholder without a closing '}}' at character {position} (1-based).", ex.Message);
        Assert.DoesNotContain(suffix, ex.Message);
    }

    // Validate is the check dbx's configuration uses: it throws for a malformed placeholder and never fetches.
    [Theory]
    [InlineData("${aws-secret:x")]
    [InlineData("${aws-secret:#k}")]
    [InlineData("${aws-secret:x#}")]
    [InlineData("${aws-secret:arn:aws:s3:::bucket}")]
    public void ValidateThrowsForMalformedPlaceholder(string value)
    {
        Assert.Throws<AwsSecretException>(() => AwsSecretPlaceholders.Validate(value, Context));
        Assert.Equal(0, Fetcher.CallCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("plain text")]
    [InlineData("$${aws-secret:x}")]
    [InlineData("${aws-secret:client/db#password}")]
    [InlineData("${aws-secret:arn:aws:secretsmanager:ap-south-1:123456789012:secret:x-AbCdEf#k}")]
    public void ValidateAcceptsWellFormedText(string? value)
    {
        AwsSecretPlaceholders.Validate(value!, Context);
        Assert.Equal(0, Fetcher.CallCount);
    }

    // Single placeholder detection.
    [Theory]
    [InlineData("${aws-secret:x}", true)]
    [InlineData("${aws-secret:client/db#password}", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("plain text", false)]
    [InlineData("pre${aws-secret:x}", false)]
    [InlineData("${aws-secret:x}post", false)]
    [InlineData("${aws-secret:a}${aws-secret:b}", false)]
    [InlineData("$${aws-secret:x}", false)]
    [InlineData("${aws-secret:x", false)]
    [InlineData("${aws-secret:#k}", false)]
    public void IsSinglePlaceholderRecognizesOnlyASingleReference(string? value, bool expected)
    {
        Assert.Equal(expected, AwsSecretPlaceholders.IsSinglePlaceholder(value));
    }

    // A JSON object with the same key twice: the last occurrence is the value (as Newtonsoft's JObject.Load did).
    [Fact]
    public void DuplicateJsonKeysUseTheLastOccurrence()
    {
        Fetcher.SetCurrent("client/db", new AwsSecretVersion("v1", "{\"password\":\"first\",\"other\":\"x\",\"password\":\"second\"}"));

        Assert.Equal("second", Expand("${aws-secret:client/db#password}"));
    }

    // Trailing content after the JSON object is rejected, as it was in SheetKraft.
    [Theory]
    [InlineData("{\"password\":\"pw\"} trailing")]
    [InlineData("{\"password\":\"pw\"}{}")]
    [InlineData("{\"password\":\"pw\"},")]
    public void TrailingContentAfterTheJsonObjectIsNotAJsonObject(string secretString)
    {
        Fetcher.SetCurrent("client/db", new AwsSecretVersion("v1", secretString));

        var ex = Assert.Throws<AwsSecretException>(() => Expand("${aws-secret:client/db#password}"));

        Assert.Equal($"{Context} uses key 'password' of secret 'client/db' (region {Region}), but the secret value is not a JSON object.", ex.Message);
        Assert.DoesNotContain("pw", ex.Message);
    }

    // A value that is not a JSON string is an error, and the message does not show the value.
    [Fact]
    public void NonStringJsonValueIsAnError()
    {
        Fetcher.SetCurrent("client/db", new AwsSecretVersion("v1", $"{{\"port\":5433,\"password\":\"{SecretValue}\"}}"));

        var ex = Assert.Throws<AwsSecretException>(() => Expand("${aws-secret:client/db#port}"));

        Assert.Equal($"{Context} uses key 'port' of secret 'client/db' (region {Region}), but the value of key 'port' is not a string.", ex.Message);
        Assert.DoesNotContain("5433", ex.Message);
    }

    [Theory]
    [InlineData("{\"password\":null}")]
    [InlineData("{\"password\":true}")]
    [InlineData("{\"password\":[\"a\"]}")]
    [InlineData("{\"password\":{\"x\":1}}")]
    public void JsonNullBooleanArrayAndObjectValuesAreNotStrings(string secretString)
    {
        Fetcher.SetCurrent("client/db", new AwsSecretVersion("v1", secretString));

        var ex = Assert.Throws<AwsSecretException>(() => Expand("${aws-secret:client/db#password}"));

        Assert.Contains("is not a string.", ex.Message);
    }

    // Key lookup is case-sensitive; a missing key names the key and the secret.
    [Fact]
    public void KeyLookupIsCaseSensitiveAndMissingKeyIsNamed()
    {
        Fetcher.SetCurrent("client/db", JsonVersion("v1", ("Password", "pw")));

        var ex = Assert.Throws<AwsSecretException>(() => Expand("${aws-secret:client/db#password}"));

        Assert.Equal($"{Context} uses key 'password' of secret 'client/db' (region {Region}), but the secret has no key 'password'.", ex.Message);
    }

    // A value that is not a JSON object, for a #key placeholder, is an error and the message does not show the value.
    [Theory]
    [InlineData("[\"a\"]")]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("\"just a string\"")]
    public void SecretThatIsNotAJsonObjectIsAnError(string secretString)
    {
        Fetcher.SetCurrent("client/db", new AwsSecretVersion("v1", secretString));

        var ex = Assert.Throws<AwsSecretException>(() => Expand("${aws-secret:client/db#password}"));

        Assert.Equal($"{Context} uses key 'password' of secret 'client/db' (region {Region}), but the secret value is not a JSON object.", ex.Message);
    }

    // A plain-text secret read with a key is the same error (the secret value is never in the message).
    [Fact]
    public void PlainTextSecretWithKeyIsNotAJsonObjectAndDoesNotShowTheValue()
    {
        Fetcher.SetCurrent("client/db", PlainVersion("v1", SecretValue));

        var ex = Assert.Throws<AwsSecretException>(() => Expand("${aws-secret:client/db#password}"));

        Assert.Contains("is not a JSON object", ex.Message);
        Assert.DoesNotContain(SecretValue, ex.ToString());
    }

    // A binary secret (no SecretString) is an error.
    [Fact]
    public void BinarySecretIsAnError()
    {
        Fetcher.SetCurrent("client/bin", PlainVersion("v1", null));

        var ex = Assert.Throws<AwsSecretException>(() => Expand("${aws-secret:client/bin}"));

        Assert.Equal($"{Context} uses secret 'client/bin' (region {Region}), which is a binary secret. Only secrets with a SecretString are supported.", ex.Message);
    }
}
