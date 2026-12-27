using System.Text.RegularExpressions;

namespace Shared.Core;

/// <summary>Names for the folders that archives are extracted into.</summary>
public static class ArchiveNames
{
    // Two extensions that count as one, so that "foo.tar.gz" gives "foo" and not "foo.tar".
    private static readonly string[] CompoundExtensions = [".tar.gz", ".tar.bz2", ".tar.xz", ".tar.zst"];

    // The last part of a split rar, name.part1.rar or name.part01.rar, which the name of the archive does not include.
    private static readonly Regex RarPart = new(@"\.part\d+\.rar$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The name without its archive extension: the default name of a new folder for an extract. It is never empty.</summary>
    /// <param name="fileName">The file's name, not a path.</param>
    /// <returns>The name without its last extension, without ".tar.gz" and the like, and without ".partN.rar" of a split rar. A name with
    /// nothing before its extension, such as ".zip", is kept whole, so that the result is never empty.</returns>
    public static string Stem(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        Match part = RarPart.Match(fileName);
        if (part.Success && part.Index > 0)
        {
            return fileName[..part.Index];
        }

        foreach (string extension in CompoundExtensions)
        {
            if (fileName.Length > extension.Length && fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                return fileName[..^extension.Length];
            }
        }

        string stem = Path.GetFileNameWithoutExtension(fileName);
        if (stem.Length > 0)
        {
            return stem;
        }

        return fileName.Length > 0 ? fileName : "archive";
    }
}
