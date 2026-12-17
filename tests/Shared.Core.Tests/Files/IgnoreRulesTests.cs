using System.Diagnostics;
using Shared.Core;
using Shared.Core.Tests.Config;

namespace Shared.Core.Tests.Files;

/// <summary>
/// An ignore file as a list of patterns, and the rules that git applies while a tree is walked: the repositories that are found, the files that
/// apply in each, their precedence, the global excludes file, worktrees, nested repositories, and an answer that matches git's own.
/// </summary>
public class IgnoreRulesTests
{
    [Fact]
    public void The_last_pattern_that_matches_decides()
    {
        IgnoreFile file = IgnoreFile.Parse("*.txt\n!keep.txt\n");

        Assert.Equal(IgnoreMatch.Ignored, file.Match("a.txt", false));
        Assert.Equal(IgnoreMatch.Included, file.Match("keep.txt", false));
        Assert.Equal(IgnoreMatch.None, file.Match("a.md", false));
    }

    [Fact]
    public void A_later_ignore_overrides_an_earlier_negation()
    {
        IgnoreFile file = IgnoreFile.Parse("!keep.txt\n*.txt\n");

        Assert.Equal(IgnoreMatch.Ignored, file.Match("keep.txt", false));
    }

    [Fact]
    public void Blank_lines_and_comments_are_not_patterns()
    {
        IgnoreFile file = IgnoreFile.Parse("# a comment\n\n   \n*.log\r\n");

        Assert.Equal(1, file.PatternCount);
        Assert.Equal(IgnoreMatch.Ignored, file.Match("x.log", false));
    }

    [Fact]
    public void A_byte_order_mark_at_the_start_is_skipped()
    {
        IgnoreFile file = IgnoreFile.Parse("\uFEFFfoo\n");

        Assert.Equal(IgnoreMatch.Ignored, file.Match("foo", false));
    }

