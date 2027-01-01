using System.ComponentModel;
using System.Diagnostics;
using Cleanup.Core.Config;
using Shared.Core;

namespace Smgr.Tests;

// Nothing is started: the starts of AdminStart are stand-ins, on any system.
public sealed class AdminStartTests
{
    private sealed class Rig
    {
        public readonly List<ProcessStartInfo> Waited = [];
        public readonly List<ProcessStartInfo> Started = [];
        public readonly List<(string Tab, string? Argument)> Shown = [];
        public readonly StringWriter Errors = new();
        public bool Elevated, Windows;
        public string Program = Path.GetFullPath("smgr");
        public string Assembly = Path.GetFullPath("smgr.dll");
        public string Folder = Path.GetFullPath("work");
        public string? Session, OwnerClass, Running;
        public readonly HashSet<string> Absent = [];
        public int ExitCode;
        public Exception? Missing;
        /// <summary>What a start throws, by the number of the start.</summary>
        public Func<int, Exception?> Failure = _ => null;
        public AdminTarget? Restart;

        public AdminStart Admin() => new()
        {
            Elevated = Elevated,
            Windows = Windows,
            ProgramPath = Program,
            Assembly = Assembly,
            CurrentFolder = () => Folder,
            LocalData = Path.GetFullPath("local"),
            TerminalSession = () => Session,
            ConsoleOwnerClass = () => OwnerClass,
            RunningTerminal = () => Running,
            FileExists = path => !Absent.Contains(path),
            RunAndWait = start =>
            {
                Waited.Add(start);
                return Missing == null ? ExitCode : throw Missing;
            },
            Start = start =>
            {
                Started.Add(start);
                if (Failure(Started.Count) is { } failure) throw failure;
            },
        };

        public int Run(params string[] args) => Smgr.Program.Run(args, TextWriter.Null, Errors, (tab, argument) =>
        {
            Shown.Add((tab.Command, argument));
            return Restart;
        }, Admin());
    }

    /// <summary>For command lines that must start nothing.</summary>
    internal static AdminStart Untouched() => new()
    {
        Elevated = false,
        Windows = false,
        ProgramPath = Path.GetFullPath("smgr"),
        Assembly = null,
        CurrentFolder = () => throw new InvalidOperationException("Nothing is to be started."),
        LocalData = "",
        TerminalSession = () => null,
        ConsoleOwnerClass = () => null,
        RunningTerminal = () => null,
        FileExists = _ => false,
        RunAndWait = _ => throw new InvalidOperationException("Nothing is to be started."),
        Start = _ => throw new InvalidOperationException("Nothing is to be started."),
    };

    private const string Terminal = "CASCADIA_HOSTING_WINDOW_CLASS";

    [Theory]
    [InlineData]
    [InlineData("processes")]
    [InlineData("services")]
    [InlineData("cleanup")]
    public void With_the_option_sudo_runs_smgr_with_the_tab_and_without_the_option(params string[] tab)
    {
        var rig = new Rig { ExitCode = 7 };

        int code = rig.Run(["--admin", .. tab]);

        Assert.Equal(7, code);
        Assert.Empty(rig.Shown);
        var start = Assert.Single(rig.Waited);
        Assert.Equal("/usr/bin/sudo", start.FileName);
        Assert.False(start.UseShellExecute);
        Assert.Equal(["--", rig.Program, .. tab], start.ArgumentList);
    }

