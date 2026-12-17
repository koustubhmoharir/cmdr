namespace Shared.Core;

/// <summary>
/// Finds a git repository on disk: its root, the folder of its common git data, and the <c>core.excludesFile</c> setting in the config files.
/// Nothing here is cached, so each call reads the disk it needs and no state is kept between calls.
/// </summary>
internal static class IgnoreRepository
{
    /// <summary>Whether a folder holds a <c>.git</c> entry, a folder or a file, which makes it the root of a repository.</summary>
    public static bool HasGitEntry(string folder)
    {
        string entry = Path.Combine(folder, ".git");
        return Directory.Exists(entry) || File.Exists(entry);
    }

    /// <summary>The nearest folder, from <paramref name="folder"/> up, that holds a <c>.git</c> entry; null when there is none.</summary>
    public static string? FindRoot(string folder)
    {
        for (string? current = folder; current is not null; current = Path.GetDirectoryName(current))
        {
            if (HasGitEntry(current))
            {
                return current;
            }
        }

        return null;
    }

    /// <summary>
    /// The common git folder of the repository whose root is <paramref name="root"/>: the <c>.git</c> folder itself, or for a worktree or a
    /// submodule the folder that its <c>.git</c> file points to, followed by its <c>commondir</c> when it has one. The <c>info/exclude</c> file and
    /// the repository's <c>config</c> are in this folder. Null when the entry cannot be read.
    /// </summary>
    public static string? ResolveCommonDir(string root)
    {
        string entry = Path.Combine(root, ".git");
        try
        {
            string gitDir;
            if (Directory.Exists(entry))
            {
                gitDir = entry;
            }
            else
            {
                string? target = GitDirFromFile(File.ReadAllText(entry));
                if (target is null)
                {
                    return null;
                }

                gitDir = Path.GetFullPath(Path.Combine(root, target));
            }

            string commonFile = Path.Combine(gitDir, "commondir");
            if (File.Exists(commonFile))
            {
                string common = File.ReadAllText(commonFile).Trim();
                if (common.Length > 0)
                {
                    return Path.GetFullPath(Path.Combine(gitDir, common));
                }
            }

            return gitDir;
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// The path that the <c>gitdir:</c> line of a <c>.git</c> file gives, as it is written (it may be relative to the folder of the file), or null
    /// when there is no such line.
    /// </summary>
    private static string? GitDirFromFile(string text)
    {
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("gitdir:", StringComparison.OrdinalIgnoreCase))
            {
                string target = line["gitdir:".Length..].Trim();
                return target.Length == 0 ? null : target;
            }
        }

        return null;
    }

    /// <summary>
    /// The file that git reads as <c>core.excludesFile</c>, or null when none is used. The settings of the global config files are read in
    /// git's order, and the repository's own <c>config</c> is read last. A later setting wins. An empty setting means no file. Without a setting, the
    /// file is <c>$XDG_CONFIG_HOME/git/ignore</c>, or <c>~/.config/git/ignore</c> when that is unset.
    /// </summary>
    /// <param name="environment">The home folder and XDG_CONFIG_HOME.</param>
    /// <param name="root">The root of the repository. A relative setting is resolved against it, as git does when it runs from the top of the work tree.</param>
    /// <param name="commonDir">The common git folder of the repository, or null.</param>
    public static string? GlobalExcludesFile(GitEnvironment environment, string root, string? commonDir)
    {
        string? home = string.IsNullOrEmpty(environment.HomeFolder) ? null : environment.HomeFolder;
        string? xdg = !string.IsNullOrEmpty(environment.XdgConfigHome)
            ? environment.XdgConfigHome
            : home is null ? null : Path.Combine(home, ".config");

        var configs = new List<string>();
        if (xdg is not null)
        {
            configs.Add(Path.Combine(xdg, "git", "config"));
        }

        if (home is not null)
        {
            configs.Add(Path.Combine(home, ".gitconfig"));
        }

        if (commonDir is not null)
        {
            configs.Add(Path.Combine(commonDir, "config"));
        }

        string? setting = null;
        foreach (string config in configs)
        {
            string? value = ExcludesFileSetting(config);
            if (value is not null)
            {
                setting = value;
            }
        }

        if (setting is null)
        {
            return xdg is null ? null : Path.Combine(xdg, "git", "ignore");
        }

        if (setting.Length == 0)
        {
            return null;
        }

        if (setting == "~" || setting.StartsWith("~/", StringComparison.Ordinal) || setting.StartsWith("~\\", StringComparison.Ordinal))
        {
            return home is null ? null : Path.GetFullPath(Path.Combine(home, setting.Length == 1 ? "." : setting[2..]));
        }

        return Path.GetFullPath(Path.Combine(root, setting));
    }

    /// <summary>
    /// The last <c>core.excludesFile</c> value in a config file, with an empty string for an empty value, or null when the file sets none or
    /// cannot be read.
    /// </summary>
    private static string? ExcludesFileSetting(string configPath)
    {
        string text;
        try
        {
            if (!File.Exists(configPath))
            {
                return null;
            }

            text = File.ReadAllText(configPath);
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return null;
        }

        return ParseExcludesFile(text);
    }

    /// <summary>
    /// Reads the <c>excludesFile</c> key of the <c>[core]</c> section, the last one when there are several. Only that section and key are
    /// read: <c>[include]</c> and <c>[includeIf]</c> are not followed. Section and key names are compared without case, and a value may be
    /// quoted, with the escapes git reads.
    /// </summary>
    internal static string? ParseExcludesFile(string text)
    {
        bool inCore = false;
        string? value = null;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#' || line[0] == ';')
            {
                continue;
            }

            if (line[0] == '[')
            {
                int close = line.IndexOf(']');
                inCore = close > 0 && line[1..close].Trim().Equals("core", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            int equals = line.IndexOf('=');
            if (!inCore || equals < 0 || !line[..equals].Trim().Equals("excludesFile", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            value = ParseValue(line[(equals + 1)..]);
        }

        return value;
    }

    /// <summary>
    /// The value of a config line: a quoted string with its escapes (<c>\\</c>, <c>\"</c>, <c>\n</c>, <c>\t</c>, <c>\b</c>), or else the text up to
    /// a comment, trimmed.
    /// </summary>
    private static string ParseValue(string rest)
    {
        string text = rest.TrimStart();
        if (!text.StartsWith('"'))
        {
            int comment = text.IndexOfAny(['#', ';']);
            return (comment < 0 ? text : text[..comment]).Trim();
        }

        var value = new System.Text.StringBuilder();
        for (int i = 1; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"')
            {
                break;
            }

            if (c == '\\' && i + 1 < text.Length)
            {
                i++;
                value.Append(text[i] switch
                {
                    'n' => '\n',
                    't' => '\t',
                    'b' => '\b',
                    _ => text[i],
                });
            }
            else
            {
                value.Append(c);
            }
        }

        return value.ToString();
    }
}
