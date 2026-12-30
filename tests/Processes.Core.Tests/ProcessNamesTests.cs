namespace Processes.Core.Tests;

public class ProcessNamesTests
{
    private static string Title(string commandLine, string? program = null, string name = "n", string? service = null) =>
        ProcessNames.Title(Make.Info(5, name: name, args: commandLine.Split('|'), program: program, service: service));

    [Theory]
    [InlineData("x", "/usr/bin/vim", "vim")]
    [InlineData("/opt/bin/htop|-d", null, "htop")]
    [InlineData("-bash", null, "bash")]
    [InlineData("claude|--x", "/home/joe/.local/share/claude/versions/2.1.358", "claude")]
    [InlineData("python3|a.py", "/usr/bin/python3.12", "python3 a.py")]
    [InlineData("-sh", "/usr/bin/dash", "sh")]
    [InlineData("/bin/ls|-l", "/usr/bin/busybox", "ls")]
    [InlineData("other name|-l", "/usr/bin/2.0", "2.0")]
    [InlineData("other|-l", "/usr/bin/app", "app")]
    [InlineData("C:\\Tools\\Code.EXE|--x", null, "Code")]
    [InlineData("x", "C:/Program Files/app.exe", "app")]
    [InlineData("x", "\\SystemRoot\\System32\\smss.exe", "smss")]
    public void The_program_name_comes_from_the_program_or_the_first_argument(string commandLine, string? program, string expected) =>
        Assert.Equal(expected, Title(commandLine, program));

    [Fact]
    public void An_exited_process_says_so() => Assert.Equal("node (exited)",
        ProcessNames.Title(Make.Info(5, name: "node", service: "web") with { Exited = true }));

