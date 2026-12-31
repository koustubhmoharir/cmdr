using Shared.Core;
using Terminal.Gui.Views;

namespace Shared.Tui.Files;

/// <summary>A name in a folder, and whether it is a folder.</summary>
public readonly record struct FolderName(string Name, bool IsFolder);

/// <summary>A pinned path, in full, and whether it is a folder.</summary>
public readonly record struct PinnedPath(string FullPath, bool IsFolder);

/// <summary>
/// The names of the folder that the path completion last asked about. A folder is read on the thread pool, and the UI thread waits for it at
/// most <see cref="MaxWait"/>. A read that is slower gives no names this time; its result is kept for the next request. Used on the UI thread only.
/// </summary>
public sealed class FolderNameCache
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
/// Completes the last name of the typed path from the folder it is in. The suggestions are the entries whose names match the typed part
/// as the find does (see <see cref="FuzzyMatch"/>), in either case unless a capital is typed, folders with a trailing separator.
/// The names that start with the typed part are first, those in the same case before the others and the shortest first, so that Tab completes what
/// was typed. The other matches follow, the best first. The dropdown can also list children after a separator.
/// <para>
/// With a source of pins, a text with no directory or volume separator suggests the pinned paths in full, and no folder is read: those whose last
/// segment matches, in the same order, or all of them by their last segment when the text is empty. Each replaces the whole text.
/// </para>
/// </summary>
internal sealed class PathCompletion(
    Func<string> folder,
    FolderNameCache folderNames,
    bool foldersOnly = false,
    Func<IEnumerable<PinnedPath>>? pins = null) : ISuggestionGenerator
{
    private static readonly char[] Separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];

    internal Task? Pending { get; private set; }

    /// <inheritdoc/>
    public IEnumerable<Suggestion> GenerateSuggestions(AutocompleteContext context)
    {
        Pending = null;
        string typed = string.Concat(context.CurrentLine.Take(context.CursorPosition).Select(cell => cell.Grapheme));
        if (pins is not null && typed.IndexOfAny(Separators) < 0 && !typed.Contains(Path.VolumeSeparatorChar))
        {
            return PinSuggestions(typed, pins());
        }

        int separator = typed.LastIndexOfAny(Separators);
        string directoryPart = typed[..(separator + 1)];
        string namePart = typed[(separator + 1)..];
        if (typed.Length == 0) return [];

        string? parent = directoryPart.Length == 0 ? folder() : TypedPath.Resolve(directoryPart, folder());
        if (parent is null) return [];
        IReadOnlyList<FolderName>? names = folderNames.Names(parent, out var pending);
        Pending = pending;
        if (names is null) return [];

        FuzzyQuery query = FuzzyQuery.ForName(namePart);
        return names
            .Where(name => !foldersOnly || name.IsFolder)

            // A name typed in full, for a file, has nothing left to add.
            .Where(name => name.IsFolder || !string.Equals(name.Name, namePart, StringComparison.Ordinal))
            .Select(name => (Name: name, Rank: Rank(name.Name, namePart, query)))
            .Where(match => match.Rank is not null)
            .OrderBy(match => match.Rank!.Value.Tier)
            .ThenByDescending(match => match.Rank!.Value.Score)
            .ThenBy(match => match.Name.Name.Length)
            .ThenBy(match => match.Name.Name, StringComparer.Ordinal)
            .Select(match => match.Name)
            .Select(name => new Suggestion(namePart.Length, name.IsFolder ? name.Name + Path.DirectorySeparatorChar : name.Name))
            .ToArray();
    }

    /// <inheritdoc/>
    public bool IsWordChar(string text) => text.Length > 0 && text.IndexOfAny(Separators) < 0;

    private Suggestion[] PinSuggestions(string typed, IEnumerable<PinnedPath> pinned)
    {
        var named = pinned
            .Where(pin => !foldersOnly || pin.IsFolder)
            .Select(pin => (Pin: pin, Name: Path.GetFileName(Path.TrimEndingDirectorySeparator(pin.FullPath))));
        if (typed.Length == 0)
        {
            return named
                .OrderBy(match => match.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(match => match.Pin.FullPath, StringComparer.Ordinal)
                .Select(match => Replacing(typed, match.Pin))
                .ToArray();
        }

        FuzzyQuery query = FuzzyQuery.ForName(typed);
        return named
            .Select(match => (match.Pin, match.Name, Rank: Rank(match.Name, typed, query)))
            .Where(match => match.Rank is not null)
            .OrderBy(match => match.Rank!.Value.Tier)
            .ThenByDescending(match => match.Rank!.Value.Score)
            .ThenBy(match => match.Name.Length)
            .ThenBy(match => match.Name, StringComparer.Ordinal)
            .ThenBy(match => match.Pin.FullPath, StringComparer.Ordinal)
            .Select(match => Replacing(typed, match.Pin))
            .ToArray();
    }

    // The pin in place of all the typed text. A folder ends with a separator, which a root already has.
    private static Suggestion Replacing(string typed, PinnedPath pin) =>
        new(typed.Length, pin.IsFolder && !Path.EndsInDirectorySeparator(pin.FullPath) ? pin.FullPath + Path.DirectorySeparatorChar : pin.FullPath);

    // The place of a name among the suggestions, or null when it does not match: 0 starts with the typed part, 1 starts with it in another case, and 2
    // matches elsewhere, with its score. A typed capital matches only capitals, so tier 1 is of a text without one.
    // The names of tiers 0 and 1 have one score, so that they are in the order of their length.
    private static (int Tier, int Score)? Rank(string name, string typed, FuzzyQuery query)
    {
        if (name.StartsWith(typed, StringComparison.Ordinal)) return (0, 0);
        if (!typed.Any(char.IsUpper) && name.StartsWith(typed, StringComparison.OrdinalIgnoreCase)) return (1, 0);

        // These parts have a meaning of their own in a path, so they do not find the names that have a dot or a tilde somewhere.
        if (typed is "." or ".." or "~") return null;
        return FuzzyMatch.TryMatch(query, name, nameStart: 0, out FuzzyResult? result) ? (2, result.Score) : null;
    }
}
