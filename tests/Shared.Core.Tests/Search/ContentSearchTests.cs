using System.Diagnostics;
using System.Runtime.Versioning;
using Shared.Core;
using Shared.Core.Tests.Config;

namespace Shared.Core.Tests.Search;

/// <summary>
/// The content search of a folder tree: the walk, the rules that skip files and folders, the line cap, cancellation, the snapshots, and
/// the two file system paths (libc on Linux, managed elsewhere). The expectations are written out by hand.
/// </summary>
public class ContentSearchTests
{
    /// <summary>Starts and runs a search of the folder, and returns its final snapshot.</summary>
    private static ContentSearchSnapshot Search(
        string folder,
        string text,
        ContentSearchOptions? options = null,
        string include = "",
        string exclude = "",
        bool includeIgnored = false,
        bool caseSensitive = false)
    {
        ContentSearchRun run = StartRun(folder, text, options, include, exclude, includeIgnored, caseSensitive);
        run.Run();
        return run.Snapshot();
    }

    private static ContentSearchRun StartRun(
        string folder,
        string text,
        ContentSearchOptions? options = null,
        string include = "",
        string exclude = "",
        bool includeIgnored = false,
        bool caseSensitive = false,
        bool regex = false)
    {
        var query = new ContentQuery(new SearchQuery(text, caseSensitive, false, regex), include, exclude, includeIgnored);
        ContentSearchRun? run = ContentSearch.Start(folder, query, options ?? Options(managedIo: false), out string? error);
        Assert.Null(error);
        return Assert.IsType<ContentSearchRun>(run);
    }

    /// <summary>The options of a test: the file system path chosen, and a git environment with no global ignore files.</summary>
    private static ContentSearchOptions Options(bool managedIo, int maxLines = ContentSearch.DefaultMaxLines)
    {
        return new ContentSearchOptions
        {
            ManagedIo = managedIo,
            MaxLines = maxLines,
            Git = NoGlobalIgnores(),
        };
    }

    /// <summary>A git environment whose home folder does not exist, so that the real user's global ignore file is never read.</summary>
    private static GitEnvironment NoGlobalIgnores()
    {
        return new GitEnvironment(Path.Combine(Path.GetTempPath(), "no-such-home-" + Guid.NewGuid().ToString("N")), null);
    }

    /// <summary>Each matching line as "file|line|text|start+length,...", in the order of the snapshot.</summary>
    private static string[] Describe(ContentSearchSnapshot snapshot)
    {
        return snapshot.Files
            .SelectMany(file => file.Lines.Select(line =>
                $"{file.RelativePath}|{line.LineNumber}|{line.Text}|{string.Join(",", line.Matches.Select(m => $"{m.Start}+{m.Length}"))}"))
            .ToArray();
    }

    private static string[] Paths(ContentSearchSnapshot snapshot)
    {
        return snapshot.Files.Select(file => file.RelativePath).ToArray();
    }

