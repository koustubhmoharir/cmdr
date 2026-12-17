using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Shared.Core;
using Shared.Core.Tests.Config;

namespace Shared.Core.Tests.Search;

/// <summary>
/// The content search agrees with ripgrep on a varied tree: the same (file, line number) pairs for literal, case-insensitive, whole word and
/// regex patterns. The tree has CRLF lines, byte order marks, UTF-16, a binary file, a file with no final newline, and non-ASCII text. The
/// ripgrep command runs with no config, no ignore files and hidden files included, and the search includes ignored files to match it.
/// </summary>
public class ContentSearchRgTests
{
    /// <summary>The five patterns, with the ripgrep arguments and the query that match them.</summary>
    private static IEnumerable<object[]> Patterns()
    {
        yield return new object[] { new[] { "-F", "Exception" }, new SearchQuery("Exception", CaseSensitive: true, WholeWord: false, Regex: false) };
        yield return new object[] { new[] { "-F", "-i", "exception" }, new SearchQuery("exception", CaseSensitive: false, WholeWord: false, Regex: false) };
        yield return new object[] { new[] { "-F", "-w", "get" }, new SearchQuery("get", CaseSensitive: true, WholeWord: true, Regex: false) };
        yield return new object[] { new[] { "[A-Z][a-z]+Exception" }, new SearchQuery("[A-Z][a-z]+Exception", CaseSensitive: true, WholeWord: false, Regex: true) };
        yield return new object[] { new[] { @"\w+_t\b" }, new SearchQuery(@"\w+_t\b", CaseSensitive: true, WholeWord: false, Regex: true) };
    }

    [SkippableFact]
    public void Matches_agree_with_ripgrep_for_literal_and_regex_patterns()
    {
        Skip.IfNot(RipgrepAvailable(), "The rg command is not on PATH.");
        using var dir = new TempDir();
        BuildTree(dir.Path);

        foreach (object[] pattern in Patterns())
        {
            var rgArguments = (string[])pattern[0];
            var query = (SearchQuery)pattern[1];

            string[] expected = RipgrepLines(dir.Path, rgArguments);
            string[] actual = OurLines(dir.Path, query);

            // An empty expectation would pass for two empty results, so the pattern must find something in the tree.
            Assert.NotEmpty(expected);
            Assert.Equal(expected, actual);
        }
    }

    /// <summary>Writes the varied tree. Every file is written as bytes, so the byte order marks and line breaks are exact.</summary>
    private static void BuildTree(string root)
    {
        Write(root, "main.cs", Utf8("class Foo\r\n{\r\n    throw new InvalidArgumentException();\r\n    var x = my_t;\r\n}\r\n"));
        Write(root, "bom.txt", Concat(new byte[] { 0xEF, 0xBB, 0xBF }, Utf8("get value\nGET VALUE\nsome_t here\n")));
        Write(root, "utf16.txt", Concat(new byte[] { 0xFF, 0xFE }, Encoding.Unicode.GetBytes("ValueException get\nplain line\nfoo_t\n")));
        Write(root, "nofinal.txt", Utf8("bar get\nTimeoutException at end"));
        Write(root, "binary.dat", Concat(Utf8("Exception"), new byte[] { 0 }, Utf8(" get my_t\n")));
        Write(root, "nested/deeper/x.cs", Utf8("public class SecondException : Base {}\nget_t(\n"));
        Write(root, "nested/caf\u00e9.txt", Utf8("caf\u00e9 get Exception\nna\u00efve_t line\n"));
        Write(root, "invalid.txt", Concat(Utf8("Exception "), new byte[] { 0xFF }, Utf8(" get\n")));
        var lots = new StringBuilder();
        for (int i = 0; i < 100; i++)
        {
            lots.Append(i % 2 == 0 ? "x Exception\n" : "nothing\n");
        }

        Write(root, "nested/lots.txt", Utf8(lots.ToString()));
        Write(root, ".hidden/h.txt", Utf8("GetException get\n"));
    }

    private static void Write(string root, string name, byte[] bytes)
    {
        string path = Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static byte[] Concat(params byte[][] parts)
    {
        return parts.SelectMany(part => part).ToArray();
    }

    /// <summary>The (file, line number) pairs of the content search, as "file:line" in ordinal order.</summary>
    private static string[] OurLines(string root, SearchQuery pattern)
    {
        var query = new ContentQuery(pattern, IncludeIgnored: true);
        var options = new ContentSearchOptions
        {
            MaxLines = int.MaxValue,
            Git = new GitEnvironment(Path.Combine(Path.GetTempPath(), "no-such-home-" + Guid.NewGuid().ToString("N")), null),
        };
        ContentSearchRun? run = ContentSearch.Start(root, query, options, out string? error);
        Assert.Null(error);
        Assert.NotNull(run);
        run.Run();

        ContentSearchSnapshot snapshot = run.Snapshot();
        Assert.True(snapshot.Finished);
        return snapshot.Files
            .SelectMany(file => file.Lines.Select(line => $"{file.RelativePath}:{line.LineNumber}"))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// The (file, line number) pairs that ripgrep reports, as "file:line" in ordinal order. ripgrep runs in the tree, so its paths are
    /// relative to it, as the content search reports them.
    /// </summary>
    private static string[] RipgrepLines(string root, string[] patternArguments)
    {
        var start = new ProcessStartInfo("rg")
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in new[] { "--no-config", "--no-ignore", "--hidden", "-g", "!.git", "-n", "--no-heading", "--with-filename", "--color=never" })
        {
            start.ArgumentList.Add(argument);
        }

        foreach (string argument in patternArguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.ArgumentList.Add("--");
        start.ArgumentList.Add(".");

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("rg did not start.");
        string output = process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();

        // Exit status 1 means no match, which is an empty result here. Any other failure is reported by the assertion that follows.
        var lines = new List<string>();
        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.TrimEnd('\r').Split(':', 3);
            string path = parts[0].StartsWith("./", StringComparison.Ordinal) ? parts[0][2..] : parts[0];
            lines.Add($"{path}:{parts[1]}");
        }

        return lines.Order(StringComparer.Ordinal).ToArray();
    }

    private static bool RipgrepAvailable()
    {
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo("rg", "--version")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (process is null)
            {
                return false;
            }

            process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }
}
