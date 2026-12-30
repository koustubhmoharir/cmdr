using System.ComponentModel;
using System.Diagnostics;
using Shared.Core;

namespace Cleanup.Core.Safety;

/// <summary>The answer of git about one item: clean means git ignores it and tracks nothing in it. Text says why it is not clean.</summary>
internal readonly record struct GitVerdict(bool Clean, string Text)
{
    public static GitVerdict Free { get; } = new(true, string.Empty);

    public static GitVerdict Refused(string text) => new(false, text);
}

/// <summary>Git's answers about items, behind one interface so that a scan can fetch them in a batch and the guard can ask one at a time.</summary>
internal interface IGitAnswers
{
    /// <summary>The verdict for one item. A verdict is never clean when git could not be asked.</summary>
    GitVerdict Check(string itemPath);
}

/// <summary>
/// Whether git ignores an item and tracks nothing in it. The repository is found from the item's <em>parent</em> folder, since an item may
/// hold a repository of its own. Items of one repository are asked together, with <c>check-ignore</c> and <c>ls-files</c>. Every failure, a
/// time limit, and git missing while the item may lie in a repository refuse the item. Git runs without its optional locks, and with what a
/// config could make it run or write switched off (see <see cref="StartInfo"/>), so that a repository cannot run code here, also as root.
/// </summary>
/// <param name="ceiling">A folder where the search for a <c>.git</c> above an item stops, or null to go up to the root. Tests stop at their own folder.</param>
internal sealed class GitState(string? ceiling = null) : IGitAnswers
{
    private static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(30);
    private const int ArgumentBatch = 200;

    private readonly object _lock = new();
    private readonly Dictionary<string, GitVerdict> _answers = new(PathComparison.Comparer);
    private readonly Dictionary<string, Repository> _repositories = new(PathComparison.Comparer);

    /// <summary>What is known about the repository of a parent folder: its top folder, or null when the folder is in none.</summary>
    private sealed record Repository(string? Top, string? Error);

    public GitVerdict Check(string itemPath)
    {
        lock (_lock)
        {
            if (!_answers.TryGetValue(itemPath, out GitVerdict verdict))
            {
                FetchLocked([itemPath]);
                verdict = _answers[itemPath];
            }

            return verdict;
        }
    }

    /// <summary>Fetches the verdicts of many items at once, one batch per repository. Later <see cref="Check"/> calls answer from the batch.</summary>
    public void Prefetch(IEnumerable<string> itemPaths)
    {
        lock (_lock)
        {
            FetchLocked(itemPaths.Where(path => !_answers.ContainsKey(path)).Distinct(PathComparison.Comparer).ToList());
        }
    }

    private void FetchLocked(IReadOnlyList<string> items)
    {
        // The items of one repository are asked together, whatever folders they are in.
        var byTop = new Dictionary<string, List<string>>(PathComparison.Comparer);
        var byParent = items.GroupBy(item => Path.GetDirectoryName(item) ?? string.Empty, PathComparison.Comparer);
        foreach (IGrouping<string, string> group in byParent)
        {
            Repository repository = RepositoryOf(group.Key);
            if (repository.Error is not null)
            {
                foreach (string item in group)
                {
                    _answers[item] = GitVerdict.Refused(repository.Error);
                }
            }
            else if (repository.Top is null)
            {
                foreach (string item in group)
                {
                    _answers[item] = GitVerdict.Free;
                }
            }
            else
            {
                if (!byTop.TryGetValue(repository.Top, out List<string>? together))
                {
                    byTop[repository.Top] = together = [];
                }

                together.AddRange(group);
            }
        }

        foreach ((string top, List<string> together) in byTop)
        {
            FetchRepository(top, together);
        }
    }

    /// <summary>The verdicts of the items of one repository, from one <c>check-ignore</c> and one <c>ls-files</c> in batches.</summary>
    private void FetchRepository(string top, IReadOnlyList<string> items)
    {
        var relative = items.Select(item => Path.GetRelativePath(top, item).Replace('\\', '/')).ToList();
        try
        {
            var ignored = IgnoredOf(top, relative);
            var tracked = TrackedOf(top, relative);
            StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            for (int i = 0; i < items.Count; i++)
            {
                // Tracked content is the specific refusal, and it is checked first: git may not call an ignored folder ignored once files in it are tracked.
                _answers[items[i]] = tracked.Any(path =>
                    path.Equals(relative[i], comparison) || path.StartsWith(relative[i] + "/", comparison))
                    ? GitVerdict.Refused("a file in it is tracked by git")
                    : !ignored.Contains(relative[i])
                        ? GitVerdict.Refused("git does not ignore it")
                        : GitVerdict.Free;
            }
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException)
        {
            foreach (string item in items)
            {
                _answers[item] = GitVerdict.Refused($"git could not answer: {ex.Message}");
            }
        }
    }

    private HashSet<string> IgnoredOf(string top, IReadOnlyList<string> relative)
    {
        var ignored = new HashSet<string>(StringComparer.Ordinal);
        foreach (IReadOnlyList<string> batch in Batches(relative))
        {
            string input = string.Concat(batch.Select(path => path + "\0"));
            (int exit, string output, string error) = Run(top, ["check-ignore", "-z", "--stdin"], input);
            if (exit is not 0 and not 1)
            {
                throw new IOException($"git check-ignore failed: {error.Trim()}");
            }

            foreach (string path in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                ignored.Add(path.TrimEnd('/'));
            }
        }

        return ignored;
    }