    [Fact]
    public void The_config_is_passed_as_the_full_path_and_a_bad_one_is_reported_before_any_start()
    {
        string folder = Directory.CreateTempSubdirectory("smgr-admin-").FullName;
        try
        {
            string config = Path.Combine(folder, "a; b \"c\".json");
            File.WriteAllText(config, "{ \"$schema\": \"" + CleanupConfig.SchemaUri + "\", \"version\": 1 }");
            var rig = new Rig();

            Assert.Equal(0, rig.Run("--admin", "cleanup", Path.GetRelativePath(Directory.GetCurrentDirectory(), config)));
            Assert.Equal(["--", rig.Program, "cleanup", config], Assert.Single(rig.Waited).ArgumentList);

            var bad = new Rig();
            Assert.Equal(1, bad.Run("--admin", "cleanup", Path.Combine(folder, "none.json")));
            Assert.Equal(2, bad.Run("--admin", "cleanup", "a", "b"));
            Assert.Empty(bad.Waited);
            Assert.Empty(bad.Started);
            Assert.Contains("does not exist.", bad.Errors.ToString());
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_elevated_smgr_runs_as_usual_with_the_option(bool windows)
    {
        var rig = new Rig { Elevated = true, Windows = windows };

        Assert.Equal(0, rig.Run("--admin", "services"));

        Assert.Equal(("services", null), Assert.Single(rig.Shown));
        Assert.Empty(rig.Waited);
        Assert.Empty(rig.Started);
    }

    [Fact]
    public void What_the_interface_asks_for_is_run_with_sudo_after_it()
    {
        var rig = new Rig { ExitCode = 5, Restart = new(FixedTab.Services, null) };

        Assert.Equal(5, rig.Run("processes"));

        Assert.Single(rig.Shown);
        Assert.Equal(["--", rig.Program, "services"], Assert.Single(rig.Waited).ArgumentList);
    }

    [Fact]
    public void A_missing_sudo_is_said()
    {
        var rig = new Rig { Missing = new Win32Exception(2) };

        Assert.Equal(1, rig.Run("--admin"));

        Assert.StartsWith("smgr: Cannot run sudo: ", rig.Errors.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Under_dotnet_the_assembly_goes_before_the_arguments()
    {
        var rig = new Rig { Program = Path.GetFullPath("dotnet"), Assembly = Path.GetFullPath("a folder/smgr.dll") };

        rig.Run("--admin", "services");

        Assert.Equal(["--", rig.Program, rig.Assembly, "services"], Assert.Single(rig.Waited).ArgumentList);
    }

    private static string[] Escaped(params string[] arguments) => [.. arguments.Select(argument => argument.Replace(";", "\\;"))];

    [Theory]
    [InlineData("1234", null)]
    [InlineData(null, Terminal)]
    public void In_Windows_Terminal_a_new_window_of_it_runs_smgr(string? session, string? owner)
    {
        var rig = new Rig
        {
            Windows = true, Session = session, OwnerClass = owner,
            Program = Path.GetFullPath("dot;net/dotnet.exe"), Assembly = Path.GetFullPath("my apps;x/smgr.dll"),
            Folder = Path.GetFullPath("a; \"b\""), Restart = null,
        };

        Assert.Equal(0, rig.Admin().Run(new(FixedTab.Cleanup, "c;\\d e \"f\".json"), rig.Errors));

        var start = Assert.Single(rig.Started);
        Assert.Equal(Path.Combine(Path.GetFullPath("local"), "Microsoft", "WindowsApps", "wt.exe"), start.FileName);
        Assert.Equal(("runas", true), (start.Verb, start.UseShellExecute));
        Assert.Equal(Escaped("-w", "new", "new-tab", "-d", rig.Folder, "--", rig.Program, rig.Assembly, "cleanup", "c;\\d e \"f\".json"),
            start.ArgumentList);
        Assert.Contains(start.ArgumentList, argument => argument.EndsWith("a\\; \"b\"", StringComparison.Ordinal));
        Assert.Empty(rig.Waited);
        Assert.Equal(string.Empty, rig.Errors.ToString());
    }

    [Theory]
    [InlineData(@"C:\Apps\Terminal\WindowsTerminal.exe", false, @"C:\Apps\Terminal\wt.exe")]
    [InlineData(@"C:\Apps\Terminal\WindowsTerminal.exe", true, @"C:\Apps\Terminal\WindowsTerminal.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\Terminal\WindowsTerminal.exe", false, "")]
    [InlineData(null, false, "")]
    public void The_new_window_is_opened_by_the_Terminal_that_runs_smgr(string? running, bool noWt, string expected)
    {
        var rig = new Rig { Windows = true, Session = "1", Running = running, Program = Path.GetFullPath("smgr.exe") };
        if (noWt) rig.Absent.Add(@"C:\Apps\Terminal\wt.exe");

        Assert.Equal(0, rig.Admin().Run(new(FixedTab.Cleanup, null), rig.Errors));

        string alias = Path.Combine(Path.GetFullPath("local"), "Microsoft", "WindowsApps", "wt.exe");
        Assert.Equal(expected.Length == 0 ? alias : expected, Assert.Single(rig.Started).FileName);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "ConsoleWindowClass")]
    public void Elsewhere_smgr_is_started_in_a_window_of_its_own(string? session, string? owner)
    {
        var rig = new Rig { Windows = true, Session = session, OwnerClass = owner, Program = Path.GetFullPath("a;b/smgr.exe") };

        Assert.Equal(0, rig.Run("--admin", "processes"));

        var start = Assert.Single(rig.Started);
        Assert.Equal((rig.Program, "runas", true, rig.Folder), (start.FileName, start.Verb, start.UseShellExecute, start.WorkingDirectory));
        Assert.Equal(ProcessWindowStyle.Normal, start.WindowStyle);
        Assert.Equal(["processes"], start.ArgumentList);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void When_Windows_Terminal_cannot_be_started_smgr_is_started_itself(bool missing)
    {
        var rig = new Rig
        {
            Windows = true, Session = "1", Program = Path.GetFullPath("smgr.exe"),
            Failure = start => start > 1 ? null : missing ? new Win32Exception(2) : new InvalidOperationException("no"),
        };

        Assert.Equal(0, rig.Run("--admin"));

        Assert.Equal(2, rig.Started.Count);
        Assert.Equal(rig.Program, rig.Started[1].FileName);
        Assert.Empty(rig.Started[1].ArgumentList);
        Assert.Equal(string.Empty, rig.Errors.ToString());
    }

    [Theory]
    [InlineData("1")]
    [InlineData(null)]
    public void A_refusal_is_not_followed_by_another_prompt(string? session)
    {
        var rig = new Rig { Windows = true, Session = session, Failure = _ => new Win32Exception(1223) };

        Assert.Equal(1, rig.Run("--admin"));

        Assert.Single(rig.Started);
        Assert.Equal("smgr: Administrator request cancelled." + Environment.NewLine, rig.Errors.ToString());
    }

    [Fact]
    public void Another_failure_of_both_starts_is_said()
    {
        var rig = new Rig { Windows = true, Session = "1", Failure = _ => new Win32Exception(5) };

        Assert.Equal(1, rig.Run("--admin"));

        Assert.Equal(2, rig.Started.Count);
        Assert.StartsWith("smgr: Cannot start smgr as administrator: ", rig.Errors.ToString(), StringComparison.Ordinal);
    }

    private static string? Home(FolderUser? user)
    {
        string? home = null;
        Program.UseHomeOf(user, value => home = value);
        return home;
    }

    [Fact]
    public void HOME_becomes_that_of_the_sudo_user_and_stays_without_one()
    {
        string home = Path.GetFullPath("home/joe");

        Assert.Equal(home, Home(new FolderUser(1000, 1000, "joe", home)));
        Assert.Null(Home(null));
        Assert.Null(Home(new FolderUser(1000, 1000, "joe", "")));
        Assert.Null(Home(new FolderUser(1000, 1000, "joe", "relative")));
    }
}
