namespace Smgr.Tests;

/// <summary>Where termex is looked for, and how it is started. Nothing is started.</summary>
public sealed class TermexLauncherTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("smgr-launcher-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Program(string folder, string name = "termex", bool runs = true)
    {
        Directory.CreateDirectory(Path.Combine(_root, folder));
        string file = Path.Combine(_root, folder, name);
        File.WriteAllText(file, "");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(file, runs ? UnixFileMode.UserRead | UnixFileMode.UserExecute : UnixFileMode.UserRead);
        return file;
    }

    private string Own => Path.Combine(_root, "own", "smgr");

    private string Paths(params string[] folders) => string.Join(Path.PathSeparator, folders.Select(folder => Path.Combine(_root, folder)));

    [Fact]
    public void The_one_beside_smgr_comes_before_the_one_on_the_path()
    {
        string beside = Program("own");
        Program("path");

        Assert.Equal(beside, new TermexLauncher(Own, Paths("path"), windows: false).Find());
    }

    [Fact]
    public void Without_one_beside_smgr_the_first_on_the_path_is_used()
    {
        string first = Program("second");
        Program("third");

        Assert.Equal(first, new TermexLauncher(Own, Paths("first", "second", "third"), windows: false).Find());
    }

    [Fact]
    public void A_file_that_cannot_run_and_a_relative_folder_are_passed_over()
    {
        if (OperatingSystem.IsWindows()) return;
        Program("plain", runs: false);

        Assert.Null(new TermexLauncher(Own, "." + Path.PathSeparator + Paths("plain"), windows: false).Find());
    }

    [Fact]
    public void On_Windows_the_program_is_termex_exe()
    {
        string program = Program("own", "termex.exe");

        Assert.Equal(program, new TermexLauncher(Own, null, windows: true).Find());
        Assert.Null(new TermexLauncher(Own, null, windows: false).Find());
    }

    [Fact]
    public void Without_any_there_is_none()
    {
        Assert.Null(new TermexLauncher(null, null, windows: false).Find());
        Assert.Null(new TermexLauncher(Own, Paths("path"), windows: false).Find());
    }

    [Fact]
    public void A_folder_is_shown_itself_a_file_by_its_folder_and_a_gone_path_not_at_all()
    {
        string file = Program("own");
        string folder = Path.Combine(_root, "own");

        Assert.Equal(folder, TermexLauncher.FolderOf(folder));
        Assert.Equal(folder, TermexLauncher.FolderOf(file));
        Assert.Null(TermexLauncher.FolderOf(Path.Combine(_root, "gone")));
    }

    [Fact]
    public void The_start_has_the_folder_as_its_only_argument_and_as_its_working_folder()
    {
        var start = TermexLauncher.Start("/opt/termex", _root);

        Assert.Equal("/opt/termex", start.FileName);
        Assert.Equal([_root], start.ArgumentList);
        Assert.Equal(_root, start.WorkingDirectory);
        Assert.False(start.UseShellExecute);
    }
}
