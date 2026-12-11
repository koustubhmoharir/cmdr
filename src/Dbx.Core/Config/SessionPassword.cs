namespace Dbx.Core.Config;

/// <summary>
/// A password typed by the user for one session of a connection that is saved without its password. It is held in memory for the
/// session only and is never written to the configuration file. <see cref="ToString"/> hides the value, so a record that holds one
/// (such as <see cref="ConnectionSpec"/>) prints without the password.
/// </summary>
public sealed class SessionPassword
{
    /// <summary>Creates a session password.</summary>
    /// <param name="value">The password as the user typed it. Never null; it may be empty.</param>
    public SessionPassword(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Value = value;
    }

    /// <summary>The password. Read it only to give it to a connection; never print or log it.</summary>
    public string Value { get; }

    /// <summary>Always <c>********</c>. The password is never shown in text.</summary>
    public override string ToString() => "********";
}
