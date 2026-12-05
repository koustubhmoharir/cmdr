using System.Data.Common;

namespace Dbx.Core.Secrets;

/// <summary>
/// Expands secret placeholders in a connection string when a connection is opened. The connection code calls
/// <see cref="Resolve"/> to get the string to open with, and, when the open fails, calls <see cref="ShouldRetry"/> to see
/// whether a rotated secret means the string should be expanded again and the open retried once.
/// </summary>
/// <remarks>
/// Cancellation: both methods take a token. When it is cancelled, they throw <see cref="OperationCanceledException"/>
/// (not <see cref="AwsSecretException"/>). Implementations may block the calling thread while a secret is fetched.
/// </remarks>
public interface IConnectionStringSecrets
{
    /// <summary>
    /// Returns the connection string to open with. The state it returns is passed to <see cref="ShouldRetry"/>; it is null
    /// when nothing was expanded, in which case the string is returned unchanged.
    /// </summary>
    /// <param name="connectionString">The connection string as stored, possibly with placeholders.</param>
    /// <param name="factory">The provider's factory, used to type-check keywords; null when the provider has none.</param>
    /// <param name="cancellationToken">Cancels a fetch made while expanding.</param>
    /// <param name="state">Receives the state for <see cref="ShouldRetry"/>, or null.</param>
    /// <returns>The expanded connection string.</returns>
    /// <exception cref="AwsSecretException">A placeholder is malformed or cannot be resolved. No message contains a secret value.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled <paramref name="cancellationToken"/>.</exception>
    string Resolve(string connectionString, DbProviderFactory? factory, CancellationToken cancellationToken, out object? state);

    /// <summary>
    /// True when the open failed because of a login error and the secret has changed since the string was expanded, so the
    /// string should be expanded again and the open retried. A secret is re-fetched at most once per 30 seconds.
    /// </summary>
    /// <param name="state">The state returned by <see cref="Resolve"/>.</param>
    /// <param name="openError">The error the open failed with.</param>
    /// <param name="cancellationToken">Cancels the re-fetch.</param>
    /// <exception cref="OperationCanceledException">The caller cancelled <paramref name="cancellationToken"/> during the re-fetch.</exception>
    bool ShouldRetry(object? state, Exception openError, CancellationToken cancellationToken);
}
