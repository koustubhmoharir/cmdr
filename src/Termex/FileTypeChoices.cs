using Shared.Core;
using Shared.Tui.Files;

namespace Termex;

/// <summary>
/// The file types a list of the browser can be filtered to, and the rules of the File types menu: the groups of <see cref="FileCategories"/>, and
/// lists of extensions. A filter's name is what the status shows and what the session keeps, so <see cref="Restore"/> makes the filter from it. No
/// user interface is involved.
/// </summary>
internal static class FileTypeChoices
{
    // Between the extensions in a filter's name. No extension holds a comma or a space (see Parse), so a name is split on it again.
    private const string NameSeparator = ", ";

    // Between the extensions of a typed list.
    private static readonly char[] TypedSeparators = [' ', '\t', ',', ';'];

    // What no extension can hold: a second dot, which would be in the name before the extension, and what Windows does not allow in a file name.
    private static readonly char[] NotInExtensions = ['.', '/', '\\', '*', '?', ':', '"', '<', '>', '|'];

    /// <summary>The categories that are groups of the menu, in its order: every one but <see cref="FileCategory.Other"/>.</summary>
    internal static IReadOnlyList<FileCategory> Groups { get; } = [.. Enum.GetValues<FileCategory>().Where(category => category != FileCategory.Other)];

    // The rows of the menu besides the extensions: All files, the groups, Other…, and the two lines between the three parts.
    private static int FixedRows => 1 + Groups.Count + 1 + 2;

    /// <summary>The name of a category's group.</summary>
    /// <param name="category">A category of <see cref="Groups"/>.</param>
    internal static string NameOf(FileCategory category) => category switch
    {
        FileCategory.Script => "Scripts and programs",
        FileCategory.Code => "Source code",
        FileCategory.Project => "Projects",
        FileCategory.Text => "Text",
        FileCategory.Document => "Office and PDF",
        FileCategory.Data => "Data and configuration",
        FileCategory.Media => "Images, audio and video",
        FileCategory.Archive => "Archives",
        FileCategory.Generated => "Logs and build output",
        _ => throw new ArgumentOutOfRangeException(nameof(category)),
    };

    /// <summary>The filter of a category's group.</summary>
    /// <param name="category">A category of <see cref="Groups"/>.</param>
    internal static FileTypeFilter Group(FileCategory category) =>
        new(NameOf(category), entry => entry.IsFolder || FileCategories.Of(FileCategories.ExtensionOf(entry.Name)) == category);

    /// <summary>The filter of a list of extensions.</summary>
    /// <param name="extensions">The extensions with their dots, as <see cref="Parse"/> gives them. Not empty.</param>
    internal static FileTypeFilter Of(IReadOnlyList<string> extensions)
    {
        var shown = extensions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new(string.Join(NameSeparator, extensions), entry => entry.IsFolder || shown.Contains(FileCategories.ExtensionOf(entry.Name)));
    }

    /// <summary>The extensions of a filter by extension, or none for a group and for no filter.</summary>
    /// <param name="filter">The filter.</param>
    internal static IReadOnlyList<string> ExtensionsOf(FileTypeFilter? filter) =>
        filter?.Name.StartsWith('.') == true ? filter.Name.Split(NameSeparator) : [];

    /// <summary>
    /// The extensions of a typed list, lower case with their dots, each once. They are separated by spaces, commas or semicolons, and each may be
    /// written with or without "*" and ".". Empty for a blank text, and null when a part of the text is not an extension.
    /// </summary>
    /// <param name="text">The text.</param>
    internal static IReadOnlyList<string>? Parse(string text)
    {
        var extensions = new List<string>();
        foreach (string part in text.Split(TypedSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            string bare = part.StartsWith('*') ? part[1..] : part;
            if (bare.StartsWith('.')) bare = bare[1..];
            if (bare.Length == 0 || bare.IndexOfAny(NotInExtensions) >= 0 || bare.Any(char.IsControl)) return null;
            string extension = "." + bare.ToLowerInvariant();
            if (!extensions.Contains(extension)) extensions.Add(extension);
        }

        return extensions;
    }

    /// <summary>The filter of a name that the session kept, or null, which shows every file, for no name and for one that names no filter.</summary>
    /// <param name="name">The name.</param>
    internal static FileTypeFilter? Restore(string? name)
    {
        if (name is null) return null;
        if (name.StartsWith('.')) return Parse(name) is { Count: > 0 } extensions ? Of(extensions) : null;
        return Groups.Where(category => NameOf(category) == name).Select(Group).FirstOrDefault();
    }

    /// <summary>The number of files of each extension, lower case, the most common first and then by name. Folders and names without one are left out.</summary>
    /// <param name="entries">The entries of a folder.</param>
    internal static IReadOnlyList<(string Extension, int Count)> CountExtensions(IEnumerable<FolderEntry> entries) =>
    [
        .. entries.Where(entry => !entry.IsFolder)
            .Select(entry => FileCategories.ExtensionOf(entry.Name).ToLowerInvariant())
            .Where(extension => extension.Length > 0)
            .GroupBy(extension => extension, StringComparer.Ordinal)
            .Select(group => (Extension: group.Key, Count: group.Count()))
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.Extension, StringComparer.Ordinal),
    ];

    /// <summary>
    /// The number of extension rows with which the whole menu fits, when it opens in a space of <paramref name="rows"/> rows: less the dialog's
    /// border and filter field, and the menu's other rows.
    /// </summary>
    /// <param name="rows">The rows of the screen below the menu's anchor.</param>
    internal static int ExtensionRoom(int rows) => Math.Max(0, rows - 3 - FixedRows);

    /// <summary>
    /// The extension rows of the menu, each a list of extensions: the most common ones, one a row, as many as <paramref name="room"/>. A current filter
    /// by extension that none of them is comes first, in one row, also when there is no room for any.
    /// </summary>
    /// <param name="counted">The extensions of the folder, as <see cref="CountExtensions"/> orders them.</param>
    /// <param name="current">The extensions of the current filter, or none.</param>
    /// <param name="room">The number of rows that fit.</param>
    internal static IReadOnlyList<IReadOnlyList<string>> ExtensionRows(
        IReadOnlyList<(string Extension, int Count)> counted, IReadOnlyList<string> current, int room)
    {
        IReadOnlyList<IReadOnlyList<string>> Common(int take) => [.. counted.Take(Math.Max(0, take)).Select(item => new[] { item.Extension })];

        IReadOnlyList<IReadOnlyList<string>> rows = Common(room);
        if (current.Count == 0 || (current.Count == 1 && rows.Any(row => row[0] == current[0]))) return rows;
        return [current, .. Common(room - 1)];
    }
}
