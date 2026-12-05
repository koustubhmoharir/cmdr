namespace Dbx.Core.Secrets;

/// <summary>
/// How serious a message from the secrets code is. The caller decides where messages go (a log file, the console, nowhere);
/// the secrets code only says whether a message is routine, a degraded result or a failure.
/// </summary>
public enum SecretLogSeverity
{
    /// <summary>A routine event, such as the credential source used or a secret that was re-fetched.</summary>
    Info,

    /// <summary>A problem that was worked around, such as a re-fetch that failed while an older value is still used.</summary>
    Warn,

    /// <summary>A failure that the caller sees as an error (for example a re-fetch after a login failure that failed).</summary>
    Error,
}
