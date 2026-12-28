using System.Text.Json;

namespace Shared.Core;

/// <summary>
/// The list of recently opened configuration files, most recent first, kept in the user's profile
/// (see <see cref="DefaultStorePathFor"/>), and the set of pinned paths, which are files of the list or folders. Has no user interface.
/// </summary>
/// <remarks>
/// <para>
/// <b>Pins.</b> A pinned file is never dropped by <see cref="MaxEntries"/>: the limit counts only the unpinned files. The Recent files tree keeps
/// pinned folders even when no recent file is under them. A pinned path that is not in <see cref="Files"/> is taken as a folder by the tree, so a
/// pin is made for a file of the list or for a folder. <see cref="Remove"/> also unpins the path.
/// </para>
/// <para>
/// <b>Other instances.</b> <see cref="TrySave"/> reads the store again and applies to it only what this instance changed, so that what
/// another instance saved in the meantime is kept.
/// </para>
/// </remarks>
public sealed class RecentFiles
{
    /// <summary>
    /// The maximum number of unpinned entries kept. Termex groups its recent files by folder and repository, which needs a long list to be useful;
    /// the other applications keep the same bound.
    /// </summary>
    public const int MaxEntries = 100;

    private readonly List<string> _files;
    private readonly HashSet<string> _pinned;

    // The changes made since the list was loaded or last saved, in order. A save applies them to what the store then holds.
    private readonly List<Action<RecentFiles>> _changes = [];

    private RecentFiles(string storePath, List<string> files, HashSet<string> pinned)
    {
        StorePath = storePath;
        _files = files;
        _pinned = pinned;
    }

