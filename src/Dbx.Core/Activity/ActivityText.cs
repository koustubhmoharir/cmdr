using System.Text.RegularExpressions;

namespace Dbx.Core.Activity;

/// <summary>Turns query text into the single line the activity view shows.</summary>
public static class ActivityText
{
    private static readonly Regex WhiteSpaceRuns = new(@"\s+", RegexOptions.CultureInvariant);

    /// <summary>
    /// The text with every run of white space, line breaks included, replaced by one space, and the ends trimmed. Null gives an empty text.
    /// </summary>
    /// <param name="query">The query text, or null.</param>
    public static string OneLine(string? query)
    {
        if (query is null)
        {
            return string.Empty;
        }

        return WhiteSpaceRuns.Replace(query, " ").Trim();
    }
}
