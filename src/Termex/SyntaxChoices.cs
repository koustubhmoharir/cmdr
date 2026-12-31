using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Editor.Highlighting;

namespace Termex;

/// <summary>
/// The languages the user chose for files in place of the detected ones, one set for each application. A file in a git repository with an
/// extension has its choice kept for that repository and extension, in the store; every other file has it for its path only, until termex
/// closes. A preview and an editor of the same file follow the same choice (see <see cref="Changed"/>). Used on the UI thread only.
/// </summary>
/// <remarks>Without a store (see <see cref="UseStore"/>) every choice is for one path, in memory.</remarks>
internal sealed class SyntaxChoices
{
    /// <summary>The name of the command that chooses a language, in menus and palettes.</summary>
    internal const string CommandName = "Syntax language…";

    private static readonly byte[] Utf8ByteOrderMark = [0xEF, 0xBB, 0xBF];
    private static readonly ConditionalWeakTable<IApplication, SyntaxChoices> Sessions = new();

    // The choices of the single paths.
    private readonly Dictionary<string, string> _files = new(PathComparison.Comparer);

    // The repository choices that could not be saved, with null for a removed one. They go over what the store says.
    private readonly Dictionary<(string Repository, string Extension), string?> _unsaved = [];

    // The repository choices as last read from the store, with the unsaved ones.
    private Dictionary<string, Dictionary<string, string>> _repositories = new(PathComparison.Comparer);

    private string? _storePath;

    /// <summary>The choices of an application.</summary>
    internal static SyntaxChoices For(IApplication app) => Sessions.GetOrCreateValue(app);

    /// <summary>The store of termex: <c>languages.json</c> beside its recent files, or null when that location is unknown.</summary>
    internal static string? DefaultStorePath() =>
        RecentFiles.DefaultStorePathFor("termex") is { } recent ? Path.Combine(Path.GetDirectoryName(recent)!, "languages.json") : null;

    /// <summary>The check for a repository's root folder. A test replaces it, so that nothing above its folders counts.</summary>
    internal Func<string, bool> HasGit { get; set; } = RepoRoot.HasGitEntry;

    /// <summary>Raised when a choice was made, removed or restored.</summary>
    internal event Action? Changed;

    /// <summary>Keeps the repository choices in a store, and reads it. A missing or malformed store has no choices.</summary>
    /// <param name="path">The store file, or null for none.</param>
    internal void UseStore(string? path)
    {
        _storePath = path is null ? null : Path.GetFullPath(path);
        if (TryRead(out var repositories)) Take(repositories);
    }

    /// <summary>The id of the language chosen for a file, or null when its language is detected.</summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="onDisk">Whether the path is a file of the disk, and not an entry of an archive.</param>
    internal string? ChoiceFor(string path, bool onDisk)
    {
        string extension = Extension(path);

        // The folders are searched only when some repository has a choice for the extension.
        if (onDisk && extension.Length > 0 && _repositories.Values.Any(rules => rules.ContainsKey(extension))
            && Repository(path) is { } repository && _repositories.TryGetValue(repository, out var found)
            && found.TryGetValue(extension, out string? id) && SyntaxHighlighting.Find(id) is { } language)
        {
            return language.Id;
        }

        return PathChoice(path);
    }

    /// <summary>The id chosen for this path alone, which lasts until termex closes, or null.</summary>
    /// <param name="path">The full path of the file.</param>
    internal string? PathChoice(string path) => _files.GetValueOrDefault(path);

    /// <summary>Takes back the choice of a path that a workspace kept, unless the path has one already. An unknown id is ignored.</summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="id">The id of the language.</param>
    internal void Restore(string path, string id)
    {
        if (SyntaxHighlighting.Find(id) is { } language && _files.TryAdd(path, language.Id)) Changed?.Invoke();
    }

    /// <summary>The definition a text of a file is coloured with, for a choice as <see cref="ChoiceFor"/> gives it.</summary>
    internal static IHighlightingDefinition? Definition(string path, string text, string? choice) =>
        choice is null ? SyntaxHighlighting.ForFile(path, text) : SyntaxHighlighting.ForLanguage(choice, text);

    /// <summary>
    /// The rows of the list of languages of a file: Automatic with the detected language, then the languages, with a dot at the current one.
    /// Choosing a row makes the choice and reports what it applies to.
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="onDisk">Whether the path is a file of the disk.</param>
    /// <param name="text">The text shown, which the detection and the limits are applied to.</param>
    /// <param name="report">Receives the message of a choice, and whether it is an error.</param>
    internal IReadOnlyList<PaletteCommand> Commands(string path, bool onDisk, string text, Action<string, bool> report)
    {
        string? current = ChoiceFor(path, onDisk);
        SyntaxLanguage detected = SyntaxHighlighting.Detect(path, text);
        string automatic = detected.Id == SyntaxHighlighting.PlainTextId ? "plain text" : detected.Name;

        PaletteCommand Row(string name, string? id) =>
            FileListMenus.Choice(name, string.Empty, current == id, () => Apply(path, onDisk, text, id, detected, report));

        return [Row($"Automatic ({automatic})", null), .. SyntaxHighlighting.Languages.Select(language => Row(language.Name, language.Id))];
    }

