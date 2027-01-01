namespace Shared.Processes.Tests;

public class AncestorShellTests
{
    private static string? Find(params (int Id, int Parent, string Path, long Started)[] processes)
    {
        var byId = processes.ToDictionary(p => p.Id, p => new AncestorShell.ProcessFacts(p.Parent, p.Path, p.Started));
        return AncestorShell.Find(1, id => byId.GetValueOrDefault(id));
    }

    [Theory]
    [InlineData(@"C:\Program Files\PowerShell\7\pwsh.exe")]
    [InlineData(@"C:\Windows\System32\WindowsPowerShell\v1.0\PowerShell.EXE")]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    public void The_nearest_shell_above_is_found(string shell) =>
        Assert.Equal(shell, Find((1, 2, @"C:\termex.exe", 30), (2, 3, @"C:\dotnet.exe", 20), (3, 4, shell, 20), (4, 0, @"C:\cmd.exe", 1)));

    [Fact]
    public void An_ancestor_that_started_after_its_child_ends_the_walk() =>
        Assert.Null(Find((1, 2, "termex.exe", 10), (2, 3, "pwsh.exe", 20)));

    [Fact]
    public void A_shell_is_not_looked_for_beyond_eight_steps()
    {
        var chain = Enumerable.Range(1, 8).Select(i => (i, i + 1, i == 1 ? "termex.exe" : "a.exe", 100L - i)).ToList();
        Assert.Equal("cmd.exe", Find([.. chain, (9, 10, "cmd.exe", 1)]));
        Assert.Null(Find([.. chain, (9, 10, "a.exe", 2), (10, 0, "cmd.exe", 1)]));
    }

    [Fact]
    public void A_process_that_cannot_be_read_ends_the_walk() => Assert.Null(Find((1, 2, "termex.exe", 10)));

    [Fact]
    public void The_nearest_ancestor_that_is_wanted_is_found_and_the_shells_are_passed_over()
    {
        var byId = new Dictionary<int, AncestorShell.ProcessFacts>
        {
            [1] = new(2, @"C:\termex.exe", 40),
            [2] = new(3, @"C:\Windows\System32\OpenConsole.exe", 30),
            [3] = new(4, @"C:\Program Files\PowerShell\7\pwsh.exe", 20),
            [4] = new(0, @"C:\Program Files\WindowsApps\Terminal\WindowsTerminal.exe", 10),
            [5] = new(0, @"C:\Windows\System32\cmd.exe", 1),
        };
        bool IsTerminal(string path) => path.EndsWith("WindowsTerminal.exe", StringComparison.OrdinalIgnoreCase);

        Assert.Equal(@"C:\Program Files\WindowsApps\Terminal\WindowsTerminal.exe", AncestorShell.Find(1, id => byId.GetValueOrDefault(id), IsTerminal));
        Assert.Null(AncestorShell.Find(1, id => byId.GetValueOrDefault(id), path => path.EndsWith("nothing.exe", StringComparison.Ordinal)));
    }

    [Fact]
    public void The_wanted_walk_is_cut_at_a_parent_that_started_after_its_child()
    {
        var byId = new Dictionary<int, AncestorShell.ProcessFacts>
        {
            [1] = new(2, "termex.exe", 10),
            [2] = new(3, "OpenConsole.exe", 20),
            [3] = new(0, "WindowsTerminal.exe", 30),
        };

        Assert.Null(AncestorShell.Find(1, id => byId.GetValueOrDefault(id), path => path.EndsWith("WindowsTerminal.exe", StringComparison.Ordinal)));
    }
}
