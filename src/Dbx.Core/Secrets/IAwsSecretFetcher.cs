namespace Dbx.Core.Secrets;

/// <summary>
/// Reads one secret from AWS. The real implementation calls Secrets Manager; tests supply a fake. Implementations are
/// called from whichever thread opens a connection or reads a config file, possibly several at once for different
/// secrets, so they must be thread-safe and may block.
/// </summary>
public interface IAwsSecretFetcher
{
    /// <summary>
    /// Reads the current version of a secret. The token is cancelled when the caller gives up (or, for the real fetcher, when
    /// the fetch times out); an implementation should stop and throw when it is cancelled.
    /// </summary>
    /// <param name="region">The region to read from.</param>
    /// <param name="secretId">The secret name or ARN.</param>
    /// <param name="cancellationToken">Cancels the fetch.</param>
    /// <returns>The version read.</returns>
    AwsSecretVersion Fetch(string region, string secretId, CancellationToken cancellationToken);
}