    /// <summary>Writes a text file, creating its folders. The name uses '/' between its parts.</summary>
    private static void Write(TempDir dir, string name, string text)
    {
        string path = dir.File(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static void WriteBytes(TempDir dir, string name, byte[] bytes)
    {
        string path = dir.File(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    /// <summary>The user is root, so file modes do not stop a read. The unreadable-entry tests then have nothing to test.</summary>
    private static bool RunningAsRoot()
    {
        return OperatingSystem.IsLinux() && LinuxNative.GetEffectiveUserId() == 0;
    }

    /// <summary>Creates a FIFO with the mkfifo command. False when the command is not available or fails.</summary>
    private static bool TryMakeFifo(string path)
    {
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo("mkfifo", path)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (process is null)
            {
                return false;
            }

            process.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Matches_across_nested_folders_have_their_paths_lines_and_order(bool managedIo)
    {
        Skip.IfNot(managedIo || OperatingSystem.IsLinux(), "The libc path is Linux only.");
        using var dir = new TempDir();
        Write(dir, "a.txt", "alpha foo\nbeta\nfoo gamma\n");
        Write(dir, "B.txt", "foo B\n");
        Write(dir, "sub/b.txt", "nothing\nfoo\n");
        Write(dir, "sub/deep/c.log", "x foo y\n");
        Write(dir, "z.md", "no match here\n");
        Write(dir, ".env", "FOO=1\n");

        ContentSearchSnapshot snapshot = Search(dir.Path, "foo", Options(managedIo));

        Assert.Equal(
            new[]
            {
                ".env|1|FOO=1|0+3",
                "a.txt|1|alpha foo|6+3",
                "a.txt|3|foo gamma|0+3",
                "B.txt|1|foo B|0+3",
                "sub/b.txt|2|foo|0+3",
                "sub/deep/c.log|1|x foo y|2+3",
            },
            Describe(snapshot));
        Assert.Equal(6, snapshot.MatchedLines);
        Assert.Equal(6, snapshot.FilesSearched);
        Assert.Equal(0, snapshot.BinaryFiles);
        Assert.False(snapshot.Truncated);
        Assert.False(snapshot.TimedOut);
        Assert.True(snapshot.Finished);
    }

    [SkippableFact]
    public void Both_file_system_paths_give_the_same_files_and_lines()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "The libc path is Linux only.");
        using var dir = new TempDir();
        for (int i = 0; i < 30; i++)
        {
            Write(dir, $"d{i % 4}/f{i}.txt", $"line one\nfoo {i}\nfoo\n{new string('y', i * 7)}\n");
        }

        ContentSearchSnapshot libc = Search(dir.Path, "FOO", Options(managedIo: false), caseSensitive: false);
        ContentSearchSnapshot managed = Search(dir.Path, "FOO", Options(managedIo: true), caseSensitive: false);

        Assert.Equal(Describe(managed), Describe(libc));
        Assert.Equal(Paths(managed), Paths(libc));
        Assert.Equal(managed.FilesSearched, libc.FilesSearched);
        Assert.Equal(60, libc.MatchedLines);
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Git_folder_and_git_file_are_never_searched(bool managedIo)
    {
        Skip.IfNot(managedIo || OperatingSystem.IsLinux(), "The libc path is Linux only.");
        using var dir = new TempDir();
        Write(dir, ".git/config", "foo\n");
        Write(dir, "plain.txt", "foo\n");
        Write(dir, "module/.git", "gitdir: nowhere\n");
        Write(dir, "module/inside.txt", "foo\n");

        ContentSearchSnapshot snapshot = Search(dir.Path, "foo", Options(managedIo));

        Assert.Equal(new[] { "module/inside.txt", "plain.txt" }, Paths(snapshot));
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void File_and_folder_links_are_not_followed(bool managedIo)
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "Links are created with symbolic links, which these tests use on Linux only.");
        using var dir = new TempDir();
        Write(dir, "plain.txt", "foo\n");
        Write(dir, "real/inside.txt", "foo\n");
        File.CreateSymbolicLink(dir.File("link-folder"), dir.File("real"));
        File.CreateSymbolicLink(dir.File("link-file.txt"), dir.File("real/inside.txt"));

        ContentSearchSnapshot snapshot = Search(dir.Path, "foo", Options(managedIo));

        Assert.Equal(new[] { "plain.txt", "real/inside.txt" }, Paths(snapshot));
        Assert.Equal(2, snapshot.FilesSearched);
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_fifo_is_skipped_without_blocking(bool managedIo)
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "A FIFO is made with mkfifo, which these tests use on Linux only.");
        using var dir = new TempDir();
        Write(dir, "ok.txt", "foo\n");
        string fifo = dir.File("pipe");
        Skip.IfNot(TryMakeFifo(fifo), "The mkfifo command is not available.");

        // A regression that opened the FIFO would block forever, so the search runs on another thread and the test fails instead.
        Task<ContentSearchSnapshot> search = Task.Run(() => Search(dir.Path, "foo", Options(managedIo)));
        Assert.True(search.Wait(TimeSpan.FromSeconds(30)), "The search blocked on the FIFO.");

        Assert.Equal(new[] { "ok.txt" }, Paths(search.Result));
        Assert.True(search.Result.Finished);
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    [SupportedOSPlatform("linux")]
    public void Unreadable_file_and_folder_are_skipped(bool managedIo)
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "File modes are Linux only here.");
        Skip.If(RunningAsRoot(), "A user who is root reads any file, so there is nothing unreadable to skip.");
        using var dir = new TempDir();
        Write(dir, "open.txt", "foo\n");
        Write(dir, "sealed.txt", "foo\n");
        Write(dir, "locked/secret.txt", "foo\n");
        string locked = dir.File("locked");
        string sealedFile = dir.File("sealed.txt");
        try
        {
            File.SetUnixFileMode(sealedFile, UnixFileMode.None);
            File.SetUnixFileMode(locked, UnixFileMode.None);

            ContentSearchSnapshot snapshot = Search(dir.Path, "foo", Options(managedIo));

            Assert.Equal(new[] { "open.txt" }, Paths(snapshot));
            Assert.Equal(1, snapshot.FilesSearched);
            Assert.True(snapshot.Finished);
        }
        finally
        {
            // Restored so that the temporary folder can be deleted.
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.SetUnixFileMode(sealedFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Gitignore_is_respected_inside_a_repository_and_include_ignored_searches_it(bool managedIo)
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File(".git"));
        Write(dir, ".git/config", "foo\n");
        Write(dir, ".gitignore", "ignored.log\nbuild/\n");
        Write(dir, "keep.txt", "foo\n");
        Write(dir, "ignored.log", "foo\n");
        Write(dir, "build/out.txt", "foo\n");
        Write(dir, "src/app.txt", "foo\n");

        ContentSearchSnapshot respected = Search(dir.Path, "foo", Options(managedIo));
        ContentSearchSnapshot included = Search(dir.Path, "foo", Options(managedIo), includeIgnored: true);

        Assert.Equal(new[] { "keep.txt", "src/app.txt" }, Paths(respected));
        Assert.Equal(new[] { "build/out.txt", "ignored.log", "keep.txt", "src/app.txt" }, Paths(included));
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Include_and_exclude_globs_select_files(bool managedIo)
    {
        using var dir = new TempDir();
        Write(dir, "a.cs", "foo\n");
        Write(dir, "b.txt", "foo\n");
        Write(dir, "docs/readme.md", "foo\n");
        Write(dir, "docs/deep/x.cs", "foo\n");
        Write(dir, "bin/y.cs", "foo\n");
        Write(dir, "tests/t.cs", "foo\n");

        Assert.Equal(
            new[] { "a.cs", "bin/y.cs", "docs/deep/x.cs", "tests/t.cs" },
            Paths(Search(dir.Path, "foo", Options(managedIo), include: "*.cs")));
        Assert.Equal(
            new[] { "a.cs", "docs/deep/x.cs", "tests/t.cs" },
            Paths(Search(dir.Path, "foo", Options(managedIo), include: "*.cs", exclude: "bin")));
        Assert.Equal(
            new[] { "a.cs", "b.txt", "bin/y.cs", "docs/readme.md", "tests/t.cs" },
            Paths(Search(dir.Path, "foo", Options(managedIo), exclude: "docs/deep")));
        Assert.Equal(
            new[] { "docs/deep/x.cs", "docs/readme.md" },
            Paths(Search(dir.Path, "foo", Options(managedIo), include: "docs/**")));
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Excluded_folders_are_not_entered(bool managedIo)
    {
        using var dir = new TempDir();
        Write(dir, "c.txt", "foo\n");
        Write(dir, "keep/a.txt", "foo\n");
        Write(dir, "skip/b.txt", "foo\n");
        ContentSearchOptions options = Options(managedIo) with { ExcludedFolders = [dir.File("skip")] };

        ContentSearchSnapshot snapshot = Search(dir.Path, "foo", options);

        Assert.Equal(new[] { "c.txt", "keep/a.txt" }, Paths(snapshot));
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cap_stops_at_max_lines_and_reports_truncated(bool managedIo)
    {
        using var dir = new TempDir();
        Write(dir, "big.txt", "foo 1\nfoo 2\nfoo 3\nfoo 4\nfoo 5\nfoo 6\n");

        ContentSearchSnapshot snapshot = Search(dir.Path, "foo", Options(managedIo, maxLines: 5));

        Assert.Equal(
            new[]
            {
                "big.txt|1|foo 1|0+3",
                "big.txt|2|foo 2|0+3",
                "big.txt|3|foo 3|0+3",
                "big.txt|4|foo 4|0+3",
                "big.txt|5|foo 5|0+3",
            },
            Describe(snapshot));
        Assert.Equal(5, snapshot.MatchedLines);
        Assert.True(snapshot.Truncated);
        Assert.True(snapshot.Finished);
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Max_lines_equal_to_the_total_is_not_truncated(bool managedIo)
    {
        using var dir = new TempDir();
        Write(dir, "big.txt", "foo 1\nfoo 2\nfoo 3\nfoo 4\nfoo 5\nfoo 6\n");
        Write(dir, "other.txt", "nothing here\n");

        ContentSearchSnapshot snapshot = Search(dir.Path, "foo", Options(managedIo, maxLines: 6));

        Assert.Equal(6, snapshot.MatchedLines);
        Assert.Equal(6, Describe(snapshot).Length);
        Assert.False(snapshot.Truncated);
        Assert.True(snapshot.Finished);
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_match_in_another_file_past_the_cap_truncates_the_results(bool managedIo)
    {
        using var dir = new TempDir();
        Write(dir, "big.txt", "foo 1\nfoo 2\nfoo 3\nfoo 4\nfoo 5\nfoo 6\n");
        Write(dir, "more.txt", "foo again\n");

        ContentSearchSnapshot snapshot = Search(dir.Path, "foo", Options(managedIo, maxLines: 6));

        // Which of the two files reaches the cap first depends on the order of the folder, so only the counts are fixed.
        Assert.Equal(6, snapshot.MatchedLines);
        Assert.Equal(6, snapshot.Files.Sum(file => file.Lines.Count));
        Assert.True(snapshot.Truncated);
        Assert.True(snapshot.Finished);
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Binary_files_are_counted_and_not_listed(bool managedIo)
    {
        using var dir = new TempDir();
        WriteBytes(dir, "data.bin", [.. "foo\0bar\n"u8]);
        Write(dir, "text.txt", "foo\n");

        ContentSearchSnapshot snapshot = Search(dir.Path, "foo", Options(managedIo));

        Assert.Equal(new[] { "text.txt" }, Paths(snapshot));
        Assert.Equal(1, snapshot.BinaryFiles);
        Assert.Equal(2, snapshot.FilesSearched);
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_file_with_a_line_longer_than_the_limit_is_counted(bool managedIo)
    {
        using var dir = new TempDir();
        Write(dir, "long.txt", "foo\n" + new string('x', 40) + "\nfoo\n");
        Write(dir, "short.txt", "foo\n");
        ContentSearchOptions options = Options(managedIo) with { MaxLineUnits = 10 };

        ContentSearchSnapshot snapshot = Search(dir.Path, "foo", options);

        Assert.Equal(
            new[] { "long.txt|1|foo|0+3", "short.txt|1|foo|0+3" },
            Describe(snapshot));
        Assert.Equal(1, snapshot.LongLineFiles);
        Assert.False(snapshot.Truncated);
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Invalid_or_blank_queries_give_no_run(bool managedIo)
    {
        using var dir = new TempDir();
        Write(dir, "a.txt", "foo\n");
        var invalid = new ContentQuery(new SearchQuery("(", false, false, true));
        var blank = new ContentQuery(new SearchQuery(string.Empty, false, false, false));

        Assert.Null(ContentSearch.Start(dir.Path, invalid, Options(managedIo), out string? invalidError));
        Assert.Equal("invalid pattern", invalidError);
        Assert.Null(ContentSearch.Start(dir.Path, blank, Options(managedIo), out string? blankError));
        Assert.Null(blankError);
    }

    [Fact]
    public void A_run_runs_once()
    {
        using var dir = new TempDir();
        Write(dir, "a.txt", "foo\n");
        ContentSearchRun run = StartRun(dir.Path, "foo", Options(managedIo: false));
        run.Run();

        Assert.Throws<InvalidOperationException>(() => run.Run());
        Assert.True(run.Snapshot().Finished);
    }

    [Fact]
    public void A_cancelled_run_throws_and_keeps_its_results_readable()
    {
        using var dir = new TempDir();
        Write(dir, "a.txt", "foo\n");
        ContentSearchRun run = StartRun(dir.Path, "foo", Options(managedIo: false));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => run.Run(cancellation.Token));

        ContentSearchSnapshot snapshot = run.Snapshot();
        Assert.False(snapshot.Finished);
        Assert.Empty(snapshot.Files);
    }

    [Fact]
    public void Cancelling_during_the_walk_throws_and_keeps_the_files_merged_before()
    {
        using var dir = new TempDir();
        Write(dir, "a.txt", "foo\n");
        Write(dir, "sub/b.txt", "foo\n");
        using var cancellation = new CancellationTokenSource();
        ContentSearchOptions options = Options(managedIo: false) with
        {
            Threads = 1,
            BeforeFile = path =>
            {
                if (path == "sub/b.txt")
                {
                    cancellation.Cancel();
                }
            },
        };
        ContentSearchRun run = StartRun(dir.Path, "foo", options);

        Assert.Throws<OperationCanceledException>(() => run.Run(cancellation.Token));

        // With one worker the root's files are searched before its subfolder is taken, so a.txt is merged and b.txt is not.
        ContentSearchSnapshot snapshot = run.Snapshot();
        Assert.Equal(new[] { "a.txt" }, Paths(snapshot));
        Assert.False(snapshot.Finished);
    }

    [Fact]
    public void A_snapshot_taken_while_a_worker_is_held_shows_the_files_merged_so_far()
    {
        using var dir = new TempDir();
        Write(dir, "a.txt", "foo\n");
        Write(dir, "sub/b.txt", "foo\n");
        using var reached = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        ContentSearchOptions options = Options(managedIo: false) with
        {
            Threads = 1,
            BeforeFile = path =>
            {
                if (path == "sub/b.txt")
                {
                    reached.Set();
                    release.Wait();
                }
            },
        };
        ContentSearchRun run = StartRun(dir.Path, "foo", options);
        Task running = Task.Run(() => run.Run());

        Assert.True(reached.Wait(TimeSpan.FromSeconds(30)), "The worker never reached the second file.");
        ContentSearchSnapshot during = run.Snapshot();
        release.Set();
        Assert.True(running.Wait(TimeSpan.FromSeconds(30)), "The run did not finish after the worker was released.");

        Assert.Equal(new[] { "a.txt" }, Paths(during));
        Assert.False(during.Finished);
        ContentSearchSnapshot after = run.Snapshot();
        Assert.Equal(new[] { "a.txt", "sub/b.txt" }, Paths(after));
        Assert.True(after.Finished);
    }

    [Fact]
    public void Details_are_read_once_for_each_kept_file()
    {
        using var dir = new TempDir();
        Write(dir, "a.txt", "foo\n");
        Write(dir, "b.txt", "foo\n");
        int reads = 0;
        ContentSearchOptions options = Options(managedIo: false) with
        {
            ReadDetails = entry =>
            {
                reads++;
                return entry with { Size = 42 };
            },
        };
        ContentSearchRun run = StartRun(dir.Path, "foo", options);
        run.Run();

        ContentSearchSnapshot first = run.Snapshot();
        ContentSearchSnapshot second = run.Snapshot();

        Assert.Equal(2, reads);
        Assert.All(first.Files, file => Assert.Equal(42, file.Entry.Size));
        Assert.All(second.Files, file => Assert.Equal(42, file.Entry.Size));
    }

    [Fact]
    public void A_regex_timeout_stops_the_run_normally_and_says_so()
    {
        // The lookahead makes the backtracking engine run, and the line holds the required literal y without a match, so the
        // nested quantifiers backtrack until the one second timeout. The run then ends by itself, without an exception.
        using var dir = new TempDir();
        Write(dir, "pathological.txt", "y" + new string('x', 60) + "\n");
        ContentSearchRun run = StartRun(dir.Path, @"(?=.)(x+x+)+y", options: Options(managedIo: false), caseSensitive: true, regex: true);

        run.Run();

        ContentSearchSnapshot snapshot = run.Snapshot();
        Assert.True(snapshot.TimedOut);
        Assert.True(snapshot.Finished);
        Assert.False(snapshot.Truncated);
    }

    [Fact]
    public void Search_of_a_folder_that_does_not_exist_finds_nothing()
    {
        using var dir = new TempDir();
        string missing = dir.File("missing");

        ContentSearchSnapshot snapshot = Search(missing, "foo", Options(managedIo: false));

        Assert.Empty(snapshot.Files);
        Assert.True(snapshot.Finished);
    }
}
