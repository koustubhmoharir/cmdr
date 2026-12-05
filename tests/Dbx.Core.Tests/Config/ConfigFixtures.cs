using Dbx.Core.Config;
using Shared.Core;

namespace Dbx.Core.Tests.Config;

/// <summary>
/// Helpers shared by the configuration tests. <see cref="Parse"/> and <see cref="Check"/> take the text, so the fixed path is named in
/// messages but never read.
/// </summary>
internal static class ConfigFixtures
{
    /// <summary>The path the text-based entry points are given. It is never read.</summary>
    internal static readonly string FilePath = Path.Combine(Path.GetTempPath(), "dbx-config-tests", "dbx.json");

    /// <summary>The full path of <see cref="FilePath"/>, as the messages name it.</summary>
    internal static readonly string FullFilePath = Path.GetFullPath(FilePath);

    /// <summary>A connection that is valid on its own: a known provider and a connection string without secrets.</summary>
    internal const string GoodConnection = """ "provider": "Npgsql", "connectionString": "Host=postgres;Database=sk" """;

    /// <summary>A document with one connection named <c>c</c>, whose members are given (the text of the members, without braces).</summary>
    internal static string OneConnection(string members) => "{ \"connections\": { \"c\": { " + members + " } } }";

    /// <summary>A document with one connection named <c>c</c> that has the good members plus <paramref name="extra"/>.</summary>
    internal static string WithGoodConnection(string extra) => OneConnection(GoodConnection + ", " + extra);

    /// <summary>The configuration of the text; throws when it has an error.</summary>
    internal static DbxConfig Parse(string text) => DbxConfigFile.Parse(FilePath, text);

    /// <summary>The exception of a text that has an error. Fails the test when the text is valid.</summary>
    internal static DbxConfigException Fail(string text) => Assert.Throws<DbxConfigException>(() => DbxConfigFile.Parse(FilePath, text));

    /// <summary>The problems the configuration check reports for the text.</summary>
    internal static IReadOnlyList<ConfigCheckProblem> Check(string text) =>
        new DbxConfigCheck().Check(FilePath, text, CancellationToken.None);

    /// <summary>The message the exception of a document with the given first detail gives.</summary>
    internal static string MessageFor(string detail, int moreErrors = 0)
    {
        string suffix = moreErrors switch
        {
            0 => string.Empty,
            1 => " (and 1 more problem)",
            _ => $" (and {moreErrors} more problems)",
        };
        return $"Configuration file '{FullFilePath}': {detail}{suffix}";
    }

    /// <summary>Asserts that an error has the given detail, pointer and key flag.</summary>
    internal static void AssertError(ConfigCheckProblem problem, string detail, string? pointer, bool onKey)
    {
        Assert.Equal(ConfigCheckSeverity.Error, problem.Severity);
        Assert.Equal(detail, problem.Message);
        Assert.Equal(pointer, problem.Pointer);
        Assert.Equal(onKey, problem.OnKey);
    }

    /// <summary>Asserts that a warning has the given detail and pointer.</summary>
    internal static void AssertWarning(ConfigCheckProblem problem, string detail, string? pointer)
    {
        Assert.Equal(ConfigCheckSeverity.Warning, problem.Severity);
        Assert.Equal(detail, problem.Message);
        Assert.Equal(pointer, problem.Pointer);
        Assert.False(problem.OnKey);
    }

    /// <summary>
    /// Asserts that none of the secrets appears in the exception's message, detail or any problem. Each secret is a password value
    /// from the test input.
    /// </summary>
    internal static void AssertNoSecret(DbxConfigException exception, params string[] secrets)
    {
        var texts = new List<string> { exception.Message, exception.Detail };
        texts.AddRange(exception.Problems.Select(problem => problem.Message));
        foreach (string secret in secrets)
        {
            foreach (string text in texts)
            {
                Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
            }
        }
    }
}

/// <summary>A fresh temporary directory, deleted on disposal, for the tests that read a file.</summary>
internal sealed class TempConfigDirectory : IDisposable
{
    public TempConfigDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dbx-config-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    /// <summary>The full path of the directory.</summary>
    public string Path { get; }

    /// <summary>The full path of a file in the directory.</summary>
    public string File(string name) => System.IO.Path.Combine(Path, name);

    /// <summary>Writes the bytes to a file in the directory and returns its full path.</summary>
    public string Write(string name, byte[] bytes)
    {
        string full = File(name);
        System.IO.File.WriteAllBytes(full, bytes);
        return full;
    }

    /// <summary>Writes the text to a file in the directory as UTF-8 without a byte-order mark, and returns its full path.</summary>
    public string Write(string name, string text) => Write(name, new System.Text.UTF8Encoding(false).GetBytes(text));

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: a leftover temporary directory does not fail the test.
        }
    }
}
