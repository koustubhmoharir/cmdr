using System.Globalization;

namespace Cfgedit.Core.Schema;

/// <summary>JSON pointer helpers. Pointers inside the engine are kept in their escaped form (<c>~0</c>, <c>~1</c>), never percent-encoded.</summary>
internal static class SchemaPointer
{
    /// <summary>Escapes one reference token (RFC 6901): <c>~</c> becomes <c>~0</c>, <c>/</c> becomes <c>~1</c>.</summary>
    public static string Escape(string token) =>
        token.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);

    /// <summary>Appends one token to an escaped pointer.</summary>
    public static string Append(string pointer, string token) => pointer + "/" + Escape(token);

    /// <summary>Appends one array index to an escaped pointer.</summary>
    public static string Append(string pointer, int index) => pointer + "/" + index.ToString(CultureInfo.InvariantCulture);

    /// <summary>The fragment of a URI for an escaped pointer: each token percent-encoded, the separators kept.</summary>
    public static string ToUriFragment(string pointer)
    {
        if (pointer.Length == 0)
        {
            return "";
        }

        return string.Join('/', pointer.Split('/').Select(token => Uri.EscapeDataString(token)));
    }

    /// <summary>
    /// Parses an unescaped JSON pointer (the text after <c>#</c> once it is percent-decoded) into its reference tokens. The pointer is
    /// <c>""</c> for the whole document, or starts with <c>/</c>.
    /// </summary>
    /// <returns>False when the text is not a JSON pointer.</returns>
    public static bool TryParseTokens(string pointer, out List<string> tokens)
    {
        tokens = [];
        if (pointer.Length == 0)
        {
            return true;
        }

        if (pointer[0] != '/')
        {
            return false;
        }

        foreach (string raw in pointer[1..].Split('/'))
        {
            tokens.Add(raw.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal));
        }

        return true;
    }

    /// <summary>
    /// Parses the fragment of a reference (the text after <c>#</c>, still percent-encoded) as a JSON pointer.
    /// </summary>
    public static bool TryParseFragment(string fragment, out List<string> tokens) =>
        TryParseTokens(Uri.UnescapeDataString(fragment), out tokens);
}
