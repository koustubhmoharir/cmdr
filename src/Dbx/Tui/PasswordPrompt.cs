using Dbx.Core.Config;
using Dbx.Core.Connections;
using Terminal.Gui.App;

namespace Dbx.Tui;

/// <summary>
/// Gives a connection the password it needs before it is tested or opened. A connection whose spec already has a password is used as it is. A
/// connection whose string gives no password where one is needed (see <see cref="PasswordRequirement"/>) asks for one in the password prompt. The
/// typed password goes into the spec for the session only; an empty answer leaves the spec as it is, for a login that needs no password.
/// </summary>
internal static class PasswordPrompt
{
    /// <summary>
    /// The spec to test or open: the spec itself when no password is asked for, else the spec with the typed password for the session.
    /// </summary>
    /// <param name="app">The running application: the prompt is shown on it.</param>
    /// <param name="spec">The connection.</param>
    /// <param name="sources">Where the environment, the pgpass file and the default user come from; null uses the real machine. Tests pass fakes.</param>
    /// <returns>The spec to use, or <c>null</c> when the prompt was cancelled.</returns>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public static ConnectionSpec? Prepare(IApplication app, ConnectionSpec spec, PasswordSources? sources = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(spec);
        if (spec.Password is not null)
        {
            return spec;
        }

        PasswordNeed? need = PasswordRequirement.Check(spec.ProviderInfo, spec.ConnectionString, sources);
        if (need is null)
        {
            return spec;
        }

        string? typed = PasswordPromptDialog.Ask(app, spec.Name, need.Login);
        if (typed is null)
        {
            return null;
        }

        return typed.Length == 0 ? spec : spec with { Password = new SessionPassword(typed) };
    }
}
