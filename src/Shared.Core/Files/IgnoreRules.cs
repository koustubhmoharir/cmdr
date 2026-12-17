namespace Shared.Core;

/// <summary>
/// The home folder and the XDG config folder that git reads its global files from. <see cref="Current"/> is the real environment; a test gives
/// its own, so that it never reads the real home.
/// </summary>
/// <param name="HomeFolder">The home folder. Empty when the system has none, and then the files in it are not read.</param>
/// <param name="XdgConfigHome">The value of XDG_CONFIG_HOME, or null when it is unset or empty.</param>
public sealed record GitEnvironment(string HomeFolder, string? XdgConfigHome)
{
    /// <summary>The environment of the running process.</summary>
    public static GitEnvironment Current { get; } = new(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"));

    /// <summary>Whether paths compare without case. It follows <see cref="PathComparison"/>, and a test can set it to cover both cases.</summary>
    internal bool IgnoreCase { get; init; } = GlobCase.Default;
}

/// <summary>
/// What git ignores while a tree is walked, as an immutable chain of ignore files. <see cref="ForFolder"/> gives the rules for a search folder,
/// <see cref="Enter"/> those for a child folder, and <see cref="IsIgnored"/> judges one entry.
/// </summary>
/// <remarks>
/// <para>
/// Git applies its ignore files only inside a repository. Outside one the rules ignore nothing, until a folder that holds a <c>.git</c> entry is
/// entered; that folder is the root of a nested repository, and its rules start afresh. Inside a repository the files apply from the lowest
/// precedence to the highest: the global excludes file, the repository's <c>info/exclude</c>, then the <c>.gitignore</c> of each folder from the
/// repository root down to the walked folder, a deeper one winning.
/// </para>
/// <para>
/// The rules do not know which folders the walk has skipped. A walker must not enter an ignored folder, which is how git makes the files under it
/// ignored even when a later rule would re-include them.
/// </para>
/// <para>
/// Paths are full paths in the form the operating system uses. An instance never changes, so one can be shared by many threads, and each
/// <see cref="Enter"/> reads the one <c>.gitignore</c> of its folder at most once.
/// </para>
/// </remarks>
public sealed class IgnoreRules
{
    private readonly Link? _top;
    private readonly bool _inRepository;
    private readonly GitEnvironment _environment;

    private IgnoreRules(Link? top, bool inRepository, GitEnvironment environment)
    {
        _top = top;
        _inRepository = inRepository;
        _environment = environment;
    }

    /// <summary>One ignore file of the chain, and the folder that its patterns are relative to.</summary>
    private sealed class Layer
    {
        public Layer(string folder, IgnoreFile ignore, StringComparison comparison)
        {
            // The prefix holds the separator, so that a folder name that is a prefix of a sibling's name is not taken for its parent.
            Prefix = folder.EndsWith(Path.DirectorySeparatorChar) ? folder : folder + Path.DirectorySeparatorChar;
            Ignore = ignore;
            Comparison = comparison;
        }

        /// <summary>The folder of the file, with a separator after it.</summary>
        public string Prefix { get; }

        /// <summary>The patterns of the file.</summary>
        public IgnoreFile Ignore { get; }

        /// <summary>How paths are compared with <see cref="Prefix"/>.</summary>
        public StringComparison Comparison { get; }

        /// <summary>The path relative to the folder of the file, with <c>/</c> between names; false when the path is not below that folder.</summary>
        public bool TryRelative(string fullPath, out string relative)
        {
            relative = string.Empty;
            if (fullPath.Length <= Prefix.Length || !fullPath.StartsWith(Prefix, Comparison))
            {
                return false;
            }

            relative = fullPath[Prefix.Length..].Replace(Path.DirectorySeparatorChar, '/');
            return true;
        }
    }

    /// <summary>One link of the chain: a layer, and the layers below it, which have lower precedence.</summary>
    private sealed class Link
    {
        public Link(Layer layer, Link? below)
        {
            Layer = layer;
            Below = below;
        }

        public Layer Layer { get; }

        public Link? Below { get; }
    }

    /// <summary>
    /// The rules for the folder that a walk starts in. Inside a repository these are the files that apply to it: the global excludes file,
    /// <c>info/exclude</c>, and the <c>.gitignore</c> of every folder from the repository root down to this one. Outside a repository the rules
    /// ignore nothing.
    /// </summary>
    /// <param name="searchFolder">The folder that the walk starts in.</param>
    /// <param name="environment">The home and XDG folders. Null for the real environment.</param>
    /// <exception cref="ArgumentNullException"><paramref name="searchFolder"/> is <c>null</c>.</exception>
    public static IgnoreRules ForFolder(string searchFolder, GitEnvironment? environment = null)
    {
        ArgumentNullException.ThrowIfNull(searchFolder);

        GitEnvironment env = environment ?? GitEnvironment.Current;
        // Without the trailing separator, so that the walk up from the folder does not meet it twice (as "/a/b/" and "/a/b").
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(searchFolder));
        string? root = IgnoreRepository.FindRoot(folder);
        if (root is null)
        {
            return new IgnoreRules(null, false, env);
        }

        Link? link = RepositoryBase(root, env);
        foreach (string level in FoldersDown(root, folder))
        {
            link = AddGitIgnore(link, level, env);
        }

