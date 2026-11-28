using Cfgedit.Core.Schema;
using Shared.Core;
using Terminal.Gui.App;

namespace Cfgedit.Tui;

/// <summary>
/// Shows the cfgedit window for one file inside a host application's running Terminal.Gui application: the host calls <see cref="Edit"/> from
/// one of its own windows or dialogs, and the window runs nested in the host's <see cref="IApplication"/> until the user leaves it with Ctrl+Q.
/// The host's window is not changed; it redraws when <see cref="Edit"/> returns. See docs/hosted-cfgedit-design.md, section 4.
/// </summary>
public static class HostedEditor
{
    /// <summary>
    /// Shows the editor for <paramref name="path"/> and returns when the user leaves it.
    /// </summary>
    /// <remarks>
    /// The file is loaded the way the standalone editor opens a file from the command line: the format comes from the extension, else from the first
    /// character. A file whose text does not parse opens in text mode, at the error, as it does standalone. The schema is <paramref name="options"/>'
    /// <see cref="HostedEditorOptions.Schema"/>, always: the file's own <c>$schema</c> is not used, and a different one is shown as a warning. The
    /// file's checks are the host's <see cref="HostedEditorOptions.Checks"/>. There is no network: a remote schema is never fetched, and no question
    /// about one is asked. Ctrl+O and the schema picker are not offered. The user's cfgedit settings are read, and nothing from them is changed.
    /// The file is not added to cfgedit's recent list; the host keeps its own list.
    /// </remarks>
    /// <param name="app">The host's running application, which the editor's window runs in.</param>
    /// <param name="path">The file to edit. The host checks that it exists before calling: a missing or unreadable file is an error.</param>
    /// <param name="options">The host's name, schema and checks.</param>
    /// <returns>Whether any save succeeded while the editor was open.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The path is empty, the host name is empty, or the schema is not an absolute URI.</exception>
    /// <exception cref="CfgeditException">
    /// The file cannot be read (missing, a folder, unreadable), or its format cannot be found. Nothing is shown, and the editor is not run.
    /// </exception>
    public static HostedEditResult Edit(IApplication app, string path, HostedEditorOptions options)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Schema);
        ArgumentNullException.ThrowIfNull(options.Checks);
        if (path.Trim().Length == 0)
        {
            throw new ArgumentException("the path is empty", nameof(path));
        }

        if (string.IsNullOrWhiteSpace(options.HostName))
        {
            throw new ArgumentException("the host name is empty", nameof(options));
        }

        if (!options.Schema.IsAbsoluteUri)
        {
            throw new ArgumentException("the schema must be an absolute URI", nameof(options));
        }

        // The same loader as the standalone editor's command line: a missing or unreadable file throws here, before any window is made.
        OpenedFile file = CfgeditHost.Load(path, format: null);

        // The settings are the user's, as standalone; the schema is forced to the host's, so the picks and catalogs are not consulted for it. No
        // fetcher and no cache for the window: no network and no host question.
        var session = new SchemaSession(
            new SchemaOptions(HostSchema: options.Schema, HostName: options.HostName),
            CfgeditSettings.LoadDefault(),
            SchemaSession.DefaultSources(SchemaSession.DefaultCache()),
            options.Checks);

        // The window never asks for another file: the picker is cancelled if it were ever shown, and there is no recent list.
        using var window = new MainWindow(
            file,
            () => (PickOutcome.Back, null),
            schema: session,
            hostName: options.HostName);
        app.Run(window);
        return new HostedEditResult(window.Saved);
    }
}

/// <summary>What a host gives the hosted editor.</summary>
/// <param name="HostName">
/// The host's name: the title ends with it (<c>app.json [json] schema: cmdr — cmdr</c>) and the quit key reads <c>^Q Back to cmdr</c>.
/// </param>
/// <param name="Schema">The host's schema. It is used for the file whatever its <c>$schema</c> names; a different reference is a warning.</param>
/// <param name="Checks">
/// The host's application checks. Those whose <see cref="IConfigCheck.SchemaId"/> is <paramref name="Schema"/> run on the file, and their
/// problems are shown with the schema's.
/// </param>
public sealed record HostedEditorOptions(string HostName, Uri Schema, IReadOnlyList<IConfigCheck> Checks);

/// <summary>The outcome of a hosted edit.</summary>
/// <param name="Saved">True when any save succeeded while the editor was open. The host reloads its configuration when it is true.</param>
public sealed record HostedEditResult(bool Saved);
