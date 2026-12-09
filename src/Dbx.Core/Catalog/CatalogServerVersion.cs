using System.Globalization;

namespace Dbx.Core.Catalog;

/// <summary>
/// Reads the major version of a server from the text <c>DbConnection.ServerVersion</c> gives. Catalog queries use it to choose the
/// columns a server has: a text it cannot read is unknown, and the query then uses the oldest form.
/// </summary>
internal static class CatalogServerVersion
{
    /// <summary>
    /// The major version of a server's version text: <c>16.14</c> gives 16 (PostgreSQL), <c>15.00.4470</c> gives 15 (SQL Server),
    /// and text after the number, such as <c>16.4 (Debian 16.4-1)</c>, is ignored. A text with no leading number, or none at all,
    /// gives null: the server's version is then unknown, and no version-gated query path is taken.
    /// </summary>
    /// <param name="versionText">The text the connection gives; may be null.</param>
    /// <returns>The major version, or null when the text cannot be read.</returns>
    public static int? MajorOf(string? versionText)
    {
        if (string.IsNullOrWhiteSpace(versionText))
        {
            return null;
        }

        ReadOnlySpan<char> text = versionText.AsSpan().TrimStart();
        int end = 0;
        while (end < text.Length && char.IsAsciiDigit(text[end]))
        {
            end++;
        }

        return end > 0 && int.TryParse(text[..end], NumberStyles.None, CultureInfo.InvariantCulture, out int major)
            ? major
            : null;
    }
}
