using System.Text.Json.Nodes;
using Dbx.Core.Secrets;

namespace Dbx.Core.Tests.Secrets;

/// <summary>Controllable clock for the resolver's cache ages and refresh throttle.</summary>
internal sealed class FakeClock
{
    private readonly object gate = new object();
    private DateTime now = new DateTime(2026, 11, 23, 10, 0, 0, DateTimeKind.Utc);

    /// <summary>The current fake time, in UTC.</summary>
    public DateTime Now
    {
        get { lock (gate) return now; }
    }

    /// <summary>Moves the fake time forward.</summary>
    public void Advance(TimeSpan by)
    {
        lock (gate) now += by;
    }
}

/// <summary>
/// Fake Secrets Manager. Returns queued versions first (in order), then the current version per secret id. Records every
/// call. <see cref="OnFetch"/> runs inside the call, after recording and before returning, so a test can block it on a gate
/// (waiting on the cancellation token) or advance the clock; it receives the 1-based call number.
/// </summary>
internal sealed class FakeSecretFetcher : IAwsSecretFetcher
{
    /// <summary>Longest a gate waits before a test is failed instead of hanging. It is a guard, not a sleep: normal runs never reach it.</summary>
    internal static readonly TimeSpan GuardTimeout = TimeSpan.FromSeconds(30);

    private readonly object gate = new object();
    private readonly List<(string Region, string SecretId)> calls = new List<(string Region, string SecretId)>();
    private readonly Queue<AwsSecretVersion> queued = new Queue<AwsSecretVersion>();
    private readonly Dictionary<string, AwsSecretVersion> current = new Dictionary<string, AwsSecretVersion>(StringComparer.Ordinal);

    /// <summary>Runs inside each fetch, with the 1-based call number and the caller's token.</summary>
    public Action<int, CancellationToken>? OnFetch;

    /// <summary>When set, each fetch throws this instead of returning a version.</summary>
    public Exception? ThrowOnFetch;

    /// <summary>The number of fetches so far.</summary>
    public int CallCount
    {
        get { lock (gate) return calls.Count; }
    }

    /// <summary>The region and secret id of every fetch, in order.</summary>
    public List<(string Region, string SecretId)> Calls
    {
        get { lock (gate) return new List<(string Region, string SecretId)>(calls); }
    }

    /// <summary>Sets the version returned for a secret id once the queue is empty.</summary>
    public void SetCurrent(string secretId, AwsSecretVersion version)
    {
        lock (gate) current[secretId] = version;
    }

    /// <summary>Queues a version to return before the current versions.</summary>
    public void Enqueue(AwsSecretVersion version)
    {
        lock (gate) queued.Enqueue(version);
    }

    /// <inheritdoc/>
    public AwsSecretVersion Fetch(string region, string secretId, CancellationToken cancellationToken)
    {
        int callNumber;
        lock (gate)
        {
            calls.Add((region, secretId));
            callNumber = calls.Count;
        }
        OnFetch?.Invoke(callNumber, cancellationToken);
        if (ThrowOnFetch != null)
            throw ThrowOnFetch;
        lock (gate)
        {
            if (queued.Count > 0)
                return queued.Dequeue();
            if (current.TryGetValue(secretId, out var version))
                return version;
        }
        throw new InvalidOperationException($"FakeSecretFetcher has no version for '{secretId}'.");
    }

    /// <summary>
    /// Blocks until the token is cancelled, then throws OperationCanceledException, as a real SDK call does. Used as an
    /// <see cref="OnFetch"/> body. If the token is never cancelled, the guard timeout fails the test.
    /// </summary>
    public static void WaitForCancellation(CancellationToken cancellationToken)
    {
        if (!cancellationToken.WaitHandle.WaitOne(GuardTimeout))
            throw new InvalidOperationException("The fetch was never cancelled.");
        cancellationToken.ThrowIfCancellationRequested();
    }
}

/// <summary>
/// Shared setup for the secret tests: a fake fetcher, a fake clock, a resolver with region <see cref="Region"/>, and the log
/// messages the resolver wrote. The tests create their own connection-string expander from the resolver.
/// </summary>
public abstract class AwsSecretsTestBase
{
    /// <summary>The region of the default resolver.</summary>
    internal const string Region = "ap-south-1";

    /// <summary>A secret value that must never appear in any message.</summary>
    internal const string SecretValue = "S3cr3t-Value-123";

    /// <summary>The setting name used in messages, as dbx will pass it.</summary>
    internal const string RegionSource = "secrets.aws.region in /home/u/.config/dbx/dbx.json";

    internal readonly FakeSecretFetcher Fetcher = new FakeSecretFetcher();
    internal readonly FakeClock Clock = new FakeClock();
    internal readonly List<string> LogMessages = new List<string>();

    /// <summary>The resolver for region <see cref="Region"/>.</summary>
    internal AwsSecretResolver Resolver { get; }

    /// <summary>The connection-string expander built on <see cref="Resolver"/>.</summary>
    internal AwsConnectionStringSecrets Connections => new AwsConnectionStringSecrets(Resolver);

    /// <summary>Creates the base setup with the default region.</summary>
    protected AwsSecretsTestBase()
    {
        Resolver = CreateResolver(Region);
    }

    /// <summary>Creates a resolver that uses this test's fetcher, clock and log.</summary>
    /// <param name="region">The region to configure; null or blank means no region.</param>
    internal AwsSecretResolver CreateResolver(string? region) =>
        new AwsSecretResolver(region, RegionSource, Fetcher, () => Clock.Now, (severity, exception, message) =>
        {
            lock (LogMessages)
                LogMessages.Add(message);
        });

    /// <summary>A secret whose SecretString is a JSON object built from the given string fields. A null value becomes JSON null.</summary>
    internal static AwsSecretVersion JsonVersion(string versionId, params (string Key, string? Value)[] fields)
    {
        var obj = new JsonObject();
        foreach (var (key, value) in fields)
            obj[key] = value == null ? null : JsonValue.Create(value);
        return new AwsSecretVersion(versionId, obj.ToJsonString());
    }

    /// <summary>A secret whose SecretString is the given text as it is.</summary>
    internal static AwsSecretVersion PlainVersion(string versionId, string? secretString) => new AwsSecretVersion(versionId, secretString);
}