    [Fact]
    public void A_linux_path_is_not_split_at_a_backslash() => Assert.Equal("a\\b", Title("x", "/usr/bin/a\\b"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Without_program_and_arguments_the_name_is_taken(string? first)
    {
        var info = Make.Info(5, name: "MainThread", args: first is null ? null : [first]);

        Assert.Equal("MainThread", ProcessNames.Title(info));
    }

    [Theory]
    [InlineData("nginx: worker process", "/usr/sbin/nginx", "x", "nginx: worker process")]
    [InlineData("sshd: joe@pts/0", null, "sshd", "sshd: joe@pts/0")]
    [InlineData("postgres: 15/main: checkpointer", null, "postgres", "postgres: 15/main: checkpointer")]
    [InlineData("other: thing", "/usr/bin/app", "app", "app")]
    public void A_rewritten_command_line_is_the_title(string commandLine, string? program, string name, string expected) =>
        Assert.Equal(expected, Title(commandLine, program, name));

    [Theory]
    [InlineData("node|--inspect|server.js|--port|3000", "node server.js")]
    [InlineData("node|-r|dotenv/config|--import|x|--loader|y|--experimental-loader|z|-C|dev|--conditions|d|--require|q|/srv/app.js", "node app.js")]
    [InlineData("node|--require=dotenv|app.js", "node app.js")]
    [InlineData("node22|/a/b/app.js", "node22 app.js")]
    [InlineData("node|--|-odd.js", "node -odd.js")]
    [InlineData("node|/p/node_modules/typescript/cli.js", "node typescript/cli.js")]
    [InlineData("node|/p/node_modules/x/index.js", "node x/index.js")]
    [InlineData("node|/p/x/main.js", "node x/main.js")]
    [InlineData("node|/p/x/bin.js", "node x/bin.js")]
    [InlineData("node|/p/x/index.mjs", "node x/index.mjs")]
    [InlineData("python|/p/tool/__main__.py", "python tool/__main__.py")]
    [InlineData("node|index.js", "node index.js")]
    [InlineData("node|./index.js", "node index.js")]
    [InlineData("node|/p/node_modules/.bin/tsc", "node tsc")]
    [InlineData("node|-e|console.log(1)", "node -e")]
    [InlineData("node|-p|1", "node -p")]
    [InlineData("node", "node")]
    [InlineData("python3.12|-W|ignore|-X|dev|/a/run.py", "python3.12 run.py")]
    [InlineData("python|-u|-m|http.server|8000", "python -m http.server")]
    [InlineData("python|-c|print()", "python -c")]
    [InlineData("ruby3.3|-I|lib|bin/rails", "ruby3.3 rails")]
    [InlineData("perl|-I|lib|x.pl", "perl x.pl")]
    [InlineData("perl|-e|1", "perl -e")]
    [InlineData("php|-d|a=1|-c|php.ini|artisan", "php artisan")]
    [InlineData("java|-Xmx1g|-cp|a.jar:b.jar|-classpath|c|--class-path|d|-p|m|--module-path|n|--add-modules|o|com.example.Main|arg", "java Main")]
    [InlineData("java|-Xmx1g|-jar|/opt/x.jar|--serve", "java x.jar")]
    [InlineData("dotnet|/srv/app/Termex.dll|--new-tab", "dotnet Termex.dll")]
    [InlineData("dotnet|build|-c|Release", "dotnet build")]
    [InlineData("dotnet|exec|--depsfile|a.json|--runtimeconfig|b.json|/x/X.dll|y.dll", "dotnet X.dll")]
    [InlineData("deno|run|--allow-net|/a/x.ts", "deno x.ts")]
    [InlineData("bun|run|x.ts", "bun x.ts")]
    [InlineData("sh|-c|/usr/bin/make -j4 all", "sh -c make")]
    [InlineData("bash|--norc|-lc|  git\nstatus", "bash -c git")]
    [InlineData("zsh|-c", "zsh -c")]
    [InlineData("bash|-l", "bash")]
    [InlineData("bash|-x|/a/build.sh|-c", "bash build.sh")]
    [InlineData("pwsh|-Command|Get-Item .", "pwsh -c Get-Item")]
    [InlineData("pwsh|-NoProfile|-File|/a/x.ps1", "pwsh x.ps1")]
    [InlineData("vim|a.js", "vim")]
    public void A_host_is_named_by_what_it_runs(string commandLine, string expected) => Assert.Equal(expected, Title(commandLine));

    [Theory]
    [InlineData("/p/node_modules/typescript/lib/cli.js", "typescript/cli.js")]
    [InlineData("/p/node_modules/@scope/pkg/dist/index.js", "pkg/index.js")]
    [InlineData("/p/node_modules/a/node_modules/b/bin/cli.js", "b/cli.js")]
    [InlineData("node_modules/index.js", "index.js")]
    [InlineData("/srv/shop/dist/index.js", "shop/index.js")]
    [InlineData("/srv/shop/SRC/build/out/bin/lib/main.js", "shop/main.js")]
    [InlineData("./lib/index.js", "index.js")]
    [InlineData("../dist/index.js", "index.js")]
    [InlineData("/lib/index.js", "index.js")]
    [InlineData("C:\\dist\\index.js", "index.js")]
    public void A_plain_script_name_takes_its_package_or_folder(string script, string expected)
    {
        string program = script.StartsWith('C') ? "C:\\node.exe" : "/usr/bin/node";

        Assert.Equal("node " + expected, Title("node|" + script, program));
    }

    [Theory]
    [InlineData("-ExecutionPolicy")]
    [InlineData("-ex")]
    [InlineData("-ep")]
    [InlineData("-WindowStyle")]
    [InlineData("-w")]
    [InlineData("-Version")]
    [InlineData("-OutputFormat")]
    [InlineData("-inputformat")]
    [InlineData("-ConfigurationName")]
    [InlineData("-WorkingDirectory")]
    [InlineData("-WD")]
    [InlineData("-SettingsFile")]
    public void A_powershell_option_skips_its_value(string option)
    {
        Assert.Equal("pwsh x.ps1", Title($"pwsh|{option}|value|-File|/a/x.ps1"));
        Assert.Equal("powershell y.ps1", Title($"powershell|{option}|value|-f|y.ps1"));
        Assert.True(ProcessNames.IsLauncher(Make.Info(5, args: ["pwsh", option, "value"])));
    }

    [Theory]
    [InlineData("app", "web", "app · web")]
    [InlineData("nginx", "nginx", "nginx")]
    [InlineData("node|web.js", "web", "node web.js")]
    [InlineData("docker", "docker-proxy", "docker")]
    [InlineData("bash", "web", "bash")]
    [InlineData("node|a.js", "web", "node a.js · web")]
    public void The_service_follows_when_it_says_something(string commandLine, string service, string expected) =>
        Assert.Equal(expected, Title(commandLine, service: service));

    [Fact]
    public void Control_characters_become_spaces() =>
        Assert.Equal("a b c", ProcessNames.Title(Make.Info(5, name: "a\nb\u001bc")));

    [Theory]
    [InlineData("systemd")]
    [InlineData("init")]
    [InlineData("podman-init")]
    [InlineData("docker-init")]
    [InlineData("tini")]
    [InlineData("dumb-init")]
    [InlineData("catatonit")]
    [InlineData("conmon")]
    [InlineData("containerd-shim-runc-v2")]
    [InlineData("sshd")]
    [InlineData("login")]
    [InlineData("su")]
    [InlineData("sudo")]
    [InlineData("doas")]
    [InlineData("runuser")]
    [InlineData("cron")]
    [InlineData("crond")]
    [InlineData("tmux")]
    [InlineData("zellij")]
    [InlineData("screen")]
    [InlineData("dbus-daemon")]
    [InlineData("gnome-shell")]
    [InlineData("plasmashell")]
    [InlineData("gnome-session-binary")]
    [InlineData("kitty")]
    [InlineData("konsole")]
    [InlineData("alacritty")]
    [InlineData("foot")]
    [InlineData("wezterm-gui")]
    [InlineData("xterm")]
    [InlineData("gnome-terminal-server")]
    [InlineData("ptyxis")]
    [InlineData("xdg-desktop-portal")]
    [InlineData("bash")]
    [InlineData("-zsh")]
    [InlineData("bash|--login|-i")]
    [InlineData(@"C:\Windows\explorer.exe")]
    [InlineData(@"C:\WINDOWS\system32\svchost.exe|-k|netsvcs")]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\WindowsTerminal.exe")]
    public void Launchers_start_other_programs(string commandLine) =>
        Assert.True(ProcessNames.IsLauncher(Make.Info(5, args: commandLine.Split('|'))));

    [Theory]
    [InlineData("code")]
    [InlineData("bash|build.sh")]
    [InlineData("sh|-c|make")]
    [InlineData("node")]
    [InlineData("explorer")]
    [InlineData(@"C:\Windows\System32\cmd.exe|/d|/s|/c|npm run dev")]
    public void Apps_are_not_launchers(string commandLine) =>
        Assert.False(ProcessNames.IsLauncher(Make.Info(5, args: commandLine.Split('|'))));

    [Theory]
    [InlineData(@"C:\Windows\System32\cmd.exe|/d|/s|/c|npm run dev", "cmd /c npm")]
    [InlineData(@"C:\Windows\System32\cmd.exe|/K|C:\a\setup.cmd", "cmd /K setup.cmd")]
    [InlineData(@"C:\Windows\System32\cmd.exe|/cdir", "cmd /c dir")]
    [InlineData(@"C:\Windows\System32\cmd.exe|/c", "cmd")]
    public void Cmd_is_named_by_its_command(string commandLine, string title) =>
        Assert.Equal(title, ProcessNames.Title(Make.Info(5, args: commandLine.Split('|'))));

    [Fact]
    public void What_starts_all_of_Windows_is_told_also_when_its_command_is_withheld()
    {
        Assert.True(ProcessNames.StartsAllOfWindows(Make.Info(700, name: "services.exe")));
        Assert.True(ProcessNames.StartsAllOfWindows(Make.Info(4, name: "System")));
        Assert.False(ProcessNames.StartsAllOfWindows(Make.Info(700, name: "services")));
    }

    [Fact]
    public void Pid_1_and_a_rewritten_sshd_without_program_are_launchers()
    {
        Assert.True(ProcessNames.IsLauncher(Make.Info(1)));
        Assert.True(ProcessNames.IsLauncher(Make.Info(5, name: "sshd", args: ["sshd: joe@pts/0"])));
    }
}