        return new IgnoreRules(link, true, env);
    }

    /// <summary>
    /// The rules for a child folder of a walked one. A folder that holds a <c>.git</c> entry starts a nested repository, whose rules are the
    /// ones of its own root. Otherwise the folder's <c>.gitignore</c> is added on top, and when it has none the same rules object is returned.
    /// </summary>
    /// <param name="folderFullPath">The full path of the child folder.</param>
    /// <exception cref="ArgumentNullException"><paramref name="folderFullPath"/> is <c>null</c>.</exception>
    public IgnoreRules Enter(string folderFullPath)
    {
        ArgumentNullException.ThrowIfNull(folderFullPath);

        return Enter(folderFullPath, IgnoreRepository.HasGitEntry(folderFullPath), File.Exists(Path.Combine(folderFullPath, ".gitignore")));
    }

    /// <summary>
    /// The rules for a child folder, for a walker that has listed the folder and so knows what it holds: this saves the checks on disk that
    /// <see cref="Enter(string)"/> makes. The answers are the same.
    /// </summary>
    /// <param name="folderFullPath">The full path of the child folder.</param>
    /// <param name="hasGitEntry">Whether the folder holds a <c>.git</c> entry, a folder or a file.</param>
    /// <param name="hasGitIgnore">Whether the folder holds a <c>.gitignore</c>. When false, the file is not looked for.</param>
    /// <exception cref="ArgumentNullException"><paramref name="folderFullPath"/> is <c>null</c>.</exception>
    public IgnoreRules Enter(string folderFullPath, bool hasGitEntry, bool hasGitIgnore)
    {
        ArgumentNullException.ThrowIfNull(folderFullPath);

        if (hasGitEntry)
        {
            Link? nested = RepositoryBase(folderFullPath, _environment);
            return new IgnoreRules(hasGitIgnore ? AddGitIgnore(nested, folderFullPath, _environment) : nested, true, _environment);
        }

        if (!_inRepository || !hasGitIgnore)
        {
            return this;
        }

        Link? next = AddGitIgnore(_top, folderFullPath, _environment);
        return ReferenceEquals(next, _top) ? this : new IgnoreRules(next, true, _environment);
    }

    /// <summary>
    /// Whether git ignores an entry, given its full path. The first file of the chain, from the deepest, that answers ignored or included decides.
    /// The entry is judged by the patterns alone: whether its folder is walked is for the walker to decide.
    /// </summary>
    /// <param name="fullPath">The full path of the entry.</param>
    /// <param name="isFolder">Whether the entry is a folder.</param>
    /// <exception cref="ArgumentNullException"><paramref name="fullPath"/> is <c>null</c>.</exception>
    public bool IsIgnored(string fullPath, bool isFolder)
    {
        ArgumentNullException.ThrowIfNull(fullPath);

        for (Link? link = _top; link is not null; link = link.Below)
        {
            if (!link.Layer.TryRelative(fullPath, out string relative))
            {
                continue;
            }

            IgnoreMatch match = link.Layer.Ignore.Match(relative, isFolder);
            if (match != IgnoreMatch.None)
            {
                return match == IgnoreMatch.Ignored;
            }
        }

        return false;
    }

    /// <summary>
    /// The files that apply to every folder of a repository whose root is <paramref name="root"/>, from the lowest precedence: the global excludes
    /// file, then <c>info/exclude</c>. The <c>.gitignore</c> files are added by the caller.
    /// </summary>
    private static Link? RepositoryBase(string root, GitEnvironment env)
    {
        string? commonDir = IgnoreRepository.ResolveCommonDir(root);
        Link? link = AddFile(null, root, IgnoreRepository.GlobalExcludesFile(env, root, commonDir), env);
        if (commonDir is not null)
        {
            link = AddFile(link, root, Path.Combine(commonDir, "info", "exclude"), env);
        }

        return link;
    }

    /// <summary>Adds the <c>.gitignore</c> of a folder on top of the chain, when the folder has one.</summary>
    private static Link? AddGitIgnore(Link? link, string folder, GitEnvironment env)
    {
        return AddFile(link, folder, Path.Combine(folder, ".gitignore"), env);
    }

    /// <summary>
    /// Adds an ignore file on top of the chain, relative to <paramref name="folder"/>. A file that is missing, or cannot be read, is not added,
    /// and the chain is returned unchanged (the same object).
    /// </summary>
    private static Link? AddFile(Link? link, string folder, string? filePath, GitEnvironment env)
    {
        if (filePath is null || !File.Exists(filePath))
        {
            return link;
        }

        IgnoreFile? ignore = IgnoreFile.Read(filePath, env.IgnoreCase);
        if (ignore is null)
        {
            return link;
        }

        StringComparison comparison = env.IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return new Link(new Layer(folder, ignore, comparison), link);
    }

    /// <summary>The folders from the repository root down to <paramref name="folder"/>, both included, the root first.</summary>
    private static List<string> FoldersDown(string root, string folder)
    {
        var folders = new List<string>();
        for (string? current = folder; current is not null; current = Path.GetDirectoryName(current))
        {
            folders.Add(current);
            if (current == root)
            {
                break;
            }
        }

        folders.Reverse();
        return folders;
    }
}
