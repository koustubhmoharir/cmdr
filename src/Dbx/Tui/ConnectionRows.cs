using Dbx.Core.Config;
using Shared.Tui;

namespace Dbx.Tui;

/// <summary>
/// The rows of the connections list, as text. Each row is a warning marker, the name, the provider's display name and the masked connection
/// string, in columns: the name and the provider are padded to the widest of them, and the masked string takes the rest of the width and is
/// cut with an ellipsis. A connection whose password is in plain text has <c>⚠</c> in the marker column; the others have spaces. An empty list
/// gives the empty message. Pure: no Terminal.Gui, no file.
/// </summary>
internal static class ConnectionRows
{
    /// <summary>The text shown when there are no connections.</summary>
    public const string EmptyMessage = "No connections yet. Ctrl+; adds one.";

    /// <summary>The marker of a connection with a plain-text password, which takes two columns with its space.</summary>
    public const string Warning = "⚠ ";

    // The marker column is two columns wide, with or without the warning, and the columns are separated by two spaces.
    private const int MarkerWidth = 2;
    private const string Gap = "  ";

    /// <summary>
    /// The rows for the connections in file order, each at most <paramref name="width"/> columns wide. The name column takes at most a
    /// third of the width, so that the masked string keeps room; the masked string is cut to what is left.
    /// </summary>
    /// <param name="connections">The connections in file order.</param>
    /// <param name="width">The width of the list in columns.</param>
    /// <returns>One row per connection, or the single empty message when there are none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connections"/> is <c>null</c>.</exception>
    public static IReadOnlyList<string> Lines(IReadOnlyList<ConnectionSpec> connections, int width)
    {
        ArgumentNullException.ThrowIfNull(connections);
        if (connections.Count == 0)
        {
            return [TextWidth.Truncate(EmptyMessage, width)];
        }

        int nameWidth = Math.Min(
            connections.Max(connection => TextWidth.Columns(connection.Name)),
            Math.Max(1, (width - MarkerWidth) / 3));
        int providerWidth = connections.Max(connection => TextWidth.Columns(connection.ProviderInfo.DisplayName));
        int maskedWidth = Math.Max(0, width - MarkerWidth - nameWidth - Gap.Length - providerWidth - Gap.Length);

        return connections.Select(connection => Row(connection, nameWidth, providerWidth, maskedWidth, width)).ToList();
    }

    /// <summary>Whether the connection's password is in plain text, so the list marks it.</summary>
    /// <param name="connection">The connection.</param>
    public static bool HasPlainTextPassword(ConnectionSpec connection) =>
        ConnectionStringMask.PlainTextPasswordKeywords(connection.ProviderInfo, connection.ConnectionString).Count > 0;

    // One row. The result is cut to the width as a whole, so a narrow list never draws past its edge.
    private static string Row(ConnectionSpec connection, int nameWidth, int providerWidth, int maskedWidth, int width)
    {
        string marker = HasPlainTextPassword(connection) ? Warning : new string(' ', MarkerWidth);
        string name = TextWidth.Fit(connection.Name, nameWidth);
        string provider = TextWidth.Fit(connection.ProviderInfo.DisplayName, providerWidth);
        string masked = TextWidth.Truncate(ConnectionStringMask.Mask(connection.ProviderInfo, connection.ConnectionString), maskedWidth);
        return TextWidth.Truncate(marker + name + Gap + provider + Gap + masked, width);
    }
}