    /// <summary>
    /// The store location for an application: <c>&lt;LocalApplicationData&gt;/&lt;appName&gt;/recent.json</c>. Null when the local
    /// application data folder is empty or unknown. (Windows: <c>%LOCALAPPDATA%\&lt;appName&gt;\recent.json</c>; Linux:
    /// <c>$XDG_DATA_HOME</c> or <c>~/.local/share/&lt;appName&gt;/recent.json</c>.)
    /// </summary>
    /// <param name="appName">The application's folder name in the local application data folder. Not empty.</param>
    public static string? DefaultStorePathFor(string appName)
    {
        ArgumentException.ThrowIfNullOrEmpty(appName);

        string folder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
        return string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, appName, "recent.json");
    }

    /// <summary>The store file this list is read from and saved to.</summary>
    public string StorePath { get; }

    /// <summary>The recently opened files, most recent first.</summary>
    public IReadOnlyList<string> Files => _files.AsReadOnly();

    /// <summary>
    /// The pinned paths: files of the list and folders, compared as <see cref="PathComparison"/> compares paths. Pinning and unpinning
    /// change this set directly. It is not in any order.
    /// </summary>
    public IReadOnlySet<string> Pinned => _pinned;

    /// <summary>
    /// Reads the store. Never throws for a missing, unreadable or malformed file, or a JSON null: those yield an empty list.
    /// Entries that are null, blank or not fully qualified are dropped; duplicates (compared as <see cref="PathComparison"/> compares
    /// paths) keep the first occurrence. The pinned paths are read first, so every pinned file is kept, and the unpinned files are truncated
    /// to <see cref="MaxEntries"/>. A store without a pinned list has no pins.
    /// </summary>
    /// <param name="storePath">The store file. It need not exist.</param>
    public static RecentFiles Load(string storePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(storePath);

        string fullPath = Path.GetFullPath(storePath);
        var files = new List<string>();
        var pinned = new HashSet<string>(PathComparison.Comparer);
        RecentFilesData? data = ReadData(fullPath);

        if (data?.Pinned is not null)
        {
            foreach (string? entry in data.Pinned)
            {
                if (FullPathOf(entry) is { } normalized)
                {
                    pinned.Add(Path.TrimEndingDirectorySeparator(normalized));
                }
            }
        }

        if (data?.Files is not null)
        {
            var seen = new HashSet<string>(PathComparison.Comparer);
            int unpinned = 0;
            foreach (string? entry in data.Files)
            {
                if (FullPathOf(entry) is not { } normalized || !seen.Add(normalized))
                {
                    continue;
                }

                // A pinned file is kept whatever its place in the store, and only the unpinned ones count toward MaxEntries.
                if (!pinned.Contains(normalized))
                {
                    if (unpinned == MaxEntries)
                    {
                        continue;
                    }

                    unpinned++;
                }

                files.Add(normalized);
            }
        }

        return new RecentFiles(fullPath, files, pinned);
    }

    /// <summary>
    /// Moves or inserts <paramref name="path"/> (as its full path) at the front. An existing equal entry is removed first, and the
    /// oldest unpinned entries are dropped beyond <see cref="MaxEntries"/>. Does not save.
    /// </summary>
    public void Add(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        string fullPath = Path.GetFullPath(path);
        StringComparer comparer = PathComparison.Comparer;
        _changes.Add(list => list.Add(fullPath));
        _files.RemoveAll(entry => comparer.Equals(entry, fullPath));
        _files.Insert(0, fullPath);
        TrimToLimit();
    }

    /// <summary>
    /// Removes the entry equal to the full path of <paramref name="path"/>, and unpins that path.
    /// Returns whether an entry was removed from the list. Does not save.
    /// </summary>
    public bool Remove(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        string fullPath = Path.GetFullPath(path);
        StringComparer comparer = PathComparison.Comparer;
        _changes.Add(list => list.Remove(fullPath));
        _pinned.Remove(PinKey(path));
        return _files.RemoveAll(entry => comparer.Equals(entry, fullPath)) > 0;
    }

    /// <summary>
    /// Removes the entries and the pins equal to <paramref name="path"/> or below it, as a folder that was removed takes what is in it. Returns whether
    /// anything was removed. Does not save.
    /// </summary>
    public bool RemoveUnder(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        string folder = PinKey(path);
        _changes.Add(list => list.RemoveUnder(folder));
        int removedFiles = _files.RemoveAll(entry => IsUnder(entry, folder));
        int removedPins = _pinned.RemoveWhere(pin => IsUnder(pin, folder));
        return removedFiles + removedPins > 0;
    }

    /// <summary>
    /// Moves the entries and the pins equal to <paramref name="oldPath"/> or below it to <paramref name="newPath"/>, which is what a rename or a move does
    /// to them. Each moved entry and pin keeps its place. An entry that was already at a new path gives way to the moved one, and a pin is kept when either
    /// of them had one. Returns whether anything was moved. Does not save.
    /// </summary>
    public bool Replace(string oldPath, string newPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(oldPath);
        ArgumentException.ThrowIfNullOrEmpty(newPath);

        string from = PinKey(oldPath);
        string to = PinKey(newPath);
        _changes.Add(list => list.Replace(from, to));
        if (!_files.Any(entry => IsUnder(entry, from)) && !_pinned.Any(pin => IsUnder(pin, from)))
        {
            return false;
        }

        var moved = _files.Where(entry => IsUnder(entry, from)).Select(entry => MovedPath(entry, from, to)).ToHashSet(PathComparison.Comparer);
        var files = new List<string>(_files.Count);
        var seen = new HashSet<string>(PathComparison.Comparer);
        foreach (string entry in _files)
        {
            bool isMoved = IsUnder(entry, from);
            string target = isMoved ? MovedPath(entry, from, to) : entry;

            // An entry that is not moved gives way to the one that is moved to its path.
            if (!isMoved && moved.Contains(entry))
            {
                continue;
            }

            if (seen.Add(target))
            {
                files.Add(target);
            }
        }

        List<string> pins = _pinned.Select(pin => IsUnder(pin, from) ? MovedPath(pin, from, to) : pin).ToList();
        _files.Clear();
        _files.AddRange(files);
        _pinned.Clear();
        _pinned.UnionWith(pins);
        return true;
    }

    /// <summary>
    /// Pins <paramref name="path"/>, a file of the list or a folder. Returns whether it was not pinned before. Does not save.
    /// </summary>
    public bool Pin(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        string key = PinKey(path);
        _changes.Add(list => list.Pin(key));
        return _pinned.Add(key);
    }

    /// <summary>
    /// Unpins <paramref name="path"/>. Returns whether it was pinned. Does not save.
    /// </summary>
    public bool Unpin(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        string key = PinKey(path);
        _changes.Add(list => list.Unpin(key));
        return _pinned.Remove(key);
    }

    /// <summary>Whether <paramref name="path"/> is pinned.</summary>
    public bool IsPinned(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        return _pinned.Contains(PinKey(path));
    }

    /// <summary>
    /// Reads the store again, applies the changes made since the last load or save to it, and saves the result, which this instance then
    /// holds. A store that is missing or cannot be read is written from this instance's list. The list is saved as indented UTF-8 JSON (no BOM, trailing newline), replacing the store atomically.
    /// Creates the parent directory if needed. An existing store keeps its Unix permissions, and a store path that is a symbolic
    /// link keeps the link and updates its target. A dangling link is not saved.
    /// </summary>
    /// <returns>True when saved; false instead of throwing on an I/O or access failure (including a dangling link).</returns>
    public bool TrySave()
    {
        try
        {
            RecentFiles merged = this;
            if (ReadData(StorePath) is not null)
            {
                merged = Load(StorePath);
                foreach (Action<RecentFiles> change in _changes)
                {
                    change(merged);
                }
            }

            var data = new RecentFilesData { Files = new List<string?>(merged._files), Pinned = new List<string?>(merged._pinned) };
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(data, RecentFilesJsonContext.Default.RecentFilesData);
            AtomicFile.Write(StorePath, json);
            if (!ReferenceEquals(merged, this))
            {
                _files.Clear();
                _files.AddRange(merged._files);
                _pinned.Clear();
                _pinned.UnionWith(merged._pinned);
            }

            _changes.Clear();
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Drops the oldest unpinned files beyond MaxEntries. Pinned files are never dropped, and they do not count toward the limit.
    private void TrimToLimit()
    {
        var kept = new List<string>(_files.Count);
        int unpinned = 0;
        foreach (string entry in _files)
        {
            if (_pinned.Contains(entry))
            {
                kept.Add(entry);
            }
            else if (unpinned < MaxEntries)
            {
                unpinned++;
                kept.Add(entry);
            }
        }

        _files.Clear();
        _files.AddRange(kept);
    }

    // The key a pinned path is stored under: its full path, without a trailing separator, so that a folder pinned with or without one is the same.
    private static string PinKey(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    // Whether a path is the folder or a path below it. The folder is a key of PinKey, so it has no trailing separator, unless it is a root.
    private static bool IsUnder(string path, string folder)
    {
        if (PathComparison.Comparer.Equals(path, folder))
        {
            return true;
        }

        string prefix = Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
        return path.Length > prefix.Length && PathComparison.Comparer.Equals(path[..prefix.Length], prefix);
    }

    // The path a path below the folder from has below the folder to, which is the same as the rest of the path.
    private static string MovedPath(string path, string from, string to) => to + path[from.Length..];

    // The full path of a store entry, or null for an entry that is null, blank, not fully qualified or malformed.
    private static string? FullPathOf(string? entry)
    {
        if (string.IsNullOrWhiteSpace(entry) || !Path.IsPathFullyQualified(entry))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(entry);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // A malformed entry should not prevent other entries from loading.
            return null;
        }
    }

    // Returns null for a missing or unreadable file, malformed JSON, or a JSON null document.
    private static RecentFilesData? ReadData(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }))
            {
                bytes = bytes[3..];
            }
            return JsonSerializer.Deserialize(bytes, RecentFilesJsonContext.Default.RecentFilesData);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

// The on-disk shape: { "files": [ ... ], "pinned": [ ... ] }. Entries are nullable so that a null entry in the file can be read and dropped.
// A store written before pins existed has no "pinned" list, and loads with no pins.
internal sealed class RecentFilesData
{
    public List<string?>? Files { get; set; }

    public List<string?>? Pinned { get; set; }
}
