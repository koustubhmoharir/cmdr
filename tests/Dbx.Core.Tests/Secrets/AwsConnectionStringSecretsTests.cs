using System.Data.Common;
using System.Data.Odbc;
using Dbx.Core.Secrets;
using Npgsql;

namespace Dbx.Core.Tests.Secrets;

/// <summary>Placeholders in database connection strings, and the login-failure re-fetch.</summary>
public sealed class AwsConnectionStringSecretsTests : AwsSecretsTestBase
{
    private static readonly DbProviderFactory NpgsqlProvider = NpgsqlFactory.Instance;
    private static readonly DbProviderFactory OdbcProvider = OdbcFactory.Instance;

    // Username and password from one secret; the result parses with the Npgsql builder.
    [Fact]
    public void UsernameAndPasswordFromSecretAreExpandedAndQuoted()
    {
        Fetcher.SetCurrent("s", JsonVersion("v1", ("username", "u1"), ("password", "pa;ss\"w")));
        const string cs = "Host=h;Username=${aws-secret:s#username};Password=${aws-secret:s#password}";

        var resolved = Connections.Resolve(cs, NpgsqlProvider, CancellationToken.None, out var state);

        Assert.NotNull(state);
        var builder = new NpgsqlConnectionStringBuilder(resolved);
        Assert.Equal("u1", builder.Username);
        Assert.Equal("pa;ss\"w", builder.Password);
        Assert.Equal("h", builder.Host);
    }

