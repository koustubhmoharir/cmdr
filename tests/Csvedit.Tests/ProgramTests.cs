using Csvedit.Tui;
using Shared.Core;

namespace Csvedit.Tests;

/// <summary>
/// The command line, through <see cref="Program.Run"/> with writers for stdout and stderr and fake delegates for the picker and the grid, so
/// that no terminal is started.
/// </summary>
public sealed class ProgramTests : IDisposable
{
    private const string Usage =
        "usage: csvedit <file>\n" +
        "       csvedit               pick a recently used file\n" +
        "       csvedit --version\n";

    private readonly List<string> _folders = [];

    [Fact]
    public void Version_prints_the_informational_version()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        int code = Run(["--version"], stdout, stderr);

        Assert.Equal(0, code);
        Assert.StartsWith("csvedit ", stdout.ToString(), StringComparison.Ordinal);
        Assert.Equal(string.Empty, stderr.ToString());
    }

    [Theory]
    [InlineData("--bogus")]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("data.csv", "extra.csv")]
    [InlineData("--version", "data.csv")]
    public void Usage_errors_print_usage_to_stderr_and_return_2(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        int code = Run(args, stdout, stderr);

        Assert.Equal(2, code);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal(Usage, stderr.ToString().Replace("\r\n", "\n"));
    }

    [Fact]
    public void No_arguments_show_the_picker_over_the_recent_list_and_run_no_grid()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        RecentFiles? shown = null;
        bool grid = false;

        int code = Run([], stdout, stderr, showPicker: recent => shown = recent, runDocument: (_, _) => grid = true, loadRecent: () => null);

        Assert.Equal(0, code);
        Assert.Null(shown);
        Assert.False(grid);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal(string.Empty, stderr.ToString());
    }

    [Fact]
    public void A_path_in_a_folder_that_does_not_exist_is_reported_and_exits_1_without_the_new_file_flow()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        string path = Path.Combine(NewFolder(), "missing-folder", "missing.csv");
        bool created = false;

        int code = Run([path], stdout, stderr, runNew: (_, _) => created = true);

        Assert.Equal(1, code);
        Assert.False(created);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal($"csvedit: {Path.GetFullPath(path)}: the folder does not exist\n", stderr.ToString().Replace("\r\n", "\n"));
    }

    [Fact]
    public void A_path_that_does_not_exist_in_an_existing_folder_runs_the_new_file_flow_with_its_full_path_and_exits_0()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        string path = Path.Combine(NewFolder(), "new.csv");
        string? created = null;
        bool recentLoaded = false;
        bool grid = false;

        int code = Run(
            [path],
            stdout,
            stderr,
            runDocument: (_, _) => grid = true,
            runNew: (full, loadRecent) =>
            {
                created = full;
                recentLoaded = loadRecent() is null;
            },
            loadRecent: () => null);

        Assert.Equal(0, code);
        Assert.Equal(Path.GetFullPath(path), created);
        Assert.True(recentLoaded);
        Assert.False(grid);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal(string.Empty, stderr.ToString());
    }

    [Fact]
    public void A_folder_is_reported_and_exits_1()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        string folder = NewFolder();

        int code = Run([folder], stdout, stderr);

        Assert.Equal(1, code);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal($"csvedit: {Path.GetFullPath(folder)}: is a directory\n", stderr.ToString().Replace("\r\n", "\n"));
    }

    [Fact]
    public void A_workbook_is_reported_as_a_workbook_and_exits_1_without_running_the_grid()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        bool grid = false;
        string path = WriteFile("book.csv", [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x00, 0x00]);

        int code = Run([path], stdout, stderr, runDocument: (_, _) => grid = true);

        Assert.Equal(1, code);
        Assert.False(grid);
        Assert.Equal(string.Empty, stdout.ToString());
        string error = stderr.ToString().Replace("\r\n", "\n");
        Assert.StartsWith($"csvedit: {Path.GetFullPath(path)}: The file is an Excel workbook", error, StringComparison.Ordinal);
        Assert.EndsWith("\n", error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_good_file_runs_the_grid_with_its_full_path_and_its_guessed_layout_and_is_recorded()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        string path = WriteFile("data.csv", "id,name\n1,Ann\n"u8.ToArray());
        OpenedCsv? opened = null;
        RecentFiles? recent = null;

        int code = Run([path], stdout, stderr, runDocument: (file, list) =>
        {
            opened = file;
            recent = list;
        });

        Assert.Equal(0, code);
        Assert.Equal(string.Empty, stderr.ToString());
        Assert.NotNull(opened);
        Assert.Equal(Path.GetFullPath(path), opened.Path);
        Assert.NotNull(opened.Guess.Layout);
        Assert.Null(recent);
    }

    // Runs the command line with the fakes: the picker and the grid record what they were given, and the recent list is the given one.
    private static int Run(
        string[] args,
        StringWriter stdout,
        StringWriter stderr,
        Action<RecentFiles?>? showPicker = null,
        Action<OpenedCsv, RecentFiles?>? runDocument = null,
        Func<RecentFiles?>? loadRecent = null,
        Action<string, Func<RecentFiles?>>? runNew = null) =>
        Program.Run(args, stdout, stderr, showPicker ?? (_ => { }), runDocument ?? ((_, _) => { }), loadRecent ?? (() => null), runNew ?? ((_, _) => { }));

    private string NewFolder()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"csvedit-program-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _folders.Add(dir);
        return dir;
    }

    private string WriteFile(string name, byte[] bytes)
    {
        string path = Path.Combine(NewFolder(), name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (string dir in _folders)
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
