using Cfgedit.Core.Schema;
using Shared.Core;

namespace Cfgedit.Tui;

/// <summary>
/// What every hosted editor does before it shows its window, whether the window runs nested (<see cref="HostedEditor"/>) or in a tab of a host
/// (<see cref="TabConfigEditor"/>): the arguments are checked, the file is loaded, and the schema session is made with the host's schema and checks.
/// </summary>
internal static class HostedSetup
{
    /// <summary>
    /// Loads the file and makes the session that checks it against the host's schema. Nothing is shown here.
    /// </summary>
    /// <remarks>
    /// The schema is forced to the host's. The user's cfgedit settings are read, and nothing from them is changed. There is no fetcher and no
    /// cache of remote schemas: no network is used, and no question about one is asked. The file is loaded as a tab of its own loads
    /// it: the format comes from the extension, else from the first character.
    /// </remarks>
    /// <param name="path">The file to edit. The host checks that it exists before calling: a missing or unreadable file is an error.</param>
    /// <param name="hostName">The host's name, which names the forced schema in messages.</param>
    /// <param name="schema">The host's schema. It is used for the file whatever its <c>$schema</c> names.</param>
    /// <param name="checks">The host's application checks.</param>
    /// <returns>The loaded file and the schema session for it.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The path is empty, the host name is empty, or the schema is not an absolute URI.</exception>
    /// <exception cref="CfgeditException">The file cannot be read, or its format cannot be found.</exception>
    internal static (OpenedFile File, SchemaSession Schema) Prepare(string path, string hostName, Uri schema, IReadOnlyList<IConfigCheck> checks)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(checks);
        if (path.Trim().Length == 0)
        {
            throw new ArgumentException("the path is empty", nameof(path));
        }

        if (string.IsNullOrWhiteSpace(hostName))
        {
            throw new ArgumentException("the host name is empty", nameof(hostName));
        }

        if (!schema.IsAbsoluteUri)
        {
            throw new ArgumentException("the schema must be an absolute URI", nameof(schema));
        }

        // The same loader as a tab of its own: a missing or unreadable file throws here, before any window is made.
        OpenedFile file = CfgeditHost.Load(path, format: null);

        // The settings are the user's; the schema is forced to the host's, so the picks and catalogs are not consulted for it.
        var session = new SchemaSession(
            new SchemaOptions(HostSchema: schema, HostName: hostName),
            CfgeditSettings.LoadDefault(),
            SchemaSession.DefaultSources(SchemaSession.DefaultCache()),
            checks);
        return (file, session);
    }
}