    private List<string> TrackedOf(string top, IReadOnlyList<string> relative)
    {
        var tracked = new List<string>();
        foreach (IReadOnlyList<string> batch in Batches(relative))
        {
            var arguments = new List<string> { "ls-files", "-z", "--" };
            string magic = OperatingSystem.IsWindows() ? ":(literal,icase)" : ":(literal)";
            arguments.AddRange(batch.Select(path => magic + path));
            (int exit, string output, string error) = Run(top, arguments, null);
            if (exit != 0)
            {
                throw new IOException($"git ls-files failed: {error.Trim()}");
            }

            tracked.AddRange(output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(path => path.Replace('\\', '/')));
        }

        return tracked;
    }

    private static IEnumerable<IReadOnlyList<string>> Batches(IReadOnlyList<string> paths)
    {
        for (int start = 0; start < paths.Count; start += ArgumentBatch)
        {
            yield return paths.Skip(start).Take(ArgumentBatch).ToList();
        }
    }

    /// <summary>The repository of a parent folder. A folder with no <c>.git</c> in it or above it has none.</summary>
    private Repository RepositoryOf(string parent)
    {
        if (_repositories.TryGetValue(parent, out Repository? known))
        {
            return known;
        }

        // Most items are in no repository, and then git is not started at all.
        string? entry = GitEntryAbove(parent);
        if (entry is null)
        {
            return _repositories[parent] = new Repository(null, null);
        }

        Repository found;
        try
        {
            (int exit, string output, string error) = Run(parent, ["rev-parse", "--show-toplevel"], null);
            found = exit == 0
                ? new Repository(output.TrimEnd('\r', '\n'), null)
                : new Repository(null, $"{entry} is above it, and git could not read that repository: {error.Trim()}");
        }
        catch (Win32Exception)
        {
            found = new Repository(null, "git is not available, and the folder may be in a repository");
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException)
        {
            found = new Repository(null, $"git could not tell whether the folder is in a repository: {ex.Message}");
        }

        _repositories[parent] = found;
        return found;
    }

    /// <summary>The nearest <c>.git</c> in a folder or above it, which says a repository may be there, or null when there is none.</summary>
    private string? GitEntryAbove(string folder)
    {
        for (string? current = folder; current is not null && !PathComparison.Comparer.Equals(current, ceiling); current = Path.GetDirectoryName(current))
        {
            string entry = Path.Combine(current, ".git");
            if (Path.Exists(entry))
            {
                return entry;
            }
        }

        return null;
    }

    /// <summary>Runs git in a folder with the arguments, and returns its exit code and output. Throws when git cannot be started or takes too long.</summary>
    private static (int Exit, string Output, string Error) Run(string folder, IReadOnlyList<string> arguments, string? input)
    {
        ProcessStartInfo start = StartInfo(folder, arguments);
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("git did not start.");
        return Finish(process, input);
    }

    /// <summary>
    /// How git is started. A config, of the repository or of the user, can name programs and files: the file system monitor and the hooks are
    /// switched off; no transport is allowed, so that a partial clone cannot fetch a missing object through a command of its config; and
    /// traces are off, which a user's config could point at any file.
    /// </summary>
    internal static ProcessStartInfo StartInfo(string folder, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(Program())
        {
            RedirectStandardInput = true,
            StandardInputEncoding = new System.Text.UTF8Encoding(false),
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        start.ArgumentList.Add("-C");
        start.ArgumentList.Add(folder);
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("core.fsmonitor=false");
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("core.hooksPath=/dev/null");
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        start.Environment["GIT_ALLOW_PROTOCOL"] = string.Empty;
        start.Environment["GIT_NO_LAZY_FETCH"] = "1";
        start.Environment["GIT_TRACE2"] = "0";
        start.Environment["GIT_TRACE2_PERF"] = "0";
        start.Environment["GIT_TRACE2_EVENT"] = "0";
        start.Environment.Remove("GIT_DIR");
        start.Environment.Remove("GIT_WORK_TREE");
        start.Environment.Remove("GIT_INDEX_FILE");
        return start;
    }

    // Git by its full path from the PATH. By its bare name a file named git in the current folder, which may be anybody's, would be taken first.
    private static string Program()
    {
        string name = OperatingSystem.IsWindows() ? "git.exe" : "git";
        foreach (string entry in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            string folder = entry.Trim('"');
            if (Path.IsPathFullyQualified(folder) && File.Exists(Path.Combine(folder, name)))
            {
                return Path.Combine(folder, name);
            }
        }

        throw new Win32Exception("git is not on the PATH.");
    }

    private static (int Exit, string Output, string Error) Finish(Process process, string? input)
    {
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        process.StandardInput.Write(input ?? string.Empty);
        process.StandardInput.Close();
        if (!process.WaitForExit(TimeLimit))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // It ended meanwhile.
            }

            throw new TimeoutException($"git took longer than {TimeLimit.TotalSeconds} seconds.");
        }

        process.WaitForExit();
        return (process.ExitCode, output.GetAwaiter().GetResult(), error.GetAwaiter().GetResult());
    }
}
