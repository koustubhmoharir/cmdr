namespace Dbx.Core.Secrets;

/// <summary>
/// Cache of one secret in one region. Fetches are serialized per secret, so concurrent callers share one fetch, and a
/// refresh contacts AWS at most once per <see cref="AwsSecretResolver"/> refresh interval (30 seconds).
/// </summary>
/// <remarks>
/// A fetch that fails for any reason other than the caller's cancellation is reported as an <see cref="AwsSecretException"/>.
/// When the caller's token is cancelled, the <see cref="OperationCanceledException"/> is passed through unchanged, and the
/// cache is left as it was.
/// </remarks>
internal sealed class AwsSecretEntry
{
    private readonly AwsSecretResolver resolver;
    private readonly object gate = new object();
    private volatile AwsSecretVersion? current;
    private DateTime fetchedAtUtc;
    private DateTime lastAttemptUtc = DateTime.MinValue;

    /// <summary>Creates the cache for one secret.</summary>
    /// <param name="resolver">The resolver that owns the clock, fetcher and log.</param>
    /// <param name="region">The region the secret is read from.</param>
    /// <param name="secretId">The secret name or ARN.</param>
    public AwsSecretEntry(AwsSecretResolver resolver, string region, string secretId)
    {
        this.resolver = resolver;
        Region = region;
        SecretId = secretId;
    }

    /// <summary>The region the secret is read from.</summary>
    public string Region { get; }

    /// <summary>The secret name or ARN.</summary>
    public string SecretId { get; }

    /// <summary>
    /// Returns the cached version, fetching it if there is none or (when maxAge is given) it is older than maxAge. A stale
    /// version is re-fetched at most once per refresh interval; when that re-fetch fails, the stale version is used and a
    /// warning is logged.
    /// </summary>
    /// <param name="maxAge">The age after which the version is re-fetched, or null to use whatever is cached.</param>
    /// <param name="context">Names the setting or connection in error messages.</param>
    /// <param name="cancellationToken">Cancels a fetch made by this call.</param>
    /// <exception cref="OperationCanceledException">The caller cancelled the token during a fetch.</exception>
    public AwsSecretVersion Current(TimeSpan? maxAge, string context, CancellationToken cancellationToken)
    {
        var version = current;
        if (version != null && (maxAge == null || resolver.UtcNow() - fetchedAtUtc <= maxAge.Value))
            return version;
        lock (gate)
        {
            version = current;
            var now = resolver.UtcNow();
            if (version == null)
                return Fetch(context, cancellationToken);
            if (maxAge == null || now - fetchedAtUtc <= maxAge.Value || now - lastAttemptUtc < AwsSecretResolver.RefreshInterval)
                return version;
            try
            {
                return Fetch(context, cancellationToken);
            }
            catch (AwsSecretException ex)
            {
                resolver.Log(SecretLogSeverity.Warn, ex, $"Could not re-fetch AWS secret '{SecretId}' (region {Region}); using the value fetched at {fetchedAtUtc:u}.");
                return version;
            }
        }
    }

    /// <summary>
    /// Called after the version <paramref name="usedVersionId"/> was rejected by the database. Returns true when a different
    /// version is now current, either because another caller already refreshed it or because a fetch found a new one.
    /// </summary>
    /// <param name="usedVersionId">The version whose credentials were rejected.</param>
    /// <param name="context">Names the connection in error messages.</param>
    /// <param name="cancellationToken">Cancels the fetch.</param>
    /// <exception cref="OperationCanceledException">The caller cancelled the token during the fetch.</exception>
    public bool Refresh(string usedVersionId, string context, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            var version = current;
            if (version != null && version.VersionId != usedVersionId)
                return true;
            if (resolver.UtcNow() - lastAttemptUtc < AwsSecretResolver.RefreshInterval)
                return false;
            try
            {
                version = Fetch(context, cancellationToken);
            }
            catch (AwsSecretException ex)
            {
                resolver.Log(SecretLogSeverity.Error, ex, ex.Message);
                return false;
            }
            bool changed = version.VersionId != usedVersionId;
            resolver.Log(SecretLogSeverity.Info, null, $"Re-fetched AWS secret '{SecretId}' (region {Region}) after a database login failure; the version {(changed ? "changed" : "did not change")}.");
            return changed;
        }
    }

    // Must be called with gate held.
    private AwsSecretVersion Fetch(string context, CancellationToken cancellationToken)
    {
        lastAttemptUtc = resolver.UtcNow();
        AwsSecretVersion version;
        try
        {
            version = resolver.Fetcher.Fetch(Region, SecretId, cancellationToken);
        }
        catch (Exception ex) when (cancellationToken.IsCancellationRequested)
        {
            // The caller gave up: surface cancellation itself, not a wrapped error.
            throw new OperationCanceledException("Reading the AWS secret was cancelled.", ex, cancellationToken);
        }
        catch (Exception ex)
        {
            // Includes the 30 s fetch timeout, which the fetcher reports as an error of its own (not as caller cancellation).
            throw new AwsSecretException($"{context}: could not read AWS secret '{SecretId}' (region {Region}): {ex.Message}", ex);
        }
        current = version;
        fetchedAtUtc = resolver.UtcNow();
        return version;
    }
}