    private void Apply(string path, bool onDisk, string text, string? id, SyntaxLanguage detected, Action<string, bool> report)
    {
        (string? repository, bool saved) = Choose(path, onDisk, id);
        string subject = repository is null ? Path.GetFileName(path) : $"{Extension(path)} files in {FolderName(repository)}";
        string name = id is null ? "automatic" : SyntaxHighlighting.Find(id)!.Name;
        string message = $"Language of {subject}: {name}.";
        if ((id ?? detected.Id) != SyntaxHighlighting.PlainTextId && !SyntaxHighlighting.IsWithinLimits(text))
        {
            message += " The text is too large, or has too long a line, to be coloured.";
        }

        if (!saved) message += " It could not be saved and lasts until termex closes.";
        report(message, !saved);
    }

    /// <summary>Makes a choice for a file, or removes it with a null id.</summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="onDisk">Whether the path is a file of the disk.</param>
    /// <param name="id">The id of the language, or null for the detected one.</param>
    /// <returns>The repository the choice applies to, or null when it is for the path alone; and false when it could not be saved.</returns>
    internal (string? Repository, bool Saved) Choose(string path, bool onDisk, string? id)
    {
        string extension = Extension(path);
        string? repository = onDisk && extension.Length > 0 && _storePath is not null ? Repository(path) : null;
        bool saved = true;
        if (repository is null)
        {
            if (id is null) _files.Remove(path);
            else _files[path] = id;
        }
        else
        {
            // A choice of the path alone, which a workspace can bring back, would stay after the repository's one is removed.
            _files.Remove(path);
            saved = SaveRule(repository, extension, id);
        }

        Changed?.Invoke();
        return (repository, saved);
    }

    // The store is read again first, so that the choices of another termex are kept.
    private bool SaveRule(string repository, string extension, string? id)
    {
        var key = (repository, extension);
        bool read = TryRead(out var repositories);
        if (read)
        {
            bool differs = !repositories.TryGetValue(repository, out var rules) || !rules.TryGetValue(extension, out string? old)
                ? id is not null
                : old != id;
            Set(repositories, repository, extension, id);
            try
            {
                if (differs) Write(repositories);
                _unsaved.Remove(key);
                Take(repositories);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
            }
        }

        _unsaved[key] = id;
        Set(_repositories, repository, extension, id);
        return false;
    }

    // Takes what was read from the store, and puts the unsaved choices over it.
    private void Take(Dictionary<string, Dictionary<string, string>> repositories)
    {
        foreach (((string repository, string extension), string? id) in _unsaved) Set(repositories, repository, extension, id);
        _repositories = repositories;
    }

    private static void Set(Dictionary<string, Dictionary<string, string>> repositories, string repository, string extension, string? id)
    {
        if (!repositories.TryGetValue(repository, out var rules))
        {
            if (id is null) return;
            repositories[repository] = rules = new(StringComparer.Ordinal);
        }

        if (id is not null) rules[extension] = id;
        else if (rules.Remove(extension) && rules.Count == 0) repositories.Remove(repository);
    }

    private bool TryRead(out Dictionary<string, Dictionary<string, string>> repositories)
    {
        repositories = new(PathComparison.Comparer);
        if (_storePath is null || !File.Exists(_storePath)) return true;
        try
        {
            ReadOnlySpan<byte> bytes = File.ReadAllBytes(_storePath);
            if (bytes.StartsWith(Utf8ByteOrderMark)) bytes = bytes[Utf8ByteOrderMark.Length..];
            SyntaxChoicesData? data = JsonSerializer.Deserialize(bytes, SyntaxChoicesJsonContext.Default.SyntaxChoicesData);
            if (data is null) return false;
            foreach ((string repository, Dictionary<string, string?>? rules) in data.Repositories ?? [])
            {
                if (!Path.IsPathFullyQualified(repository)) continue;
                string folder = Path.TrimEndingDirectorySeparator(repository);
                foreach ((string extension, string? id) in rules ?? [])
                {
                    if (!string.IsNullOrEmpty(id)) Set(repositories, folder, extension.ToLowerInvariant(), id);
                }
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            repositories.Clear();
            return false;
        }
    }

    private void Write(Dictionary<string, Dictionary<string, string>> repositories)
    {
        var data = new SyntaxChoicesData
        {
            Repositories = repositories.ToDictionary(
                pair => pair.Key, pair => (Dictionary<string, string?>?)pair.Value.ToDictionary(rule => rule.Key, rule => (string?)rule.Value)),
        };
        AtomicFile.Write(_storePath!, JsonSerializer.SerializeToUtf8Bytes(data, SyntaxChoicesJsonContext.Default.SyntaxChoicesData));
    }

    // The nearest repository of the file that the path leads to, or null. A path that cannot be resolved is in none.
    private string? Repository(string path)
    {
        try
        {
            return RepoRoot.Nearest(Path.GetDirectoryName(PhysicalPath.Resolve(Path.GetFullPath(path)))!, HasGit);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static string Extension(string path) => Path.GetExtension(path).ToLowerInvariant();

    // The name of a folder, or the whole path of a root, which has none.
    private static string FolderName(string folder) => Path.GetFileName(folder) is { Length: > 0 } name ? name : folder;
}

// The on-disk shape: { "repositories": { "<folder>": { ".ext": "language id" } } }.
internal sealed class SyntaxChoicesData
{
    public Dictionary<string, Dictionary<string, string?>?>? Repositories { get; set; }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    PropertyNameCaseInsensitive = false)]
[JsonSerializable(typeof(SyntaxChoicesData))]
internal sealed partial class SyntaxChoicesJsonContext : JsonSerializerContext
{
}
