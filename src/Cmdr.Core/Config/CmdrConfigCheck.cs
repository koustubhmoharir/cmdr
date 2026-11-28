using Shared.Core;

namespace Cmdr.Core.Config;

/// <summary>
/// The configuration check of cmdr's configuration documents. It reports, with JSON pointers, the problems cmdr would report when it
/// loads the text: the document's own rules (see <see cref="CmdrConfig.ValidateProblems"/>), the rules across its import chain (see
/// <see cref="ConfigStore.ValidateChainProblems"/>), and the errors of loading. The check reads base files from disk, through a cache
/// that is kept for the life of the instance; it never runs a process or touches the network.
/// </summary>
public sealed class CmdrConfigCheck : IConfigCheck
{
    private readonly BaseFileCache _baseFiles = new();

    /// <summary>Gets the $id of cmdr's configuration schema (<see cref="CmdrConfig.SchemaUri"/>).</summary>
    public string SchemaId => CmdrConfig.SchemaUri;

    /// <summary>Gets the name shown with the problems: <c>cmdr</c>.</summary>
    public string Name => "cmdr";

    /// <summary>
    /// Checks the text of the configuration file at <paramref name="path"/>. The text is parsed as the file would be (see
    /// <see cref="ConfigStore.Parse(string, string)"/>), its base files are loaded (from disk, or from the cache when unchanged), and the
    /// problems of the chain are returned. A document that cannot be loaded gives one problem, with the pointer that the loader reports.
    /// A problem in a base file is reported at the opened file's <c>/base</c>.
    /// </summary>
    /// <param name="path">The path of the file. A relative path is resolved against the current directory, as the loader does.</param>
    /// <param name="text">The file's current text.</param>
    /// <param name="cancellationToken">Cancels the check between its steps; cancellation throws <see cref="OperationCanceledException"/>.</param>
    /// <returns>The problems, all errors, in the order cmdr reports them. Empty when the configuration is valid.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public IReadOnlyList<ConfigCheckProblem> Check(string path, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // The file has no location, so the problem is about the whole document.
            return [new ConfigCheckProblem(ConfigCheckSeverity.Error, $"Invalid configuration path '{path}': {ex.Message}", null)];
        }

        try
        {
            CmdrConfig opened = ConfigStore.Parse(fullPath, text);
            cancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<ConfigFile> chain = ConfigStore.LoadChain(
                fullPath,
                opened,
                basePath => ReadBase(basePath, fullPath, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();

            return ConfigStore.ValidateChainProblems(chain);
        }
        catch (ConfigException ex)
        {
            return [new ConfigCheckProblem(ConfigCheckSeverity.Error, ex.Detail, ex.Pointer)];
        }
    }

    /// <summary>The number of base files actually read from disk by this instance (cache misses), for tests.</summary>
    internal int BaseFileReads => _baseFiles.Reads;

    // Reads a base file through the cache. An error in the base is reported at the opened file's /base, with the base's path relative to the
    // opened file's folder as a prefix, as ConfigStore.ValidateChainProblems words the errors of base files.
    private CmdrConfig ReadBase(string basePath, string openedPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return _baseFiles.Read(basePath, cancellationToken);
        }
        catch (ConfigException ex)
        {
            string prefix = $"{Path.GetRelativePath(Path.GetDirectoryName(openedPath)!, basePath)}: ";
            throw new ConfigException(ex.Message, prefix + ex.Detail, "/base", ex);
        }
    }

    // The parsed base files, by full path. An entry is valid while the file's length and last write time (UTC) are the ones it was read
    // with; the stat is taken before the read, so a write during the read makes the next check read again. A parse failure is cached as
    // well. A missing file is not cached: it is read every time, which throws the same way the loader expects.
    private sealed class BaseFileCache
    {
        private readonly object _lock = new();
        private readonly Dictionary<string, Entry> _entries = new(PathComparison.Comparer);
        private int _reads;

        public int Reads
        {
            get
            {
                lock (_lock)
                {
                    return _reads;
                }
            }
        }

        public CmdrConfig Read(string path, CancellationToken cancellationToken)
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return ConfigStore.ReadFile(path);
            }

            long length = info.Length;
            DateTime written = info.LastWriteTimeUtc;
            lock (_lock)
            {
                if (_entries.TryGetValue(path, out Entry? cached) && cached.Length == length && cached.Written == written)
                {
                    return Result(cached);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            CmdrConfig? config = null;
            ConfigException? error = null;
            try
            {
                config = ConfigStore.ReadFile(path);
            }
            catch (ConfigException ex)
            {
                error = ex;
            }

            var entry = new Entry(length, written, config, error);
            lock (_lock)
            {
                _reads++;
                _entries[path] = entry;
            }

            return Result(entry);
        }

        // The configuration of an entry, or its error rethrown.
        private static CmdrConfig Result(Entry entry)
        {
            if (entry.Error is not null)
            {
                throw entry.Error;
            }

            return entry.Config!;
        }

        private sealed record Entry(long Length, DateTime Written, CmdrConfig? Config, ConfigException? Error);
    }
}
