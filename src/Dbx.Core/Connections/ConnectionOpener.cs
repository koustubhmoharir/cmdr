using System.Data.Common;
using System.Diagnostics;
using Dbx.Core.Config;
using Dbx.Core.Providers;
using Dbx.Core.Secrets;

namespace Dbx.Core.Connections;

/// <summary>
/// Opens the connections of a configuration file. One opener holds one secret resolver, so every connection it opens shares the
/// secret cache: a secret is read at most once per refresh interval however many connections use it. A spec that carries a
/// <see cref="ConnectionSpec.Password"/> (a password typed for the session) has that password put in place of the one its
/// connection string gives; the file never holds it.
/// </summary>
/// <remarks>
/// Errors: the caller's cancellation surfaces as <see cref="OperationCanceledException"/>. A provider's <see cref="DbException"/>
/// and an <see cref="AwsSecretException"/> become a <see cref="DbxException"/> that names the connection and has the original as
/// its inner exception. Other exceptions are not caught. No message contains the resolved connection string. A failed open
/// disposes its connection.
/// </remarks>
public sealed class ConnectionOpener
{
    private readonly IConnectionStringSecrets secrets;

    /// <summary>Creates the opener for a configuration file.</summary>
    /// <param name="config">The configuration whose connections are opened; its region is used for secrets given by name.</param>
    /// <param name="fetcher">Reads secrets; null uses Secrets Manager. Tests pass a fake.</param>
    /// <param name="utcNow">The clock used for the secret cache and the refresh throttle; null uses the system UTC clock.</param>
    /// <param name="log">Receives messages from the secrets code; null drops them. Messages never contain a secret value.</param>
    public ConnectionOpener(
        DbxConfig config,
        IAwsSecretFetcher? fetcher = null,
        Func<DateTime>? utcNow = null,
        Action<SecretLogSeverity, Exception?, string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        var resolver = new AwsSecretResolver(config.AwsRegion, $"secrets.aws.region in {config.Path}", fetcher, utcNow, log);
        secrets = new AwsConnectionStringSecrets(resolver);
    }

    /// <summary>
    /// Opens a connection. The connection string's secret placeholders are expanded on a background thread. When the open fails
    /// with a login error whose secret has been rotated, the string is expanded again and the open is retried once. When the spec has
    /// a session password, it replaces the password of the expanded string on each attempt; the placeholders are expanded first, so
    /// the typed password is never read as one.
    /// </summary>
    /// <param name="spec">The connection to open.</param>
    /// <param name="cancellationToken">Cancels the open, including a secret fetch.</param>
    /// <returns>The open connection. The caller disposes it.</returns>
    /// <exception cref="DbxException">The connection string is not valid for its provider, a secret cannot be read, or the database refused the open.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled <paramref name="cancellationToken"/>.</exception>
    public async Task<OpenedConnection> OpenAsync(ConnectionSpec spec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(spec);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return await OpenAttemptsAsync(spec, cancellationToken).ConfigureAwait(false);
        }
        catch (AwsSecretException ex)
        {
            throw new DbxException(Message(spec, ex.Message), ex);
        }
        catch (DbException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (DbException ex)
        {
            throw new DbxException(Message(spec, ex.Message), ex);
        }
    }

    /// <summary>
    /// Opens the connection and returns the server's version, data source and database. The connection is closed before the result
    /// is returned.
    /// </summary>
    /// <param name="spec">The connection to test.</param>
    /// <param name="cancellationToken">Cancels the test.</param>
    /// <returns>What the connection reported, and the time the test took.</returns>
    /// <exception cref="DbxException">The connection could not be opened; see <see cref="OpenAsync"/>.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled <paramref name="cancellationToken"/>.</exception>
    public async Task<ConnectionTestResult> TestAsync(ConnectionSpec spec, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        await using OpenedConnection opened = await OpenAsync(spec, cancellationToken).ConfigureAwait(false);
        DbConnection connection = opened.Connection;
        string serverVersion = connection.ServerVersion;
        string dataSource = connection.DataSource;
        string database = connection.Database;
        await connection.CloseAsync().ConfigureAwait(false);
        stopwatch.Stop();
        return new ConnectionTestResult(serverVersion, dataSource, database, stopwatch.Elapsed);
    }

    // One open, and at most one more after a rotated secret. Each attempt has its own connection, which is disposed when the attempt fails.
    private async Task<OpenedConnection> OpenAttemptsAsync(ConnectionSpec spec, CancellationToken cancellationToken)
    {
        bool retried = false;
        while (true)
        {
            var (connection, state) = await CreateAsync(spec, cancellationToken).ConfigureAwait(false);
            try
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                return new OpenedConnection(spec, connection, spec.ProviderInfo.Dialect);
            }
            catch (Exception ex)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                // The secret check does a blocking fetch, so it runs on a thread-pool thread.
                if (ex is OperationCanceledException || retried || state == null
                    || !await Task.Run(() => secrets.ShouldRetry(state, ex, cancellationToken), cancellationToken).ConfigureAwait(false))
                {
                    throw;
                }

                retried = true;
            }
        }
    }

    // Expands the placeholders on a thread-pool thread and creates a connection with the expanded string. The expanded string is
    // passed to the connection only; it is not kept.
    private async Task<(DbConnection Connection, object? State)> CreateAsync(ConnectionSpec spec, CancellationToken cancellationToken)
    {
        DbProviderFactory factory = spec.ProviderInfo.Factory;
        (string connectionString, object? state) = await Task.Run(() =>
        {
            string expanded = secrets.Resolve(spec.ConnectionString, factory, cancellationToken, out object? expandedState);
            return (expanded, expandedState);
        }, cancellationToken).ConfigureAwait(false);

        DbConnection connection = factory.CreateConnection()
            ?? throw new DbxException(Message(spec, $"{spec.ProviderInfo.DisplayName} did not create a connection."));
        try
        {
            connection.ConnectionString = spec.Password is { } password ? WithSessionPassword(spec, connectionString, password) : connectionString;
        }
        catch (ArgumentException ex)
        {
            connection.Dispose();
            throw new DbxException(Message(spec, $"the connection string is not valid for {spec.ProviderInfo.DisplayName}: {ex.Message}"), ex);
        }

        return (connection, state);
    }

    // Replaces the password of an expanded connection string with the session password. The string is expanded before this runs, so a
    // typed password that contains "${" is never read as a placeholder. Every password keyword the string holds is removed first, so
    // no other spelling of the password survives; the value is then set under the provider's first password keyword. The builder's
    // errors name keywords, not values, so the message of a failure never shows the password.
    private static string WithSessionPassword(ConnectionSpec spec, string expandedConnectionString, SessionPassword password)
    {
        DbConnectionStringBuilder builder = spec.ProviderInfo.Factory.CreateConnectionStringBuilder()
            ?? throw new DbxException(Message(spec, $"{spec.ProviderInfo.DisplayName} did not create a connection string builder."));
        builder.ConnectionString = expandedConnectionString;
        foreach (string keyword in spec.ProviderInfo.PasswordKeywords)
        {
            if (builder.ContainsKey(keyword))
            {
                builder.Remove(keyword);
            }
        }

        builder[spec.ProviderInfo.PasswordKeywords[0]] = password.Value;
        return builder.ConnectionString;
    }

    private static string Message(ConnectionSpec spec, string detail) => $"connection '{spec.Name}': {detail}";
}
