using System.Collections.Concurrent;
using System.Text;

namespace Dbx.Core.Secrets;

/// <summary>
/// Expands AWS secret placeholders in config values and, through <see cref="AwsConnectionStringSecrets"/>, in connection
/// strings. One resolver holds the region, the fetcher, the clock and the cache of secrets, so two resolvers never share
/// state (there is no static state). Secrets are cached per resolver instance.
/// </summary>
/// <remarks>
/// Cancellation: when the caller's token is cancelled, the call throws <see cref="OperationCanceledException"/> rather than
/// <see cref="AwsSecretException"/>. A fetch that times out after <see cref="FetchTimeout"/> is not cancellation by the caller
/// and is reported as an <see cref="AwsSecretException"/>, as any other failed read is.
/// </remarks>
public sealed class AwsSecretResolver
{
    /// <summary>A failed or successful re-fetch is retried no sooner than this after the previous attempt.</summary>
    internal static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(30);

    /// <summary>A cached value used for a whole config value is re-fetched when it is older than this.</summary>
    internal static readonly TimeSpan SettingsMaxAge = TimeSpan.FromMinutes(10);

    /// <summary>The longest a single Secrets Manager call may take before it is reported as an error.</summary>
    internal static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(30);

    private readonly string? region;
    private readonly string regionSource;
    private readonly IAwsSecretFetcher fetcher;
    private readonly Func<DateTime> utcNow;
    private readonly Action<SecretLogSeverity, Exception?, string>? log;
    private readonly ConcurrentDictionary<string, AwsSecretEntry> entries = new ConcurrentDictionary<string, AwsSecretEntry>(StringComparer.Ordinal);

    /// <summary>
    /// Creates a resolver. Creating one does not contact AWS; the first fetch does, and the credential source is logged then.
    /// </summary>
    /// <param name="region">
    /// The region of secrets given by name. Blank means there is none, and a placeholder that names a secret by name then
    /// fails with a message that says where to set it. Secrets given by ARN always use the region in their ARN.
    /// </param>
    /// <param name="regionSource">
    /// Names the setting that holds the region, for error messages, for example
    /// "secrets.aws.region in /home/u/.config/dbx/dbx.json". Must not be blank.
    /// </param>
    /// <param name="fetcher">Reads secrets; null uses Secrets Manager. Tests pass a fake.</param>
    /// <param name="utcNow">The clock used for cache ages and the refresh throttle; null uses the system UTC clock.</param>
    /// <param name="log">Receives messages about fetches and failures; null drops them. Messages never contain a secret value.</param>
    /// <exception cref="ArgumentException"><paramref name="regionSource"/> is blank.</exception>
    public AwsSecretResolver(string? region, string regionSource, IAwsSecretFetcher? fetcher = null, Func<DateTime>? utcNow = null, Action<SecretLogSeverity, Exception?, string>? log = null)
    {
        if (string.IsNullOrWhiteSpace(regionSource))
            throw new ArgumentException("The region source must be specified.", nameof(regionSource));
        this.region = string.IsNullOrWhiteSpace(region) ? null : region.Trim();
        this.regionSource = regionSource;
        this.fetcher = fetcher ?? new AwsSecretsManagerFetcher(log);
        this.utcNow = utcNow ?? (() => DateTime.UtcNow);
        this.log = log;
    }

    /// <summary>
    /// Expands placeholders in a whole config value (for example an IConfiguration value). Values without a placeholder are
    /// returned unchanged, and AWS is not contacted for them. Secret values are cached and re-fetched when older than 10
    /// minutes; if a re-fetch fails, the cached value is used and a warning is logged.
    /// </summary>
    /// <param name="value">The value to expand.</param>
    /// <param name="context">
    /// Names the setting in error messages, for example "Configuration key 'ALM:Database:ConnectionString'".
    /// </param>
    /// <param name="cancellationToken">Cancels a fetch the expansion has to make.</param>
    /// <returns>The expanded value.</returns>
    /// <exception cref="AwsSecretException">A placeholder is malformed or cannot be resolved. The message contains no secret value.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled <paramref name="cancellationToken"/>.</exception>
    public string ExpandValue(string value, string context, CancellationToken cancellationToken = default)
    {
        if (!AwsSecretPlaceholders.MayContainPlaceholder(value))
            return value;
        return ExpandText(value, context, AwsSecretSnapshot.ForSettings(this), cancellationToken);
    }

    internal string ExpandText(string text, string context, AwsSecretSnapshot snapshot, CancellationToken cancellationToken)
        => ExpandText(AwsSecretPlaceholders.Parse(text, context), context, snapshot, cancellationToken);

    internal string ExpandText(List<AwsSecretPart> parts, string context, AwsSecretSnapshot snapshot, CancellationToken cancellationToken)
    {
        var sb = new StringBuilder();
        foreach (var part in parts)
        {
            if (part.Ref == null)
                sb.Append(part.Literal);
            else
                sb.Append(snapshot.Value(part.Ref, context, cancellationToken));
        }
        return sb.ToString();
    }

    internal IAwsSecretFetcher Fetcher => fetcher;

    internal DateTime UtcNow() => utcNow();

    internal void Log(SecretLogSeverity severity, Exception? exception, string message)
        => log?.Invoke(severity, exception, message);

    internal AwsSecretEntry EntryFor(AwsSecretRef secretRef, string context)
    {
        var entryRegion = RegionFor(secretRef, context);
        return entries.GetOrAdd(entryRegion + "\n" + secretRef.SecretId, _ => new AwsSecretEntry(this, entryRegion, secretRef.SecretId));
    }

    private string RegionFor(AwsSecretRef secretRef, string context)
    {
        if (secretRef.ArnRegion != null)
            return secretRef.ArnRegion;
        if (region != null)
            return region;
        throw new AwsSecretException($"{context} refers to the AWS secret '{secretRef.SecretId}' by name, so its region is taken from {regionSource}, but it is not set. Set {regionSource} or use the secret's ARN.");
    }
}
