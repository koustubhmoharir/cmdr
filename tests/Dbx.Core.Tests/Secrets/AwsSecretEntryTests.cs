using Dbx.Core.Secrets;

namespace Dbx.Core.Tests.Secrets;

/// <summary>
/// The per-secret cache: the 10-minute age of a config value, the 30-second refresh throttle, shared concurrent fetches,
/// cancellation, the region rules and the rule that no error or log message contains a secret value.
/// </summary>
public sealed class AwsSecretEntryTests : AwsSecretsTestBase
{
    private const string FilePath = "/home/u/.config/dbx/dbx.json";
    private const string Context = FilePath + " entry 'sk-entry'";
    private const string Placeholder = "${aws-secret:client/db#password}";

    private string Expand(string value, CancellationToken cancellationToken = default) =>
        Resolver.ExpandValue(value, Context, cancellationToken);

    // A config value is cached for 10 minutes, then re-fetched.
    [Fact]
    public void CachedValueIsUsedForTenMinutesThenReFetched()
    {
        Fetcher.SetCurrent("client/db", JsonVersion("v1", ("password", "pw1")));
        Assert.Equal("pw1", Expand(Placeholder));

        Assert.Equal("pw1", Expand(Placeholder));
        Clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal("pw1", Expand(Placeholder));
        Assert.Equal(1, Fetcher.CallCount);

        Fetcher.SetCurrent("client/db", JsonVersion("v2", ("password", "pw2")));
        Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("pw2", Expand(Placeholder));
        Assert.Equal(2, Fetcher.CallCount);
    }

