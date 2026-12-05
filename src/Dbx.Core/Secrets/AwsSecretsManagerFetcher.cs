using System.Collections.Concurrent;
using Amazon;
using Amazon.Runtime;
using Amazon.Runtime.Credentials;
using Amazon.SecretsManager;
using Amazon.SecretsManager.Model;

namespace Dbx.Core.Secrets;

/// <summary>
/// Reads secrets from AWS Secrets Manager with the SDK's default credential chain. Credentials are resolved on the first
/// fetch, and a failed resolution (for example a transient metadata service error) is retried on the next fetch. One client
/// is kept per region. Each fetch is limited to <see cref="AwsSecretResolver"/>'s fetch timeout; the caller's token is
/// linked to that timeout.
/// </summary>
/// <remarks>
/// The fetch blocks the calling thread until the SDK call completes. That is intended: dbx calls it on background threads
/// (when a connection is opened or a config file is read), so no Task.Run is needed to avoid a deadlock on a UI thread.
/// </remarks>
internal sealed class AwsSecretsManagerFetcher : IAwsSecretFetcher
{
    private readonly Action<SecretLogSeverity, Exception?, string>? log;
    private readonly ConcurrentDictionary<string, AmazonSecretsManagerClient> clients = new ConcurrentDictionary<string, AmazonSecretsManagerClient>(StringComparer.Ordinal);
    private readonly object credentialsGate = new object();
    private AWSCredentials? credentials;

    /// <summary>Creates the fetcher.</summary>
    /// <param name="log">Receives the credential source once it is known, or null to drop messages.</param>
    public AwsSecretsManagerFetcher(Action<SecretLogSeverity, Exception?, string>? log)
    {
        this.log = log;
    }

    // Not Lazy<T>: a failed resolution must be retried on the next fetch.
    private AWSCredentials Credentials()
    {
        lock (credentialsGate)
        {
            if (credentials == null)
            {
                credentials = DefaultAWSCredentialsIdentityResolver.GetCredentials(null);
                log?.Invoke(SecretLogSeverity.Info, null, $"AWS secrets: using credentials from {credentials.GetType().Name}");
            }
            return credentials;
        }
    }

    /// <inheritdoc/>
    public AwsSecretVersion Fetch(string region, string secretId, CancellationToken cancellationToken)
    {
        var client = clients.GetOrAdd(region, r => new AmazonSecretsManagerClient(Credentials(), RegionEndpoint.GetBySystemName(r)));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(AwsSecretResolver.FetchTimeout);
        var response = client.GetSecretValueAsync(new GetSecretValueRequest { SecretId = secretId }, cts.Token).GetAwaiter().GetResult();
        return new AwsSecretVersion(response.VersionId, response.SecretString);
    }
}
