using System.Text.Json;
using Shared.Core;

namespace Cmdr.Core.Config;

/// <summary>Loads and saves the cmdr configuration file.</summary>
public static class ConfigStore
{
    // The pointer of a problem with a base import (the base member of the opened file), and of a problem about the whole chain.
    private const string BasePointer = "/base";

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Loads the configuration. A missing file yields an empty configuration with defaults, and with <see cref="CmdrConfig.Schema"/> set to
    /// <see cref="CmdrConfig.SchemaUri"/>, the reference a new file gets. Does not validate; call <see cref="CmdrConfig.Validate"/> separately.
    /// </summary>
    /// <exception cref="ConfigException">The file is malformed, has a legacy <c>commands</c> list, or contains a JSON null document.</exception>
    public static CmdrConfig Load(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ConfigException($"Invalid configuration path '{path}': {ex.Message}", ex);
        }
        try
        {
            return ReadFile(fullPath);
        }
        catch (FileNotFoundException)
        {
            return NewConfig();
        }
        catch (DirectoryNotFoundException)
        {
            return NewConfig();
        }
    }

    // The configuration of a file that does not exist yet: empty, with the schema reference that a new file gets.
    private static CmdrConfig NewConfig() => new() { Schema = CmdrConfig.SchemaUri, Version = 1 };

    /// <summary>
    /// Loads the file at <paramref name="path"/> and then, following each <see cref="CmdrConfig.Base"/> import in turn, the base files.
    /// Every file keeps its own groups and settings; nothing is merged. A missing opened file yields one empty entry, but a missing
    /// base file is an error. Does not validate; see <see cref="ValidateChainProblems"/>.
    /// </summary>
    /// <returns>The files ordered deepest base first, with the opened file last.</returns>
    /// <exception cref="ConfigException">A file is malformed, a base file does not exist, or the imports form a cycle.</exception>
    public static IReadOnlyList<ConfigFile> LoadChain(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ConfigException($"Invalid configuration path '{path}': {ex.Message}", ex);
        }

        return LoadChain(fullPath, Load(fullPath), ReadFile);
    }

    /// <summary>
    /// The chain of an opened file whose configuration is already loaded: follows its base imports as <see cref="LoadChain(string)"/>
    /// does, reading each base file with <paramref name="readBase"/> instead of from disk. The chain is the same as that method's for the
    /// same text, and so are its exceptions.
    /// </summary>
    /// <param name="fullPath">The full path of the opened file.</param>
    /// <param name="opened">The opened file's configuration, as loaded from <paramref name="fullPath"/>.</param>
    /// <param name="readBase">
    /// Reads the base file at a full path. It throws <see cref="FileNotFoundException"/> or <see cref="DirectoryNotFoundException"/> when the
    /// file does not exist, and <see cref="ConfigException"/> when it cannot be parsed.
    /// </param>
    /// <returns>The files ordered deepest base first, with the opened file last.</returns>
    /// <exception cref="ConfigException">A base file is malformed, a base file does not exist, or the imports form a cycle.</exception>
    internal static IReadOnlyList<ConfigFile> LoadChain(string fullPath, CmdrConfig opened, Func<string, CmdrConfig> readBase)
    {
        ArgumentNullException.ThrowIfNull(opened);
        ArgumentNullException.ThrowIfNull(readBase);

        StringComparer comparer = PathComparison.Comparer;
        var chain = new List<ConfigFile>();
        var visited = new List<string>();

        CmdrConfig config = opened;
        chain.Add(new ConfigFile(fullPath, config, IsBase: false));
        visited.Add(fullPath);

        string current = fullPath;
        while (!string.IsNullOrWhiteSpace(config.Base))
        {
            string importer = current;
            string resolved;
            try
            {
                resolved = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(importer)!, config.Base));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                string invalid = $"Configuration file '{importer}' has an invalid base path '{config.Base}': {ex.Message}";
                throw new ConfigException(invalid, invalid, BasePointer, ex);
            }

            int cycleStart = visited.FindIndex(p => comparer.Equals(p, resolved));
            if (cycleStart >= 0)
            {
                IEnumerable<string> loop = visited.Skip(cycleStart).Append(resolved);
                string cycle = $"Base files form a cycle: {string.Join(" → ", loop)}";
                throw new ConfigException(cycle, cycle, BasePointer);
            }

            try
            {
                config = readBase(resolved);
            }
            catch (FileNotFoundException ex)
            {
                string missing = $"Base file '{resolved}' imported by '{importer}' does not exist.";
                throw new ConfigException(missing, missing, BasePointer, ex);
            }
            catch (DirectoryNotFoundException ex)
            {
                string missing = $"Base file '{resolved}' imported by '{importer}' does not exist.";
                throw new ConfigException(missing, missing, BasePointer, ex);
            }
            chain.Add(new ConfigFile(resolved, config, IsBase: true));
            visited.Add(resolved);
            current = resolved;
        }

        chain.Reverse();
        return chain;
    }

    /// <summary>
    /// Validates each file of a chain (see <see cref="LoadChain(string)"/>) on its own and returns all errors, in chain order. A group name
    /// may therefore repeat across files but not within one. Errors of base files are prefixed with the file's path relative to the
    /// directory of the opened file (the last entry); errors of the opened file are not prefixed. The log paths of all commands of
    /// the chain are then checked together (see <see cref="LogPathErrors"/>), after the per-file errors. The messages are those of
    /// <see cref="ValidateChainProblems"/>, in the same order.
    /// </summary>
    public static IReadOnlyList<string> ValidateChain(IReadOnlyList<ConfigFile> chain) =>
        ValidateChainProblems(chain).Select(p => p.Message).ToList();

    /// <summary>
    /// Validates a chain as <see cref="ValidateChain"/> does, returning the errors as problems in the same order. An error of the opened
    /// file points at the value it is about (see <see cref="CmdrConfig.ValidateProblems"/>). An error of a base file is reported at the
    /// opened file's <c>/base</c>, with the base's relative path prefixed to its message. A log path conflict points at the first
    /// command of the opened file that it involves (its <c>log.path</c> when set), or at <c>/base</c> when none of them is from the
    /// opened file.
    /// </summary>
    public static IReadOnlyList<ConfigCheckProblem> ValidateChainProblems(IReadOnlyList<ConfigFile> chain)
    {
        ArgumentNullException.ThrowIfNull(chain);

        var problems = new List<ConfigCheckProblem>();
        if (chain.Count == 0)
        {
            return problems;
        }

        string openedDir = chain[^1].Dir;
        foreach (ConfigFile file in chain)
        {
            string prefix = file.IsBase ? $"{Path.GetRelativePath(openedDir, file.Path)}: " : "";
            foreach (ConfigCheckProblem problem in file.Config.ValidateProblems())
            {
                problems.Add(file.IsBase ? problem with { Message = prefix + problem.Message, Pointer = BasePointer, OnKey = false } : problem);
            }
        }

        problems.AddRange(LogPathProblems(chain, onlyInvolvingOpened: false));
        return problems;
    }

    /// <summary>
    /// Finds log path conflicts among all commands of a chain, whether or not their logs are enabled. Two commands conflict when their
    /// resolved log paths are equal, when both name one existing file (hard links, see <see cref="FileIdentity"/>), or when one log
    /// path is a folder of the other (the other path starts with it and a directory separator). Paths are compared with
    /// <see cref="PathComparison"/> after resolving symbolic links, so paths that reach one file through a link conflict too. Each file's
    /// logs directory is used for its own commands. Commands whose paths cannot be resolved are skipped here.
    /// </summary>
    /// <param name="chain">The files of the chain; the opened file is the last entry.</param>
    /// <param name="onlyInvolvingOpened">True to keep only the errors where at least one involved command comes from the opened file.</param>
    /// <returns>
    /// One error per set of equal paths (in order of first occurrence), then one per folder conflict (in order of the folder's first
    /// occurrence). Each error names the first command of a path, or every command for an equal path. Paths are relative to the
    /// directory of the opened file. The messages of <see cref="LogPathProblems"/>, in the same order.
    /// </returns>
    internal static IReadOnlyList<string> LogPathErrors(IReadOnlyList<ConfigFile> chain, bool onlyInvolvingOpened) =>
        LogPathProblems(chain, onlyInvolvingOpened).Select(p => p.Message).ToList();

    /// <summary>
    /// The log path conflicts of <see cref="LogPathErrors"/> as problems, in the same order. Each points at the first command of the opened
    /// file that the conflict involves (see <see cref="ValidateChainProblems"/>), or at <c>/base</c> when none does.
    /// </summary>
    internal static IReadOnlyList<ConfigCheckProblem> LogPathProblems(IReadOnlyList<ConfigFile> chain, bool onlyInvolvingOpened)
    {
        ArgumentNullException.ThrowIfNull(chain);

        var errors = new List<ConfigCheckProblem>();
        if (chain.Count == 0)
        {
            return errors;
        }

        string openedDir = chain[^1].Dir;
        var targets = new List<LogTarget>();
        foreach (ConfigFile file in chain)
        {
            string logsDir;
            try
            {
                logsDir = ConfigPaths.ResolveLogsDir(file.Config, file.Dir);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            string suffix = file.IsBase ? $" (in {Path.GetRelativePath(openedDir, file.Path)})" : "";
            for (int g = 0; g < file.Config.Groups.Count; g++)
            {
                GroupSpec group = file.Config.Groups[g];
                CollectLogTargets(
                    group,
                    CmdrConfig.TopLevelLabel(group, g),
                    JsonPointers.Append("/groups", g),
                    Array.Empty<GroupSpec>(),
                    logsDir,
                    suffix,
                    !file.IsBase,
                    targets);
            }
        }

        // Targets are grouped twice. Equal paths (with links resolved, so two paths that reach one file through a link are equal) are
        // the unit of the folder check. Targets that name one existing file (a hard link is another name for it) share a group key,
        // which is the file's identity when it has one and the path otherwise. Messages show the path as configured (that of the
        // first command of the group).
        StringComparer comparer = PathComparison.Comparer;
        var byPath = new Dictionary<string, List<LogTarget>>(comparer);
        var paths = new List<string>();
        var byFile = new Dictionary<string, List<LogTarget>>(comparer);
        var fileKeys = new List<string>();
        var keyOfPath = new Dictionary<string, string>(comparer);
        var resolvedDirs = new Dictionary<string, string>(comparer);
        foreach (LogTarget target in targets)
        {
            string physical = ResolveLogPathLinks(target.FullPath, resolvedDirs);
            if (!byPath.TryGetValue(physical, out List<LogTarget>? samePath))
            {
                samePath = new List<LogTarget>();
                byPath[physical] = samePath;
                paths.Add(physical);
            }

            samePath.Add(target);

            if (!keyOfPath.TryGetValue(physical, out string? key))
            {
                key = FileKey(physical);
                keyOfPath[physical] = key;
            }

            if (!byFile.TryGetValue(key, out List<LogTarget>? sharing))
            {
                sharing = new List<LogTarget>();
                byFile[key] = sharing;
                fileKeys.Add(key);
            }

            sharing.Add(target);
        }

        foreach (string key in fileKeys)
        {
            List<LogTarget> sharing = byFile[key];
            if (sharing.Count < 2 || (onlyInvolvingOpened && !sharing.Any(t => t.FromOpened)))
            {
                continue;
            }

            string verb = sharing.Count == 2 ? "both log" : "all log";
            errors.Add(new ConfigCheckProblem(
                ConfigCheckSeverity.Error,
                $"Log path conflict: {JoinLabels(sharing.Select(t => t.Label))} {verb} to '{DisplayPath(openedDir, sharing[0].FullPath)}'.",
                ConflictPointer(sharing)));
        }

        foreach (string outer in paths)
        {
            string prefix = outer.EndsWith(Path.DirectorySeparatorChar) ? outer : outer + Path.DirectorySeparatorChar;
            List<LogTarget> outerTargets = byPath[outer];
            foreach (string inner in paths)
            {
                if (inner.Length <= prefix.Length || !comparer.Equals(inner[..prefix.Length], prefix))
                {
                    continue;
                }

                List<LogTarget> innerTargets = byPath[inner];
                if (onlyInvolvingOpened && !outerTargets.Any(t => t.FromOpened) && !innerTargets.Any(t => t.FromOpened))
                {
                    continue;
                }

                errors.Add(new ConfigCheckProblem(
                    ConfigCheckSeverity.Error,
                    $"Log path conflict: the log of {outerTargets[0].Label} ('{DisplayPath(openedDir, outerTargets[0].FullPath)}') is the folder of the log of " +
                    $"{innerTargets[0].Label} ('{DisplayPath(openedDir, innerTargets[0].FullPath)}').",
                    ConflictPointer(outerTargets.Concat(innerTargets))));
            }
        }

        return errors;
    }

    // The pointer of a conflict: the first involved command that is from the opened file, or the base member when none is.
    private static string ConflictPointer(IEnumerable<LogTarget> involved) =>
        involved.FirstOrDefault(t => t.FromOpened)?.Pointer ?? BasePointer;

    // The key that groups targets naming one file: the identity of an existing regular file, prefixed with a NUL that no path contains
    // so it can never equal a path key; otherwise the path itself.
    private static string FileKey(string physicalPath)
    {
        string? identity = FileIdentity.TryGet(physicalPath);
        return identity is null ? physicalPath : "\0id:" + identity;
    }

    /// <summary>
    /// The log path with links resolved (see <see cref="PhysicalPath"/>), or the path itself when they cannot be (a loop, or a
    /// directory that cannot be searched). Resolved directories are cached in <paramref name="resolvedDirs"/>: many logs share
    /// one. The file name is resolved separately, since a log file may itself be a link.
    /// </summary>
    private static string ResolveLogPathLinks(string fullPath, Dictionary<string, string> resolvedDirs)
    {
        try
        {
            string? dir = Path.GetDirectoryName(fullPath);
            if (dir is null)
            {
                return fullPath;
            }

            if (!resolvedDirs.TryGetValue(dir, out string? physicalDir))
            {
                physicalDir = PhysicalPath.Resolve(dir);
                resolvedDirs[dir] = physicalDir;
            }

            return PhysicalPath.Resolve(Path.Join(physicalDir, Path.GetFileName(fullPath)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return fullPath;
        }
    }

    // A command's resolved log path, with its label (already suffixed for base files), whether it comes from the opened file, and the
    // pointer of the problem it is in its own file: its log.path when set, else the command.
    private sealed record LogTarget(string FullPath, string Label, bool FromOpened, string Pointer);

    // Walks the items of a group depth-first, adding every command's resolved log path. Commands whose path cannot be resolved are skipped.
    // parentPointer is the pointer of parent in its file.
    private static void CollectLogTargets(
        GroupSpec parent,
        string parentLabel,
        string parentPointer,
        IReadOnlyList<GroupSpec> ancestors,
        string logsDir,
        string suffix,
        bool fromOpened,
        List<LogTarget> targets)
    {
        List<GroupSpec> groupsIncludingParent = ancestors.Append(parent).ToList();
        string itemsPointer = JsonPointers.Append(parentPointer, "items");
        for (int i = 0; i < parent.Items.Count; i++)
        {
            ItemSpec item = parent.Items[i];
            string label = $"{parentLabel} › {CmdrConfig.DescribeItem(item, i)}";
            string itemPointer = JsonPointers.Append(itemsPointer, i);
            switch (item)
            {
                case CommandSpec cmd:
                    try
                    {
                        string path = ConfigPaths.ResolveLogPath(groupsIncludingParent, cmd, logsDir);
                        string pointer = cmd.Log.Path is null
                            ? itemPointer
                            : JsonPointers.Append(JsonPointers.Append(itemPointer, "log"), "path");
                        targets.Add(new LogTarget(path, label + suffix, fromOpened, pointer));
                    }
                    catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                    {
                        // Not reported here; the command's own settings are checked elsewhere.
                    }

                    break;

                case GroupSpec child:
                    CollectLogTargets(child, label, itemPointer, groupsIncludingParent, logsDir, suffix, fromOpened, targets);
                    break;
            }
        }
    }

    private static string DisplayPath(string openedDir, string path) => Path.GetRelativePath(openedDir, path);

    // "A", "A and B", "A, B and C".
    private static string JoinLabels(IEnumerable<string> labels)
    {
        string[] items = labels.ToArray();
        return items.Length <= 1
            ? string.Join("", items)
            : $"{string.Join(", ", items[..^1])} and {items[^1]}";
    }

    /// <summary>
    /// Parses the text of the file at <paramref name="path"/>, as if the file held exactly that text: the same byte-order mark handling, the
    /// same checks and the same exceptions as <see cref="Load"/> for the file. The path is not read; it resolves relative paths (such as a
    /// base file) and names the file in messages.
    /// </summary>
    /// <param name="path">The full path of the file the text stands for.</param>
    /// <param name="text">The text of the file. A leading U+FEFF is a byte-order mark and is skipped.</param>
    /// <exception cref="ConfigException">The text is malformed, has a legacy <c>commands</c> list, or is a JSON null document.</exception>
    public static CmdrConfig Parse(string path, string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(text);

        return ParseBytes(path, System.Text.Encoding.UTF8.GetBytes(text));
    }

    // Reads an existing file and parses it. Shared by Load (the opened file) and LoadChain (base files); internal so the check can cache base files.
    internal static CmdrConfig ReadFile(string path)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException and not FileNotFoundException and not DirectoryNotFoundException
            or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new ConfigException($"Could not read configuration file '{path}': {ex.Message}", ex);
        }

        return ParseBytes(path, bytes);
    }

    private static CmdrConfig ParseBytes(string path, byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }))
        {
            bytes = bytes[3..];
        }
        CmdrConfig? config;
        try
        {
            using (JsonDocument document = JsonDocument.Parse(bytes, DocumentOptions))
            {
                // Before anything else is read: a newer format may hold values this version does not know.
                string? tooNew = FormatVersion.TooNew(document.RootElement, CmdrConfig.FormatVersion, "cmdr");
                if (tooNew is not null)
                {
                    throw new ConfigException($"Configuration file '{path}' {tooNew}", tooNew, FormatVersion.Pointer);
                }

                RejectLegacyCommands(document.RootElement, path);
            }

            config = JsonSerializer.Deserialize(bytes, ConfigJsonContext.Default.CmdrConfig);
        }
        catch (ItemSourceJsonException ex)
        {
            (long itemLine, long itemPosition) = Locate(bytes, ex.SourceByteOffset);
            long relativeLine = ex.LineNumber ?? 0;
            long line = itemLine + relativeLine;
            long position = relativeLine == 0
                ? itemPosition + (ex.BytePositionInLine ?? 0)
                : (ex.BytePositionInLine ?? 0) + 1;
            string detail = ex.Message.Split(" Path: ", StringSplitOptions.None)[0];
            string message = $"Malformed JSON in '{path}' at line {line}, position {position}: {detail} (path: {ex.Path ?? "<unknown>"}).";
            throw new ConfigException(message, detail, ItemPointer(bytes, ex), ex);
        }
        catch (JsonException ex)
        {
            string message = $"Malformed JSON in '{path}' at line {(ex.LineNumber ?? 0) + 1}, position {(ex.BytePositionInLine ?? 0) + 1}: {ex.Message}";
            throw new ConfigException(message, ParserDetail(ex.Message), PointerOf(ex.Path), ex);
        }

        if (config is null)
        {
            // The whole document is the root value, so its pointer is the empty string.
            const string nullDetail = "contains a JSON null, expected an object.";
            throw new ConfigException($"Configuration file '{path}' {nullDetail}", nullDetail, string.Empty);
        }

        Normalize(config, path);
        return config;
    }

    // The pointer of a System.Text.Json exception path, or null when there is none or it cannot be read.
    private static string? PointerOf(string? jsonPath) => jsonPath is null ? null : JsonPointers.FromJsonPath(jsonPath);

    // A System.Text.Json exception's message without its trailing location (" Path: …" or " LineNumber: …"), which a problem shows by
    // where it is placed instead.
    private static string ParserDetail(string message)
    {
        int end = message.Length;
        foreach (string marker in new[] { " Path: ", " LineNumber: " })
        {
            int index = message.IndexOf(marker, StringComparison.Ordinal);
            if (index >= 0 && index < end)
            {
                end = index;
            }
        }

        return message[..end];
    }

    // The pointer of an error that an item's converter reports. The item is read on its own, so the parser's path is relative to the
    // item: it is appended to the item's pointer in the document, which is found from the item's byte offset.
    private static string? ItemPointer(byte[] bytes, ItemSourceJsonException ex)
    {
        string? relative = PointerOf(ex.Path);
        string? item = PointerAt(bytes, ex.SourceByteOffset);
        return relative is null || item is null ? null : item + relative;
    }

    // The pointer of the value that starts at byteOffset in the document, or null when no value starts there or the text cannot be read.
    private static string? PointerAt(byte[] bytes, long byteOffset)
    {
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var containers = new List<OpenContainer>();
        try
        {
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.PropertyName:
                        containers[^1].Name = reader.GetString();
                        continue;

                    case JsonTokenType.EndObject or JsonTokenType.EndArray:
                        containers.RemoveAt(containers.Count - 1);
                        CompleteValue(containers);
                        continue;
                }

                string pointer = ValuePointer(containers);
                if (reader.TokenStartIndex == byteOffset)
                {
                    return pointer;
                }

                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                {
                    containers.Add(new OpenContainer(pointer, reader.TokenType == JsonTokenType.StartArray));
                }
                else
                {
                    CompleteValue(containers);
                }
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }

    // The pointer of the next value: the member named so far in the innermost object, or the next index of the innermost array.
    private static string ValuePointer(List<OpenContainer> containers)
    {
        if (containers.Count == 0)
        {
            return string.Empty;
        }

        OpenContainer container = containers[^1];
        return container.IsArray ? JsonPointers.Append(container.Pointer, container.Index) : JsonPointers.Append(container.Pointer, container.Name ?? "");
    }

    // A value is complete: the innermost array moves on to its next index.
    private static void CompleteValue(List<OpenContainer> containers)
    {
        if (containers.Count > 0 && containers[^1].IsArray)
        {
            containers[^1].Index++;
        }
    }

    // An open object or array while PointerAt reads: its pointer, and for an object the member being read, for an array the index.
    private sealed class OpenContainer
    {
        public OpenContainer(string pointer, bool isArray)
        {
            Pointer = pointer;
            IsArray = isArray;
        }

        public string Pointer { get; }

        public bool IsArray { get; }

        public string? Name { get; set; }

        public int Index { get; set; }
    }

    private static (long Line, long Position) Locate(byte[] bytes, long byteOffset)
    {
        long line = 1;
        long position = 1;
        int end = (int)Math.Clamp(byteOffset, 0, bytes.LongLength);
        for (int i = 0; i < end; i++)
        {
            if (bytes[i] == (byte)'\n')
            {
                line++;
                position = 1;
            }
            else
            {
                position++;
            }
        }

        return (line, position);
    }

    /// <summary>
    /// Saves the configuration as indented UTF-8 JSON (no BOM, trailing newline).
    /// Creates the parent directory if needed and replaces the file atomically. An existing file keeps its Unix permissions.
    /// If <paramref name="path"/> is a symbolic link, its final target is replaced and the link is kept.
    /// </summary>
    /// <exception cref="IOException">The path is a dangling symbolic link, or the file cannot be written.</exception>
    public static void Save(CmdrConfig config, string path)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrEmpty(path);

        AtomicFile.Write(path, Serialize(config));
    }

    /// <summary>
    /// The bytes that <see cref="Save"/> writes for the configuration: indented UTF-8 JSON, no BOM, trailing newline. Two
    /// configurations with equal bytes are saved as the same file. The <c>version</c> member is first raised to the format the
    /// content needs (see <see cref="CmdrConfig.NormalizeVersion"/>), so the configuration passed in may change: a file that declares
    /// less than an exclusive group needs is written with 2; a declared version that is high enough is kept.
    /// </summary>
    public static byte[] Serialize(CmdrConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        config.NormalizeVersion();
        return JsonSerializer.SerializeToUtf8Bytes(config, ConfigJsonContext.Default.CmdrConfig);
    }

    // A group with "commands" is an old-format file (rejected even next to "items", which would silently drop it). Items are read by shape, so this is the only
    // place that can report the old property by name with its position. Top-level groups are read here too.
    private static void RejectLegacyCommands(JsonElement root, string configPath)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("groups", out JsonElement groups) || groups.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        int index = 0;
        foreach (JsonElement group in groups.EnumerateArray())
        {
            RejectLegacyGroup(group, $"groups[{index}]", JsonPointers.Append("/groups", index), configPath);
            index++;
        }
    }

    // pointer is the pointer of the group in the file; jsonPath is the same place as the message names it.
    private static void RejectLegacyGroup(JsonElement group, string jsonPath, string pointer, string configPath)
    {
        if (group.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (group.TryGetProperty("commands", out _))
        {
            string detail = $"{jsonPath} uses 'commands'; use 'items' instead of 'commands'.";
            throw new ConfigException($"Configuration file '{configPath}': {detail}", detail, JsonPointers.Append(pointer, "commands"));
        }

        if (group.TryGetProperty("program", out _))
        {
            string detail = $"{jsonPath} has 'program' (a command) but appears in 'groups'.";
            throw new ConfigException($"Configuration file '{configPath}': {detail}", detail, JsonPointers.Append(pointer, "program"));
        }

        if (!group.TryGetProperty("items", out JsonElement items) || items.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        string itemsPointer = JsonPointers.Append(pointer, "items");
        int index = 0;
        foreach (JsonElement child in items.EnumerateArray())
        {
            // An object with "program" is a command; anything else is checked as a group.
            if (child.ValueKind == JsonValueKind.Object && !child.TryGetProperty("program", out _))
            {
                RejectLegacyGroup(child, $"{jsonPath}.items[{index}]", JsonPointers.Append(itemsPointer, index), configPath);
            }

            index++;
        }
    }

    // JSON null is valid for nested values, which would otherwise leave non-nullable
    // properties null. Replace them with defaults; reject null list entries outright.
    private static void Normalize(CmdrConfig config, string configPath)
    {
        config.Groups ??= new List<GroupSpec>();
        NormalizeInputChoices(config.InputChoices, configPath, "inputChoices", "");

        for (int g = 0; g < config.Groups.Count; g++)
        {
            GroupSpec? group = config.Groups[g];
            if (group is null)
            {
                string detail = $"groups[{g}] must be an object, not null.";
                throw new ConfigException($"Configuration file '{configPath}': {detail}", detail, JsonPointers.Append("/groups", g));
            }

            NormalizeGroup(group, configPath, $"groups[{g}]", JsonPointers.Append("/groups", g), level: 1);
        }
    }

    // level is the nesting level of group (1 for a top-level group). A nested group deeper than CmdrConfig.MaxGroupDepth refuses the file.
    // pointer is the pointer of group in the file; jsonPath is the same place as the messages name it.
    private static void NormalizeGroup(GroupSpec group, string configPath, string jsonPath, string pointer, int level)
    {
        group.Name ??= "";
        group.Items ??= new List<ItemSpec>();
        NormalizeInputChoices(group.InputChoices, configPath, $"{jsonPath}.inputChoices", pointer);

        string itemsPointer = JsonPointers.Append(pointer, "items");
        for (int i = 0; i < group.Items.Count; i++)
        {
            ItemSpec? item = group.Items[i];
            string itemPath = $"{jsonPath}.items[{i}]";
            string itemPointer = JsonPointers.Append(itemsPointer, i);
            if (item is null)
            {
                string detail = $"{itemPath} must be an object, not null.";
                throw new ConfigException($"Configuration file '{configPath}': {detail}", detail, itemPointer);
            }

            item.Name ??= "";

            switch (item)
            {
                case GroupSpec child:
                    if (level + 1 > CmdrConfig.MaxGroupDepth)
                    {
                        string detail = $"{itemPath} is nested deeper than {CmdrConfig.MaxGroupDepth} group levels.";
                        throw new ConfigException($"Configuration file '{configPath}': {detail}", detail, itemPointer);
                    }

                    NormalizeGroup(child, configPath, itemPath, itemPointer, level + 1);
                    break;

                case CommandSpec cmd:
                    NormalizeCommand(cmd, configPath, itemPath, itemPointer);
                    break;
            }
        }
    }

    // An entry of inputChoices must be an object (a null one is refused, as a null stdinJson member is); a null program or args becomes the
    // default, which validation then reports or accepts. memberPath is the member's place in the file as the messages name it; pointer is its owner's.
    private static void NormalizeInputChoices(Dictionary<string, InputChoicesSpec>? choices, string configPath, string memberPath, string pointer)
    {
        if (choices is null)
        {
            return;
        }

        string choicesPointer = JsonPointers.Append(pointer, "inputChoices");
        foreach (KeyValuePair<string, InputChoicesSpec> entry in choices)
        {
            if (entry.Value is null)
            {
                string detail = $"{memberPath}.{entry.Key} must be an object, not null.";
                throw new ConfigException($"Configuration file '{configPath}': {detail}", detail, JsonPointers.Append(choicesPointer, entry.Key));
            }

            entry.Value.Program ??= "";
            entry.Value.Args ??= new List<string>();
        }
    }

    private static void NormalizeCommand(CommandSpec cmd, string configPath, string jsonPath, string pointer)
    {
        NormalizeInputChoices(cmd.InputChoices, configPath, $"{jsonPath}.inputChoices", pointer);
        cmd.Program ??= "";
        cmd.Env ??= new Dictionary<string, string?>();
        cmd.Stop ??= new StopSpec();
        cmd.Log ??= new LogSpec();
        cmd.Args ??= new List<string>();
        // A JSON null for "ready" means no readiness patterns, the same as omitting it. A null pattern becomes blank,
        // which validation reports.
        if (cmd.Ready is not null)
        {
            cmd.Ready.Pattern ??= "";
        }

        string argsPointer = JsonPointers.Append(pointer, "args");
        for (int a = 0; a < cmd.Args.Count; a++)
        {
            if (cmd.Args[a] is null)
            {
                string detail = $"{jsonPath}.args[{a}] must be a string, not null.";
                throw new ConfigException($"Configuration file '{configPath}': {detail}", detail, JsonPointers.Append(argsPointer, a));
            }
        }

        // The string dictionary reads a JSON null as a null value, which is not a string.
        if (cmd.StdinJson is { } stdinJson)
        {
            string stdinJsonPointer = JsonPointers.Append(pointer, "stdinJson");
            foreach (KeyValuePair<string, string> member in stdinJson)
            {
                if (member.Value is null)
                {
                    string detail = $"{jsonPath}.stdinJson.{member.Key} must be a string, not null.";
                    throw new ConfigException($"Configuration file '{configPath}': {detail}", detail, JsonPointers.Append(stdinJsonPointer, member.Key));
                }
            }
        }
    }
}