    // When a stale value cannot be re-fetched, the old value is used, a warning is logged, and the retry waits 30 seconds.
    [Fact]
    public void StaleValueIsKeptWhenReFetchFailsAndRetriedNoSooner()
    {
        Fetcher.SetCurrent("client/db", JsonVersion("v1", ("password", "pw1")));
        Assert.Equal("pw1", Expand(Placeholder));

        Clock.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));
        Fetcher.ThrowOnFetch = new InvalidOperationException("access denied");
        Assert.Equal("pw1", Expand(Placeholder));
        Assert.Equal(2, Fetcher.CallCount);
        Assert.Contains(
            "Could not re-fetch AWS secret 'client/db' (region ap-south-1); using the value fetched at 2026-11-23 10:00:00Z.",
            LogMessages);

        // No clock movement: the failed attempt is still within 30 seconds, so AWS is not contacted again.
        Assert.Equal("pw1", Expand(Placeholder));
        Assert.Equal(2, Fetcher.CallCount);

        Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal("pw1", Expand(Placeholder));
        Assert.Equal(3, Fetcher.CallCount);
    }

    // The refresh after a login failure is throttled to one fetch per 30 seconds, and the throttle is inclusive at 30 s.
    [Fact]
    public void LoginRefreshIsThrottledToOneFetchPerThirtySeconds()
    {
        var state = ResolvedState();

        Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.False(Connections.ShouldRetry(state, LoginError(), CancellationToken.None));
        Assert.Equal(2, Fetcher.CallCount);

        Assert.False(Connections.ShouldRetry(state, LoginError(), CancellationToken.None));
        Clock.Advance(TimeSpan.FromSeconds(29));
        Assert.False(Connections.ShouldRetry(state, LoginError(), CancellationToken.None));
        Assert.Equal(2, Fetcher.CallCount);

        Fetcher.SetCurrent("client/db", JsonVersion("v2", ("password", "pw2")));
        Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(Connections.ShouldRetry(state, LoginError(), CancellationToken.None));
        Assert.Equal(3, Fetcher.CallCount);
        Assert.Contains("the version changed", string.Join("\n", LogMessages));
        Assert.DoesNotContain(SecretValue, string.Join("\n", LogMessages));
    }

    // Concurrent callers share one fetch: the second caller waits for the first and uses its result.
    [Fact]
    public async Task ConcurrentCallersShareOneFetch()
    {
        Fetcher.SetCurrent("client/db", JsonVersion("v1", ("password", "pw1")));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Fetcher.OnFetch = (callNumber, cancellationToken) =>
        {
            entered.TrySetResult();
            if (!release.Task.Wait(FakeSecretFetcher.GuardTimeout))
                throw new InvalidOperationException("The release gate was never opened.");
        };

        var first = Task.Run(() => Expand(Placeholder));
        await entered.Task.WaitAsync(FakeSecretFetcher.GuardTimeout);
        var second = Task.Run(() => Expand(Placeholder));
        release.SetResult();

        var results = await Task.WhenAll(first, second).WaitAsync(FakeSecretFetcher.GuardTimeout);
        Assert.Equal(new[] { "pw1", "pw1" }, results);
        Assert.Equal(1, Fetcher.CallCount);
    }

    // The caller cancels during the fetch: the cancellation reaches the caller as OperationCanceledException, not wrapped.
    [Fact]
    public async Task CallerCancellationDuringFetchSurfacesAsOperationCanceled()
    {
        var fetchStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Fetcher.OnFetch = (callNumber, cancellationToken) =>
        {
            fetchStarted.TrySetResult();
            FakeSecretFetcher.WaitForCancellation(cancellationToken);
        };
        using var cts = new CancellationTokenSource();
        var task = Task.Run(() => Expand(Placeholder, cts.Token));
        await fetchStarted.Task.WaitAsync(FakeSecretFetcher.GuardTimeout);

        cts.Cancel();

        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.IsNotType<AwsSecretException>(ex);

        // The cancelled fetch left nothing cached, so the next call fetches again.
        Fetcher.OnFetch = null;
        Fetcher.SetCurrent("client/db", JsonVersion("v1", ("password", "pw1")));
        Assert.Equal("pw1", Expand(Placeholder));
        Assert.Equal(2, Fetcher.CallCount);
    }

    // The caller cancels during a login re-fetch: ShouldRetry throws OperationCanceledException, not AwsSecretException.
    [Fact]
    public void CallerCancellationDuringLoginRefreshSurfacesAsOperationCanceled()
    {
        var state = ResolvedState();
        Clock.Advance(TimeSpan.FromSeconds(31));
        Fetcher.ThrowOnFetch = new InvalidOperationException("boom");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => Connections.ShouldRetry(state, LoginError(), cts.Token));
    }

    // A fetch that fails by itself (for example its own 30 s timeout, which is not the caller's cancellation) is an
    // AwsSecretException with the source's message, and keeps the original error as the inner exception.
    [Theory]
    [InlineData(typeof(TaskCanceledException))]
    [InlineData(typeof(OperationCanceledException))]
    public void FetchTimeoutIsAnAwsSecretExceptionNotCancellation(Type errorType)
    {
        Fetcher.ThrowOnFetch = (Exception)Activator.CreateInstance(errorType, "A task was canceled.")!;

        var ex = Assert.IsType<AwsSecretException>(Record.Exception(() => Expand(Placeholder)));

        Assert.Equal($"{Context}: could not read AWS secret 'client/db' (region {Region}): A task was canceled.", ex.Message);
        Assert.Same(Fetcher.ThrowOnFetch, ex.InnerException);
    }

    // A failed refresh after a login failure, with the caller cancelled, still surfaces as cancellation.
    [Fact]
    public void FetchFailureWithCancelledCallerSurfacesAsOperationCanceled()
    {
        var state = ResolvedState();
        Clock.Advance(TimeSpan.FromSeconds(31));
        Fetcher.ThrowOnFetch = new InvalidOperationException("access denied");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => Connections.ShouldRetry(state, LoginError(), cts.Token));
    }

    // A missing region is reported with the exact text, and nothing is fetched.
    [Fact]
    public void MissingRegionForSecretByNameNamesTheSettingExactly()
    {
        var resolver = CreateResolver(null);

        var ex = Assert.IsType<AwsSecretException>(Record.Exception(() => resolver.ExpandValue(Placeholder, Context)));

        Assert.Equal(
            $"{Context} refers to the AWS secret 'client/db' by name, so its region is taken from {RegionSource}, but it is not set. Set {RegionSource} or use the secret's ARN.",
            ex.Message);
        Assert.Equal(0, Fetcher.CallCount);
    }

    [Fact]
    public void BlankRegionIsTreatedAsMissing()
    {
        var resolver = CreateResolver("   ");

        var ex = Assert.IsType<AwsSecretException>(Record.Exception(() => resolver.ExpandValue(Placeholder, Context)));

        Assert.Contains("but it is not set.", ex.Message);
    }

    // A secret given by ARN uses the region in the ARN, even without a configured region.
    [Fact]
    public void SecretGivenByArnUsesTheRegionInTheArn()
    {
        const string arn = "arn:aws:secretsmanager:eu-west-1:123456789012:secret:client-db-AbCdEf";
        Fetcher.SetCurrent(arn, JsonVersion("v1", ("password", "pw-arn")));
        var resolver = CreateResolver(null);

        Assert.Equal("pw-arn", resolver.ExpandValue($"${{aws-secret:{arn}#password}}", Context));
        Assert.Equal(("eu-west-1", arn), Fetcher.Calls[0]);
    }

    [Fact]
    public void ConfiguredRegionIsTrimmedAndUsedForNamedSecrets()
    {
        Fetcher.SetCurrent("client/db", JsonVersion("v1", ("password", "pw1")));
        var resolver = CreateResolver("  ap-south-1  ");

        Assert.Equal("pw1", resolver.ExpandValue(Placeholder, Context));
        Assert.Equal(("ap-south-1", "client/db"), Fetcher.Calls[0]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void BlankRegionSourceIsRejected(string regionSource)
    {
        Assert.Throws<ArgumentException>(() => new AwsSecretResolver(Region, regionSource));
    }

    // Every error path that the tests reach names the secret and never shows its value.
    [Fact]
    public void NoErrorMessageContainsASecretValue()
    {
        Fetcher.SetCurrent("obj", new AwsSecretVersion("v1", $"{{\"password\":\"{SecretValue}\",\"port\":5433}}"));
        Fetcher.SetCurrent("plain", PlainVersion("v1", SecretValue));
        Fetcher.SetCurrent("bin", PlainVersion("v1", null));
        Fetcher.SetCurrent("a", JsonVersion("v1", ("password", SecretValue)));
        Fetcher.SetCurrent("b", JsonVersion("v1", ("password", SecretValue)));

        // A key that is not there.
        AssertErrorHidesSecret(() => Expand("${aws-secret:obj#missing}"));
        // A value that is not a string.
        AssertErrorHidesSecret(() => Expand("${aws-secret:obj#port}"));
        // A plain-text secret read with a key.
        AssertErrorHidesSecret(() => Expand("${aws-secret:plain#password}"));
        // A binary secret.
        AssertErrorHidesSecret(() => Expand("${aws-secret:bin}"));
        // Two secrets in one connection string.
        AssertErrorHidesSecret(() => Connections.Resolve("Host=h;Username=${aws-secret:a#password};Password=${aws-secret:b#password}", null, CancellationToken.None, out _));
        // A text keyword that cannot take a placeholder (the password is never fetched for it).
        AssertErrorHidesSecret(() => Connections.Resolve("Host=h;Password=${aws-secret:obj#password};Port=${aws-secret:obj#password}", NpgsqlFactoryInstance(), CancellationToken.None, out _));
        // A fetch that fails.
        Fetcher.ThrowOnFetch = new InvalidOperationException("access denied");
        AssertErrorHidesSecret(() => Expand("${aws-secret:other#password}"));
        Fetcher.ThrowOnFetch = null;
        // A missing region.
        AssertErrorHidesSecret(() => CreateResolver(null).ExpandValue(Placeholder, Context));
    }

    private static void AssertErrorHidesSecret(Action act)
    {
        var ex = Assert.IsAssignableFrom<AwsSecretException>(Record.Exception(act));
        Assert.DoesNotContain(SecretValue, ex.ToString());
    }

    private static Exception LoginError() => new Npgsql.PostgresException("msg", "FATAL", "FATAL", "28P01");

    private static System.Data.Common.DbProviderFactory NpgsqlFactoryInstance() => Npgsql.NpgsqlFactory.Instance;

    private object ResolvedState()
    {
        Fetcher.SetCurrent("client/db", JsonVersion("v1", ("password", SecretValue)));
        Connections.Resolve("Host=h;Username=u;Password=" + Placeholder, NpgsqlFactoryInstance(), CancellationToken.None, out var state);
        Assert.NotNull(state);
        Assert.Equal(1, Fetcher.CallCount);
        return state!;
    }
}
