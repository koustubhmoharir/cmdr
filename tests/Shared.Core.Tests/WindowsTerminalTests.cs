namespace Shared.Core.Tests;

public class WindowsTerminalTests
{
    [Theory]
    [InlineData("1", null, true)]
    [InlineData(null, WindowsTerminal.WindowClass, true)]
    [InlineData("", "ConsoleWindowClass", false)]
    [InlineData(null, null, false)]
    public void Windows_Terminal_is_known_by_its_variable_or_its_window(string? session, string? owner, bool expected) =>
        Assert.Equal(expected, WindowsTerminal.Detected(session, () => owner));

    private static readonly string Alias = Path.Combine("data", "Microsoft", "WindowsApps", "wt.exe");

    [Fact]
    public void The_escaping()
    {
        Assert.Equal("a\\;b\\;", WindowsTerminal.Escape("a;b;"));
        Assert.Equal("-x \"é\"", WindowsTerminal.Escape("-x \"é\""));
    }

    [Fact]
    public void A_standalone_Terminal_is_started_by_the_wt_in_its_own_folder()
    {
        const string Running = @"D:\Apps\Term Minal é\WindowsTerminal.exe";
        Assert.Equal(@"D:\Apps\Term Minal é\wt.exe", WindowsTerminal.ProgramPath("data", Running, path => path == @"D:\Apps\Term Minal é\wt.exe"));
    }

    [Fact]
    public void A_standalone_Terminal_without_its_wt_is_started_by_its_WindowsTerminal_exe()
    {
        const string Running = @"D:\Apps\Terminal\WindowsTerminal.exe";
        Assert.Equal(Running, WindowsTerminal.ProgramPath("data", Running, _ => false));
    }

    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsTerminal_1.2_x64__8wekyb3d8bbwe\WindowsTerminal.exe")]
    [InlineData(@"C:\program files\windowsapps\Microsoft.WindowsTerminal\WindowsTerminal.exe")]
    public void A_packaged_Terminal_is_started_by_the_alias(string running) =>
        Assert.Equal(Alias, WindowsTerminal.ProgramPath("data", running, _ => true));

    [Fact]
    public void A_Terminal_that_is_not_known_is_started_by_the_alias() =>
        Assert.Equal(Alias, WindowsTerminal.ProgramPath("data", null, _ => true));

    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\x\WindowsTerminal.exe", true)]
    [InlineData(@"C:\windowsapps\WindowsTerminal.exe", true)]
    [InlineData(@"C:\WindowsTerminal.exe", false)]
    [InlineData(@"C:\WindowsApps.old\WindowsTerminal.exe", false)]
    [InlineData(@"D:\Apps\Terminal\WindowsTerminal.exe", false)]
    public void A_packaged_path_has_a_WindowsApps_folder_in_any_case(string path, bool expected) =>
        Assert.Equal(expected, WindowsTerminal.IsPackaged(path));

    [Theory]
    [InlineData(@"D:\Apps\Terminal\WindowsTerminal.exe", true)]
    [InlineData(@"d:\apps\windowsterminal.EXE", true)]
    [InlineData("WindowsTerminal.exe", true)]
    [InlineData(@"D:\Apps\Terminal\wt.exe", false)]
    [InlineData(@"D:\WindowsTerminal.exe.bak\wt.exe", false)]
    public void The_program_is_WindowsTerminal_exe_in_any_folder_and_case(string path, bool expected) =>
        Assert.Equal(expected, WindowsTerminal.IsProgram(path));
}
