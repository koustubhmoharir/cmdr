using Shared.Core;

namespace Cfgedit.Tui;

/// <summary>What a host gives an editor that is embedded in one of its tabs (see <see cref="TabConfigEditor"/>).</summary>
/// <param name="HostName">
/// The host's name, which names the forced schema in messages. It is not shown in the window: the window is in the host's tab.
/// </param>
/// <param name="Schema">The host's schema. It is used for the file whatever its <c>$schema</c> names; a different reference is a warning.</param>
/// <param name="Checks">
/// The host's application checks. Those whose <see cref="IConfigCheck.SchemaId"/> is <paramref name="Schema"/> run on the file, and their
/// problems are shown with the schema's.
/// </param>
/// <param name="BackTo">The place F4 goes back to, such as <c>commands</c> or <c>logs</c>. It is shown in the hints and the palette.</param>
/// <param name="FileLabel">The file's name as the detail line shows it, before the window's own information.</param>
public sealed record TabConfigEditorOptions(string HostName, Uri Schema, IReadOnlyList<IConfigCheck> Checks, string BackTo, string FileLabel)
{
    /// <summary>
    /// The palette's name of the command that asks the host to browse (Ctrl+O), for a host where it shows something else than files, or null for
    /// <c>Browse files</c>.
    /// </summary>
    public string? BrowseName { get; init; }

    /// <summary>What the hint of that key says, such as <c>Configs</c>, or null for <c>Browse</c>.</summary>
    public string? BrowseHint { get; init; }
}
