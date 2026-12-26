using Shared.Core;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>A name in a folder, and whether it is a folder.</summary>
internal readonly record struct FolderName(string Name, bool IsFolder);

/// <summary>
/// The names of the folder that the path completion last asked about. A folder is read on the thread pool, and the UI thread waits for it at
/// most <see cref="MaxWait"/>. A read that is slower gives no names this time; its result is kept for the next request. Used on the UI thread only.
/// </summary>
internal sealed class FolderNameCache
{
    /// <summary>The longest the UI thread waits for a folder to be read.</summary>
    internal static readonly TimeSpan MaxWait = TimeSpan.FromMilliseconds(50);

    // A cached listing is used for this long, so that a file made since is suggested soon.
    private static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(2);

    private string? _folder;
    private IReadOnlyList<FolderName> _names = [];
    private DateTime _readAt;
    private string? _pendingFolder;
    private Task<IReadOnlyList<FolderName>>? _pending;
    private readonly Func<string, IReadOnlyList<FolderName>> _read;

    /// <summary>Creates the cache, which reads the folders of the disk.</summary>
    public FolderNameCache() : this(Read) { }

    /// <summary>The constructor the tests use to make a folder read slowly.</summary>
    /// <param name="read">Reads the names in a folder. It runs on the thread pool.</param>
    internal FolderNameCache(Func<string, IReadOnlyList<FolderName>> read) => _read = read;

    /// <summary>The names in a folder, or null when they are not read within <see cref="MaxWait"/> and none were read before.</summary>
    public IReadOnlyList<FolderName>? Names(string folder) => Names(folder, out _);

    internal IReadOnlyList<FolderName>? Names(string folder, out Task? pending)
    {
        pending = null;
        bool cached = _folder is not null && PathComparison.Comparer.Equals(_folder, folder);
        if (cached && DateTime.UtcNow - _readAt < MaxAge) return _names;

        if (_pending is null || !PathComparison.Comparer.Equals(_pendingFolder, folder))
        {
            _pendingFolder = folder;
            _pending = Task.Run(() => _read(folder));
        }

        if (!_pending.Wait(MaxWait))
        {
            pending = _pending;
            return cached ? _names : null;
        }
        _folder = folder;
        _names = _pending.Result;
        _readAt = DateTime.UtcNow;
        _pending = null;
        return _names;
    }

    private static IReadOnlyList<FolderName> Read(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFileSystemInfos()
                .Select(info => new FolderName(info.Name, info is DirectoryInfo))
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return [];
        }
    }
}

/// <summary>
/// Completes the last name of the typed path from the folder it is in. The suggestions are the entries whose names start with the typed part,
/// folders with a trailing separator, the shortest first. The dropdown can also list children after a separator.
/// </summary>
internal sealed class PathCompletion(Func<string> folder, FolderNameCache folderNames, bool foldersOnly = false) : ISuggestionGenerator
{
    private static readonly char[] Separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];

    internal Task? Pending { get; private set; }

    /// <inheritdoc/>
    public IEnumerable<Suggestion> GenerateSuggestions(AutocompleteContext context)
    {
        Pending = null;
        string typed = string.Concat(context.CurrentLine.Take(context.CursorPosition).Select(cell => cell.Grapheme));
        int separator = typed.LastIndexOfAny(Separators);
        string directoryPart = typed[..(separator + 1)];
        string namePart = typed[(separator + 1)..];
        if (typed.Length == 0) return [];

        string? parent = directoryPart.Length == 0 ? folder() : BrowserView.ResolvePath(directoryPart, folder());
        if (parent is null) return [];
        IReadOnlyList<FolderName>? names = folderNames.Names(parent, out var pending);
        Pending = pending;
        if (names is null) return [];

        return names
            .Where(name => (!foldersOnly || name.IsFolder) && StartsWith(name.Name, namePart))

            // A name typed in full, for a file, has nothing left to add.
            .Where(name => name.IsFolder || name.Name.Length > namePart.Length)
            .OrderBy(name => name.Name.Length)
            .ThenBy(name => name.Name, StringComparer.Ordinal)
            .Select(name => new Suggestion(namePart.Length, name.IsFolder ? name.Name + Path.DirectorySeparatorChar : name.Name))
            .ToArray();
    }

    /// <inheritdoc/>
    public bool IsWordChar(string text) => text.Length > 0 && text.IndexOfAny(Separators) < 0;

    private static bool StartsWith(string name, string prefix) =>
        name.Length >= prefix.Length && PathComparison.Comparer.Equals(name[..prefix.Length], prefix);
}
