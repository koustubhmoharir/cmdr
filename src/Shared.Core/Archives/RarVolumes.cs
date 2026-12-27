using System.Text.RegularExpressions;
using SharpCompress.Archives.Rar;
using SharpCompress.Common.Rar;
using SharpCompress.Readers;

namespace Shared.Core;

/// <summary>
/// The parts of a rar archive. A split archive is named <c>name.part1.rar</c>, <c>name.part2.rar</c> … (the number with or without leading
/// zeros), or <c>name.rar</c> followed by <c>name.r00</c>, <c>name.r01</c> …. The parts are found by name in the folder of the file that was
/// given, whichever part that is, and are numbered from 1 in that order: <c>name.rar</c> is part 1 in the second naming.
/// </summary>
internal static class RarVolumes
{
    private static readonly Regex PartName = new(@"^(?<base>.+)\.part(?<number>\d+)\.rar$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex OldName = new(@"^(?<base>.+)\.(?:rar|r(?<number>\d{2,}))$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The files of the archive that <paramref name="path"/> belongs to, in order from part 1. A file that is not split is its own only part.</summary>
    /// <param name="path">The file that was chosen. It may be any part.</param>
    /// <exception cref="ArchiveException">A part is missing, or the parts are not found by name.</exception>
    internal static IReadOnlyList<string> Find(string path)
    {
        string name = Path.GetFileName(path);
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        bool partStyle = PartName.IsMatch(name);
        Match given = partStyle ? PartName.Match(name) : OldName.Match(name);
        if (!given.Success)
        {
            return [path];
        }

        string baseName = given.Groups["base"].Value;
        Regex candidate = partStyle
            ? new Regex("^" + Regex.Escape(baseName) + @"\.part(\d+)\.rar$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            : new Regex("^" + Regex.Escape(baseName) + @"\.(?:rar|r(\d{2,}))$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        var numbered = new SortedDictionary<int, string>();
        foreach (string file in Directory.EnumerateFiles(folder))
        {
            Match match = candidate.Match(Path.GetFileName(file));
            if (!match.Success || !int.TryParse(match.Groups[1].Success ? match.Groups[1].Value : "0", out int number))
            {
                continue;
            }

            // In the second naming, name.rar is part 1 and name.r00 is part 2.
            int part = partStyle ? number : match.Groups[1].Success ? number + 2 : 1;
            if (part == 0)
            {
                continue;
            }

            if (numbered.TryGetValue(part, out string? other))
            {
                // Names that differ only in case are different files on Linux. The file that was chosen is the one meant.
                if (Path.GetFileName(other) == name)
                {
                    continue;
                }

                if (Path.GetFileName(file) == name)
                {
                    numbered[part] = file;
                    continue;
                }

                throw new ArchiveException($"'{name}' is a split archive, and part {part} is named more than once.");
            }

            numbered[part] = file;
        }

        // The given file is among them, so there is at least one part.
        int last = numbered.Keys.Max();
        for (int part = 1; part <= last; part++)
        {
            if (!numbered.ContainsKey(part))
            {
                throw new ArchiveException($"'{name}' is a split archive, and part {part} is missing.");
            }
        }

        if (numbered.Count == 1 && IsFirstOfSplit(path))
        {
            throw new ArchiveException($"'{name}' is a split archive, and part 2 is missing. Its parts are found by name in the same folder, as {baseName}.part2.rar, or {baseName}.r00, {baseName}.r01 ….");
        }

        return numbered.Values.ToArray();
    }

    /// <summary>Whether the archive's own header says that it has more volumes. Only the header is read.</summary>
    private static bool IsFirstOfSplit(string path)
    {
        using var probe = new ArchiveFile(path, CancellationToken.None);
        try
        {
            using IRarArchive archive = RarArchive.OpenArchive(new Stream[] { probe }, new ReaderOptions { LeaveStreamOpen = true });
            return archive.Volumes.Any(volume => volume is RarVolume { IsMultiVolume: true });
        }
        catch (Exception ex) when (ex is not (ArchiveException or OperationCanceledException))
        {
            throw ArchiveErrors.Translate(ex, Path.GetFileName(path), CancellationToken.None);
        }
    }
}