    // A placeholder in a keyword that the provider types as non-text is an error, raised before any fetch.
    [Theory]
    [InlineData("Port")]
    [InlineData("Command Timeout")]
    [InlineData("CommandTimeout")]
    public void NonTextKeywordRejectsPlaceholderBeforeFetching(string keyword)
    {
        Fetcher.SetCurrent("s", PlainVersion("v1", SecretValue));
        var cs = $"Host=h;Password=${{aws-secret:s}};{keyword}=${{aws-secret:s}}";

        var ex = Assert.Throws<AwsSecretException>(() =>
            Connections.Resolve(cs, NpgsqlProvider, CancellationToken.None, out _));

        Assert.Contains($"keyword '{keyword}'", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(SecretValue, ex.ToString());
        Assert.Equal(0, Fetcher.CallCount);
    }

    [Fact]
    public void KeywordCanBeExpandedWithoutATypedBuilder()
    {
        Fetcher.SetCurrent("s", PlainVersion("v1", "5433"));

        var resolved = Connections.Resolve("Host=h;Port=${aws-secret:s}", null, CancellationToken.None, out var state);

        Assert.NotNull(state);
        Assert.Equal(5433, new NpgsqlConnectionStringBuilder(resolved).Port);
    }

    // No placeholders: unchanged, no state, no fetch.
    [Fact]
    public void ConnectionStringWithoutPlaceholdersIsUnchanged()
    {
        const string cs = "Host=h;Username=u;Password=p";

        var resolved = Connections.Resolve(cs, NpgsqlProvider, CancellationToken.None, out var state);

        Assert.Equal(cs, resolved);
        Assert.Null(state);
        Assert.Equal(0, Fetcher.CallCount);
    }

    // Two different secrets in one connection string.
    [Fact]
    public void TwoDifferentSecretsInOneConnectionStringIsAnError()
    {
        Fetcher.SetCurrent("a", JsonVersion("v1", ("u", "user")));
        Fetcher.SetCurrent("b", JsonVersion("v1", ("p", "pass")));
        const string cs = "Host=h;Username=${aws-secret:a#u};Password=${aws-secret:b#p}";

        var ex = Assert.Throws<AwsSecretException>(() => Connections.Resolve(cs, NpgsqlProvider, CancellationToken.None, out _));

        Assert.Contains("more than one AWS secret", ex.Message);
        Assert.Equal("The connection string refers to more than one AWS secret ('a', 'b'). All placeholders in a connection string must use the same secret, so that the username and password always come from the same version.", ex.Message);
    }

    // A placeholder in a keyword is an error.
    [Fact]
    public void PlaceholderInKeywordIsAnError()
    {
        Fetcher.SetCurrent("s", JsonVersion("v1", ("k", "value")));
        const string cs = "Host=h;${aws-secret:s#k}=x";

        Assert.Throws<AwsSecretException>(() => Connections.Resolve(cs, NpgsqlProvider, CancellationToken.None, out _));
    }

    // ODBC connection string: the Pwd value is expanded and Driver is kept.
    [Fact]
    public void OdbcPasswordIsExpandedAndDriverIsPreserved()
    {
        const string secret = "p;w}d";
        Fetcher.SetCurrent("s", JsonVersion("v1", ("password", secret)));
        const string cs = "Driver={PostgreSQL Unicode};Pwd=${aws-secret:s#password}";

        var resolved = Connections.Resolve(cs, OdbcProvider, CancellationToken.None, out var state);

        Assert.NotNull(state);
        var builder = new OdbcConnectionStringBuilder(resolved);
        // OdbcConnectionStringBuilder keeps ODBC brace quoting in its values ("{p;w}}d}" for p;w}d), so decode it here.
        Assert.Equal(secret, OdbcDecode(builder["Pwd"] as string));
        Assert.Contains("PostgreSQL Unicode", builder["Driver"] as string);
    }

    private static string? OdbcDecode(string? value)
    {
        if (value != null && value.Length >= 2 && value[0] == '{' && value[value.Length - 1] == '}')
            return value.Substring(1, value.Length - 2).Replace("}}", "}");
        return value;
    }

    // Login failure detection.
    [Fact]
    public void PostgresInvalidPasswordIsLoginFailure()
    {
        Assert.True(AwsConnectionStringSecrets.IsLoginFailure(new PostgresException("msg", "FATAL", "FATAL", "28P01")));
    }

    [Fact]
    public void PostgresInvalidAuthorizationIsLoginFailure()
    {
        Assert.True(AwsConnectionStringSecrets.IsLoginFailure(new PostgresException("msg", "FATAL", "FATAL", "28000")));
    }

    [Fact]
    public void LoginFailureIsFoundInInnerException()
    {
        var wrapped = new InvalidOperationException("outer", new PostgresException("msg", "FATAL", "FATAL", "28P01"));

        Assert.True(AwsConnectionStringSecrets.IsLoginFailure(wrapped));
    }

    [Fact]
    public void OtherPostgresErrorIsNotLoginFailure()
    {
        Assert.False(AwsConnectionStringSecrets.IsLoginFailure(new PostgresException("msg", "ERROR", "ERROR", "42P01")));
    }

    [Fact]
    public void PlainExceptionIsNotLoginFailure()
    {
        Assert.False(AwsConnectionStringSecrets.IsLoginFailure(new Exception("plain")));
    }

    // ShouldRetry: no fetch for a non-login error; retry only when the refreshed version differs.
    [Fact]
    public void ShouldRetryIsFalseWithoutFetchForNonLoginError()
    {
        var state = ResolvedState();
        Clock.Advance(TimeSpan.FromSeconds(31));

        Assert.False(Connections.ShouldRetry(state, new InvalidOperationException("not a login error"), CancellationToken.None));

        Assert.Equal(1, Fetcher.CallCount);
    }

    [Fact]
    public void ShouldRetryIsTrueAfterLoginFailureWhenVersionChanged()
    {
        var state = ResolvedState();
        Clock.Advance(TimeSpan.FromSeconds(31));
        Fetcher.SetCurrent("s", JsonVersion("v2", ("password", "pw2")));

        Assert.True(Connections.ShouldRetry(state, new PostgresException("msg", "FATAL", "FATAL", "28P01"), CancellationToken.None));

        Assert.Equal(2, Fetcher.CallCount);
    }

    [Fact]
    public void ShouldRetryIsFalseAfterLoginFailureWhenVersionUnchanged()
    {
        var state = ResolvedState();
        Clock.Advance(TimeSpan.FromSeconds(31));

        Assert.False(Connections.ShouldRetry(state, new PostgresException("msg", "FATAL", "FATAL", "28P01"), CancellationToken.None));

        Assert.Equal(2, Fetcher.CallCount);
    }

    private object ResolvedState()
    {
        Fetcher.SetCurrent("s", JsonVersion("v1", ("password", "pw1")));
        Connections.Resolve("Host=h;Username=u;Password=${aws-secret:s#password}", NpgsqlProvider, CancellationToken.None, out var state);
        Assert.NotNull(state);
        Assert.Equal(1, Fetcher.CallCount);
        return state!;
    }
}
