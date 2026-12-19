using System.Reflection;
using Dbx;
using Dbx.Core.Config;

namespace Dbx.Tests;

public sealed class ProgramTests
{
    // A file with one error: the provider is not a known provider.
    private const string BrokenConfig = "{ \"connections\": { \"alpha\": { \"provider\": \"Oracle\", \"connectionString\": \"Host=x\" } } }";

    [Fact]
    public void Version_prints_dbx_and_the_informational_version()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        string version = typeof(Program).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

        int code = Program.Run(["--version"], stdout, stderr, _ => throw new InvalidOperationException("The user interface must not start."));

        Assert.Equal(0, code);
        Assert.Equal("dbx " + version + Environment.NewLine, stdout.ToString());
        Assert.Equal(string.Empty, stderr.ToString());
    }

    [Fact]
    public void Unknown_arguments_print_usage_to_stderr_and_return_2()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        int code = Program.Run(["--bogus"], stdout, stderr, _ => throw new InvalidOperationException("The user interface must not start."));

        Assert.Equal(2, code);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal(
            "usage: dbx [config.json]" + Environment.NewLine + "       dbx --version" + Environment.NewLine,
            stderr.ToString());
    }

    [Fact]
    public void Two_paths_print_usage_and_return_2()
    {
        var stderr = new StringWriter();

        int code = Program.Run(["a.json", "b.json"], new StringWriter(), stderr, _ => throw new InvalidOperationException("The user interface must not start."));

        Assert.Equal(2, code);
        Assert.Contains("usage: dbx [config.json]", stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void No_arguments_without_a_default_folder_report_it_and_return_1_without_starting_the_user_interface()
    {
        var stderr = new StringWriter();
        bool started = false;

        int code = Program.Run([], new StringWriter(), stderr, _ => started = true, defaultPath: () => null);

        Assert.Equal(1, code);
        Assert.False(started);
        Assert.Equal("dbx: no folder for the default configuration file; give a path" + Environment.NewLine, stderr.ToString());
    }

    [Fact]
    public void No_arguments_open_the_default_configuration_file()
    {
        WithFile(text: "{}", fileName: "default.json", path =>
        {
            DbxConfig? opened = null;

            int code = Program.Run([], new StringWriter(), new StringWriter(), config => opened = config, defaultPath: () => path);

            Assert.Equal(0, code);
            Assert.NotNull(opened);
            Assert.Equal(Path.GetFullPath(path), opened!.Path);
        });
    }

    [Fact]
    public void A_path_opens_that_configuration_file()
    {
        WithFile(text: "{ \"connections\": { \"alpha\": { \"provider\": \"Npgsql\", \"connectionString\": \"Host=postgres;Database=a\" } } }", fileName: "one.json", path =>
        {
            DbxConfig? opened = null;

            int code = Program.Run([path], new StringWriter(), new StringWriter(), config => opened = config);

            Assert.Equal(0, code);
            Assert.Equal(Path.GetFullPath(path), opened!.Path);
            Assert.Equal(["alpha"], opened.Connections.Select(connection => connection.Name));
        });
    }

    [Fact]
    public void A_path_to_a_missing_file_is_an_empty_configuration_and_the_user_interface_starts()
    {
        WithFile(text: null, fileName: "missing.json", path =>
        {
            DbxConfig? opened = null;

            int code = Program.Run([path], new StringWriter(), new StringWriter(), config => opened = config);

            Assert.Equal(0, code);
            Assert.NotNull(opened);
            Assert.Empty(opened!.Connections);
        });
    }

    [Fact]
    public void A_file_that_does_not_load_is_reported_with_the_way_to_edit_it_and_returns_1_without_starting_the_user_interface()
    {
        WithFile(BrokenConfig, "broken.json", path =>
        {
            var stderr = new StringWriter();
            bool started = false;

            int code = Program.Run([path], new StringWriter(), stderr, _ => started = true);

            string full = Path.GetFullPath(path);
            Assert.Equal(1, code);
            Assert.False(started);
            Assert.Equal(
                $"dbx: Configuration file '{full}': connection 'alpha': provider: unknown provider 'Oracle'; known providers are Microsoft.Data.SqlClient, Npgsql, Oracle.ManagedDataAccess.Client{Environment.NewLine}dbx: edit it with: termex {path}{Environment.NewLine}",
                stderr.ToString());
        });
    }

    [Fact]
    public void A_default_file_that_does_not_load_is_reported_the_same_way()
    {
        WithFile(BrokenConfig, "default-broken.json", path =>
        {
            var stderr = new StringWriter();

            int code = Program.Run([], new StringWriter(), stderr, _ => throw new InvalidOperationException("The user interface must not start."), () => path);

            Assert.Equal(1, code);
            Assert.EndsWith($"dbx: edit it with: termex {path}{Environment.NewLine}", stderr.ToString(), StringComparison.Ordinal);
        });
    }

    /// <summary>Writes a file in a new folder for the test, runs the action with its path, and removes the folder.</summary>
    /// <param name="text">The file's text, or null for no file.</param>
    /// <param name="fileName">The file's name.</param>
    /// <param name="action">Runs with the path.</param>
    private static void WithFile(string? text, string fileName, Action<string> action)
    {
        string folder = Path.Combine(Path.GetTempPath(), "dbx-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, fileName);
        try
        {
            if (text is not null)
            {
                File.WriteAllText(path, text);
            }

            action(path);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
