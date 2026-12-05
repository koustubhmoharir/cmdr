namespace Dbx.Core.Secrets;

/// <summary>
/// The secret versions used while expanding one value or one connection string, so that all placeholders that refer to the
/// same secret are filled from the same version.
/// </summary>
internal sealed class AwsSecretSnapshot
{
    private readonly AwsSecretResolver resolver;
    private readonly TimeSpan? maxAge;

    private AwsSecretSnapshot(AwsSecretResolver resolver, TimeSpan? maxAge)
    {
        this.resolver = resolver;
        this.maxAge = maxAge;
    }

    /// <summary>The versions used so far, keyed by the secret's cache entry.</summary>
    public Dictionary<AwsSecretEntry, AwsSecretVersion> Used { get; } = new Dictionary<AwsSecretEntry, AwsSecretVersion>();

    /// <summary>A snapshot for a whole config value: cached versions are re-fetched when older than 10 minutes.</summary>
    /// <param name="resolver">The resolver that owns the cache.</param>
    public static AwsSecretSnapshot ForSettings(AwsSecretResolver resolver) => new AwsSecretSnapshot(resolver, AwsSecretResolver.SettingsMaxAge);

    /// <summary>A snapshot for one connection string: any cached version is used, since a login failure triggers the re-fetch.</summary>
    /// <param name="resolver">The resolver that owns the cache.</param>
    public static AwsSecretSnapshot ForConnection(AwsSecretResolver resolver) => new AwsSecretSnapshot(resolver, null);

    /// <summary>Returns the text a placeholder refers to, using the version this snapshot already holds for the secret if any.</summary>
    /// <param name="secretRef">The placeholder.</param>
    /// <param name="context">Names the setting or connection in error messages.</param>
    /// <param name="cancellationToken">Cancels a fetch made by this call.</param>
    public string Value(AwsSecretRef secretRef, string context, CancellationToken cancellationToken)
    {
        var entry = resolver.EntryFor(secretRef, context);
        if (!Used.TryGetValue(entry, out var version))
        {
            version = entry.Current(maxAge, context, cancellationToken);
            Used[entry] = version;
        }
        return version.Value(secretRef, entry.Region, context);
    }
}
