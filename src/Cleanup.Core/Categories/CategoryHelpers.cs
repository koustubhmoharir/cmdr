using System.Globalization;
using System.Text.RegularExpressions;

namespace Cleanup.Core.Categories;

/// <summary>Shared helpers of the categories: listing folders without following links, names and process ids.</summary>
internal static class CategoryHelpers
{
    /// <summary>The entries directly in a folder, of any kind. A folder that is missing or cannot be listed has none.</summary>
    public static IEnumerable<string> Entries(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        try
        {
            return Directory.EnumerateFileSystemEntries(folder).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The entries directly in a folder whose name matches, of any kind.</summary>
    public static IEnumerable<string> Named(string folder, Regex name) =>
        Entries(folder).Where(entry => name.IsMatch(Path.GetFileName(entry)));

    /// <summary>The folders directly in a folder. A link is not a folder here.</summary>
    public static IEnumerable<string> Folders(string folder) => Entries(folder).Where(IsFolder);

    /// <summary>Whether the path is a folder, not a link to one.</summary>
    public static bool IsFolder(string path) => Directory.Exists(path) &&
        (new DirectoryInfo(path).Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) == 0;

    /// <summary>Whether the path is a file, not a link to one.</summary>
    public static bool IsFile(string path) => File.Exists(path) && new FileInfo(path).LinkTarget is null;

    /// <summary>Installer and log markers must be ordinary local files or directories, never placeholders or links.</summary>
    internal static bool PlainFile(string path) => HasAttributes(path, 0);

    internal static bool PlainDirectory(string path) => HasAttributes(path, FileAttributes.Directory);

    private static bool HasAttributes(string path, FileAttributes required)
    {
        try
        {
            FileAttributes attributes = File.GetAttributes(path);
            return (attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Directory)) == required;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Every file below a folder, at any depth, without entering a link to a folder.</summary>
    public static IEnumerable<string> FilesBelow(string folder)
    {
        var result = new List<string>();
        var pending = new Stack<string>();
        pending.Push(folder);
        while (pending.Count > 0)
        {
            foreach (string entry in Entries(pending.Pop()))
            {
                // A link, a socket or a file: the guard decides about each one, so none is skipped here.
                if (IsFolder(entry))
                {
                    pending.Push(entry);
                }
                else
                {
                    result.Add(entry);
                }
            }
        }

        return result;
    }

    /// <summary>The process id in a name of the form <c>prefix&lt;digits&gt;</c>, or null when the name has another form or the number is too large.</summary>
    public static int? ProcessIdOf(Regex pattern, string name)
    {
        Match match = pattern.Match(name);
        if (!match.Success)
        {
            return null;
        }

        return int.TryParse(match.Groups["pid"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int pid) ? pid : null;
    }

    /// <summary>The name of a path, the last part only.</summary>
    public static string NameOf(string path) => Path.GetFileName(path);

    /// <summary>The name of the folder that holds the path.</summary>
    public static string ParentNameOf(string path) => Path.GetFileName(Path.GetDirectoryName(path) ?? string.Empty);
}