    [Fact]
    public void Read_gives_the_patterns_of_an_existing_file()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File(".gitignore"), "*.o\n");

        IgnoreFile? file = IgnoreFile.Read(dir.File(".gitignore"));

        Assert.NotNull(file);
        Assert.Equal(IgnoreMatch.Ignored, file.Match("main.o", false));
    }

    [Fact]
    public void Read_gives_null_for_a_missing_file()
    {
        using var dir = new TempDir();

        Assert.Null(IgnoreFile.Read(dir.File(".gitignore")));
    }

    [Fact]
    public void Read_gives_null_for_a_folder_that_is_given_as_the_file()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File(".gitignore"));

        Assert.Null(IgnoreFile.Read(dir.File(".gitignore")));
    }

    [Fact]
    public void Read_gives_null_for_a_path_that_cannot_be_opened()
    {
        using var dir = new TempDir();

        Assert.Null(IgnoreFile.Read(dir.File("bad\0name")));
    }

    [Fact]
    public void Outside_a_repository_nothing_is_ignored_even_with_a_gitignore()
    {
        using var dir = new TempDir();
        Write(dir, "tree/.gitignore", "*.log\n");
        Write(dir, "tree/sub/.gitignore", "*.tmp\n");
        string tree = dir.File("tree");
        string sub = dir.File("tree/sub");
        IgnoreRules rules = IgnoreRules.ForFolder(tree, EnvFor(dir));

        IgnoreRules inside = rules.Enter(sub);

        Assert.False(rules.IsIgnored(dir.File("tree/a.log"), false));
        Assert.False(inside.IsIgnored(dir.File("tree/sub/b.tmp"), false));
    }

    [Fact]
    public void Enter_gives_the_same_rules_back_when_a_folder_has_no_gitignore()
    {
        using var dir = new TempDir();
        Write(dir, "repo/.git/config", "");
        Folder(dir, "repo/plain");
        IgnoreRules rules = IgnoreRules.ForFolder(dir.File("repo"), EnvFor(dir));

        IgnoreRules child = rules.Enter(dir.File("repo/plain"));

        Assert.Same(rules, child);
    }

    [Fact]
    public void Inside_a_repository_the_root_gitignore_applies_to_every_folder_below()
    {
        using var dir = new TempDir();
        Write(dir, "repo/.git/config", "");
        Write(dir, "repo/.gitignore", "*.log\n");
        Write(dir, "repo/sub/deep/x.log", "x");
        IgnoreRules rules = IgnoreRules.ForFolder(dir.File("repo"), EnvFor(dir));

        Assert.True(rules.Enter(dir.File("repo/sub")).Enter(dir.File("repo/sub/deep")).IsIgnored(dir.File("repo/sub/deep/x.log"), false));
        Assert.False(rules.IsIgnored(dir.File("repo/readme.md"), false));
    }

    [Fact]
    public void A_deeper_gitignore_overrides_a_shallower_one()
    {
        using var dir = new TempDir();
        Write(dir, "repo/.git/config", "");
        Write(dir, "repo/.gitignore", "*.txt\n");
        Write(dir, "repo/sub/.gitignore", "!keep.txt\n");
        IgnoreRules rules = IgnoreRules.ForFolder(dir.File("repo"), EnvFor(dir));
        IgnoreRules sub = rules.Enter(dir.File("repo/sub"));

        Assert.False(sub.IsIgnored(dir.File("repo/sub/keep.txt"), false));
        Assert.True(sub.IsIgnored(dir.File("repo/sub/other.txt"), false));
        Assert.True(rules.IsIgnored(dir.File("repo/keep.txt"), false));
    }

    [Fact]
    public void A_gitignore_above_the_search_folder_applies_to_it()
    {
        using var dir = new TempDir();
        Write(dir, "repo/.git/config", "");
        Write(dir, "repo/.gitignore", "build/\n");
        Folder(dir, "repo/sub/build");
        IgnoreRules rules = IgnoreRules.ForFolder(dir.File("repo/sub"), EnvFor(dir));

        Assert.True(rules.IsIgnored(dir.File("repo/sub/build"), true));
        Assert.False(rules.IsIgnored(dir.File("repo/sub"), true));
    }

    [Fact]
    public void A_gitignore_in_the_search_folder_itself_applies_to_its_entries()
    {
        using var dir = new TempDir();
        Write(dir, "repo/.git/config", "");
        Write(dir, "repo/sub/.gitignore", "*.bak\n");
        IgnoreRules rules = IgnoreRules.ForFolder(dir.File("repo/sub"), EnvFor(dir));

        Assert.True(rules.IsIgnored(dir.File("repo/sub/a.bak"), false));
    }

    [Fact]
    public void Patterns_of_gitignore_are_relative_to_its_own_folder()
    {
        using var dir = new TempDir();
        Write(dir, "repo/.git/config", "");
        Write(dir, "repo/sub/.gitignore", "/only-here.txt\n");
        IgnoreRules rules = IgnoreRules.ForFolder(dir.File("repo"), EnvFor(dir)).Enter(dir.File("repo/sub"));

        Assert.True(rules.IsIgnored(dir.File("repo/sub/only-here.txt"), false));
        Assert.False(rules.IsIgnored(dir.File("repo/sub/deeper/only-here.txt"), false));
    }

    [Fact]
    public void Info_exclude_applies_inside_the_repository()
    {
        using var dir = new TempDir();
        Write(dir, "repo/.git/info/exclude", "secret.txt\n");
        IgnoreRules rules = IgnoreRules.ForFolder(dir.File("repo"), EnvFor(dir));

        Assert.True(rules.IsIgnored(dir.File("repo/secret.txt"), false));
        Assert.True(rules.IsIgnored(dir.File("repo/sub/secret.txt"), false));
    }

    [Fact]
    public void A_gitignore_overrides_info_exclude_and_the_global_file()
    {
        using var dir = new TempDir();
        Write(dir, "home/global-ignore", "*.g\n");
        Write(dir, "home/.gitconfig", "[core]\n\texcludesFile = ~/global-ignore\n");
        Write(dir, "repo/.git/info/exclude", "*.x\n");
        Write(dir, "repo/.gitignore", "!a.x\n!a.g\n");
        IgnoreRules rules = IgnoreRules.ForFolder(dir.File("repo"), EnvFor(dir, dir.File("home")));

        Assert.False(rules.IsIgnored(dir.File("repo/a.x"), false));
        Assert.False(rules.IsIgnored(dir.File("repo/a.g"), false));
        Assert.True(rules.IsIgnored(dir.File("repo/b.x"), false));
        Assert.True(rules.IsIgnored(dir.File("repo/b.g"), false));
    }

    [Fact]
    public void The_global_excludes_file_named_in_gitconfig_is_read_with_its_tilde_expanded()
    {
        using var dir = new TempDir();
        Write(dir, "home/global-ignore", "*.tmp\n");
        Write(dir, "home/.gitconfig", "[Core]\n\tExcludesFile = \"~/global-ignore\" # the user's file\n");
        Write(dir, "repo/.git/config", "");
        IgnoreRules rules = IgnoreRules.ForFolder(dir.File("repo"), EnvFor(dir, dir.File("home")));

        Assert.True(rules.IsIgnored(dir.File("repo/x.tmp"), false));
    }

    [Fact]
    public void Without_a_setting_the_global_file_is_the_xdg_default()
    {
        using var dir = new TempDir();
        Write(dir, "home/.config/git/ignore", "*.xdg\n");
        Write(dir, "repo/.git/config", "");
        IgnoreRules rules = IgnoreRules.ForFolder(dir.File("repo"), EnvFor(dir, dir.File("home")));

        Assert.True(rules.IsIgnored(dir.File("repo/x.xdg"), false));
        Assert.False(rules.IsIgnored(dir.File("repo/x.other"), false));
    }

    [Fact]
    public void XDG_CONFIG_HOME_replaces_the_home_config_folder_for_the_default()
    {
        using var dir = new TempDir();
        Write(dir, "home/.config/git/ignore", "*.home\n");
        Write(dir, "xdg/git/ignore", "*.xdg\n");
        Write(dir, "repo/.git/config", "");
        IgnoreRules rules = IgnoreRules.ForFolder(dir.File("repo"), new GitEnvironment(dir.File("home"), dir.File("xdg")));

        Assert.True(rules.IsIgnored(dir.File("repo/x.xdg"), false));
        Assert.False(rules.IsIgnored(dir.File("repo/x.home"), false));
    }

    [Fact]
    public void A_setting_in_the_repository_config_wins_over_the_global_configs()
    {
        using var dir = new TempDir();
        Write(dir, "home/.gitconfig", "[core]\n\texcludesFile = ~/from-home\n");
        Write(dir, "home/from-home", "*.home\n");
        Write(dir, "repo/.git/config", "[core]\n\texcludesFile = from-repo\n");
        Write(dir, "repo/from-repo", "*.repo\n"); // a relative setting is resolved against the root of the repository
        IgnoreRules rules = IgnoreRules.ForFolder(dir.File("repo"), EnvFor(dir, dir.File("home")));

        Assert.True(rules.IsIgnored(dir.File("repo/x.repo"), false));
        Assert.False(rules.IsIgnored(dir.File("repo/x.home"), false));
    }

    [Fact]
    public void An_empty_excludes_setting_means_no_global_file()
    {
        using var dir = new TempDir();
        Write(dir, "home/.config/git/ignore", "*.xdg\n");
        Write(dir, "home/.gitconfig", "[core]\n\texcludesFile =\n");
        Write(dir, "repo/.git/config", "");
        IgnoreRules rules = IgnoreRules.ForFolder(dir.File("repo"), EnvFor(dir, dir.File("home")));

        Assert.False(rules.IsIgnored(dir.File("repo/x.xdg"), false));
    }

    [Fact]
    public void A_nested_repository_restarts_the_rules()
    {
        using var dir = new TempDir();
        Write(dir, "outer/.git/config", "");
        Write(dir, "outer/.gitignore", "*.o\n");
        Write(dir, "outer/inner/.git/config", "");
        Write(dir, "outer/inner/.gitignore", "*.z\n");
        Write(dir, "outer/inner/keep.o", "x");
        IgnoreRules rules = IgnoreRules.ForFolder(dir.File("outer"), EnvFor(dir));

        IgnoreRules inner = rules.Enter(dir.File("outer/inner"));

        Assert.True(rules.IsIgnored(dir.File("outer/main.o"), false));
        Assert.False(inner.IsIgnored(dir.File("outer/inner/keep.o"), false));
        Assert.True(inner.IsIgnored(dir.File("outer/inner/a.z"), false));
    }

    [Fact]
    public void A_nested_repository_below_the_search_folder_starts_its_rules_there()
    {
        using var dir = new TempDir();
        // The search folder is outside any repository, so its own .gitignore does not apply, and neither does one above a nested repository.
        Write(dir, "tree/.gitignore", "*.o\n");
        Write(dir, "tree/inner/.git/info/exclude", "*.e\n");
        IgnoreRules rules = IgnoreRules.ForFolder(dir.File("tree"), EnvFor(dir));
        IgnoreRules inner = rules.Enter(dir.File("tree/inner"));

        Assert.True(inner.IsIgnored(dir.File("tree/inner/a.e"), false));
        Assert.False(inner.IsIgnored(dir.File("tree/inner/a.o"), false));
        Assert.False(rules.IsIgnored(dir.File("tree/a.o"), false));
    }

    [Fact]
    public void A_worktree_reads_the_info_exclude_of_its_common_git_folder()
    {
        using var dir = new TempDir();
        Write(dir, "main/.git/info/exclude", "wt-only.txt\n");
        Write(dir, "main/.git/worktrees/wt/commondir", "../..\n");
        Write(dir, "wt/.git", "gitdir: ../main/.git/worktrees/wt\n");
        IgnoreRules rules = IgnoreRules.ForFolder(dir.File("wt"), EnvFor(dir));

        Assert.True(rules.IsIgnored(dir.File("wt/wt-only.txt"), false));
    }

    [Fact]
    public void A_worktree_without_a_commondir_reads_its_own_git_folder()
    {
        using var dir = new TempDir();
        Write(dir, "main/.git/info/exclude", "main-only.txt\n");
        Write(dir, "wt/.git", "gitdir: " + dir.File("main/.git") + "\n");
        IgnoreRules rules = IgnoreRules.ForFolder(dir.File("wt"), EnvFor(dir));

        Assert.True(rules.IsIgnored(dir.File("wt/main-only.txt"), false));
    }

    [Fact]
    public void The_case_rule_of_the_environment_is_used_for_the_patterns()
    {
        using var dir = new TempDir();
        Write(dir, "repo/.git/config", "");
        Write(dir, "repo/.gitignore", "README.md\n");
        GitEnvironment insensitive = EnvFor(dir) with { IgnoreCase = true };
        GitEnvironment sensitive = EnvFor(dir) with { IgnoreCase = false };

        Assert.True(IgnoreRules.ForFolder(dir.File("repo"), insensitive).IsIgnored(dir.File("repo/readme.md"), false));
        Assert.False(IgnoreRules.ForFolder(dir.File("repo"), sensitive).IsIgnored(dir.File("repo/readme.md"), false));
    }

    [SkippableFact]
    public void Walking_the_tree_as_git_does_matches_git_ls_files_for_a_varied_ignore_set()
    {
        Skip.IfNot(GitAvailable.Value, "git is not installed.");
        using var dir = new TempDir();
        string repo = dir.File("repo");
        string home = dir.File("home");
        WriteVariedTree(dir);

        RunGit(repo, home, null, "init", "-q", ".");
        File.WriteAllText(dir.File("repo/.git/info/exclude"), "ex.txt\n");
        Write(dir, "home/global-ignore", "*.glob\ngdir/\n");
        Write(dir, "home/.gitconfig", "[core]\n\texcludesFile = ~/global-ignore\n");

        string expected = RunGit(repo, home, null, "ls-files", "--others", "--exclude-standard", "-z");
        IReadOnlyList<string> gitFiles = expected.Split('\0', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).ToList();
        IReadOnlyList<string> ours = WalkNotIgnored(repo, IgnoreRules.ForFolder(repo, EnvFor(dir, home)));

        Assert.Equal(gitFiles, ours);
    }

    [SkippableTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void The_global_file_is_found_the_same_way_by_git_and_by_the_walk(int mode)
    {
        Skip.IfNot(GitAvailable.Value, "git is not installed.");
        using var dir = new TempDir();
        string repo = dir.File("repo");
        string home = dir.File("home");
        WriteVariedTree(dir);
        RunGit(repo, home, null, "init", "-q", ".");
        File.WriteAllText(dir.File("repo/.git/info/exclude"), "ex.txt\n");

        // Mode 0: a .gitconfig names the file. Mode 1: git's default location. Mode 2: the default location, named again by a -c option.
        const string globalText = "*.glob\ngdir/\n";
        string? option = null;
        if (mode == 0)
        {
            Write(dir, "home/global-ignore", globalText);
            Write(dir, "home/.gitconfig", "[core]\n\texcludesFile = ~/global-ignore\n");
        }
        else
        {
            Write(dir, "home/.config/git/ignore", globalText);
            option = mode == 2 ? "core.excludesFile=" + dir.File("home/.config/git/ignore") : null;
        }

        string expected = RunGit(repo, home, option, "ls-files", "--others", "--exclude-standard", "-z");
        IReadOnlyList<string> gitFiles = expected.Split('\0', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).ToList();
        IReadOnlyList<string> ours = WalkNotIgnored(repo, IgnoreRules.ForFolder(repo, EnvFor(dir, home)));

        Assert.Equal(gitFiles, ours);
    }

    /// <summary>Whether git can be started, checked once. The tests that compare with git are skipped without it.</summary>
    private static readonly Lazy<bool> GitAvailable = new(() =>
    {
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo("git", "--version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });
            if (process is null)
            {
                return false;
            }

            process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    });

    /// <summary>Gives the environment of a test: its own home, so the real one is never read.</summary>
    private static GitEnvironment EnvFor(TempDir dir, string? home = null)
    {
        return new GitEnvironment(home ?? dir.File("home"), null);
    }

    /// <summary>Writes a file, creating its folders. The path uses <c>/</c> between its parts.</summary>
    private static void Write(TempDir dir, string relative, string text)
    {
        string path = dir.File(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static void Folder(TempDir dir, string relative)
    {
        Directory.CreateDirectory(dir.File(relative));
    }

    /// <summary>
    /// A tree with several ignore files, folders that are ignored, and re-included names, for comparing with git. Only ASCII names are used, so
    /// that git's output needs no unquoting.
    /// </summary>
    private static void WriteVariedTree(TempDir dir)
    {
        Write(dir, "repo/.gitignore", "*.log\nbuild/\n!important.log\n/top.txt\ndocs/*.tmp\n**/cache\n[a-c]x.dat\n*.bak\n# comment\n\n!keep-me.glob\n");
        Write(dir, "repo/sub/.gitignore", "!keep.bak\nlocal/\n");
        Write(dir, "repo/sub/deep/.gitignore", "!keep.log\n");
        foreach (string file in new[]
        {
            "a.log", "important.log", "x/a.log", "build/out.o", "top.txt", "sub/top.txt", "docs/a.tmp", "docs/sub/b.tmp", "cache",
            "x/cache/y", "ax.dat", "dx.dat", "sub/keep.bak", "sub/other.bak", "sub/local/z.txt", "sub/deep/a.log", "sub/deep/keep.log",
            "sub/deep/plain.txt", "sub/deep/fake/cache/q", "docs/readme.md", "gfile.glob", "keep-me.glob", "gdir/inside.txt", "ex.txt",
            "keep-ex.txt", "plain/z.txt",
        })
        {
            Write(dir, "repo/" + file, "x");
        }
    }

    /// <summary>
    /// The files under a folder that the rules do not ignore, as paths with <c>/</c> between names, in ordinal order. Like a walker, it does not
    /// enter a folder that is ignored, and it leaves out the <c>.git</c> entry.
    /// </summary>
    private static IReadOnlyList<string> WalkNotIgnored(string root, IgnoreRules rules)
    {
        var found = new List<string>();
        var open = new Stack<(string Folder, IgnoreRules Rules)>();
        open.Push((root, rules));
        while (open.Count > 0)
        {
            (string folder, IgnoreRules current) = open.Pop();
            foreach (string entry in Directory.EnumerateFileSystemEntries(folder))
            {
                if (Path.GetFileName(entry) == ".git")
                {
                    continue;
                }

                bool isFolder = Directory.Exists(entry);
                if (current.IsIgnored(entry, isFolder))
                {
                    continue;
                }

                if (isFolder)
                {
                    open.Push((entry, current.Enter(entry)));
                }
                else
                {
                    found.Add(Path.GetRelativePath(root, entry).Replace(Path.DirectorySeparatorChar, '/'));
                }
            }
        }

        found.Sort(StringComparer.Ordinal);
        return found;
    }

    /// <summary>
    /// Runs git and gives its standard output. The environment is set so that the real home is not read: <c>HOME</c> is the given home, the
    /// XDG folder is not set, and the system config is off. A failed run fails the test with git's error text.
    /// </summary>
    private static string RunGit(string workingFolder, string home, string? configOption, params string[] args)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingFolder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        if (configOption is not null)
        {
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add(configOption);
        }

        foreach (string arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        start.Environment["HOME"] = home;
        start.Environment.Remove("XDG_CONFIG_HOME");
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("git could not be started");
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"git {string.Join(' ', args)} failed: {error}");
        return output;
    }
}
