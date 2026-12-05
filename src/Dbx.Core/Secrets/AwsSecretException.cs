namespace Dbx.Core.Secrets;

/// <summary>
/// An expected failure with an AWS secret placeholder: malformed syntax, a secret that cannot be read, a missing key or a
/// region that is not known. The message names the connection or config entry, the secret, the JSON key and the region,
/// and never a secret value. Cancellation is not wrapped in this exception: when the caller cancels, the
/// <see cref="OperationCanceledException"/> reaches the caller unchanged.
/// </summary>
public class AwsSecretException : DbxException
{
    /// <summary>Creates the exception with a message for the user.</summary>
    /// <param name="message">The message; it must not contain a secret value.</param>
    /// <param name="innerException">The error from AWS or the fetcher, when there is one.</param>
    public AwsSecretException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
