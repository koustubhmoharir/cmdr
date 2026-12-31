namespace Processes.Core.Tests;

public class WslRulesTests
{
    [Theory]
    [InlineData("/init", "init(fedora)", true)]
    [InlineData("/init", "SessionLeader", true)]
    [InlineData("/init", "Relay(123)", true)]
    [InlineData("/init", "plan9", true)]
    [InlineData("/usr/lib/systemd/systemd", "systemd", true)]
    [InlineData("/usr/lib/systemd/systemd", "(sd-pam)", true)]
    [InlineData("/usr/lib/systemd/systemd-journald", "systemd-journal", true)]
    [InlineData("/lib/systemd/systemd-udevd", "systemd-udevd", true)]
    [InlineData("/usr/bin/dbus-daemon", "dbus-daemon", true)]
    [InlineData("/usr/bin/dbus-broker", "dbus-broker", true)]
    [InlineData("/usr/bin/dbus-broker-launch", "dbus-broker-lau", true)]
    [InlineData("/usr/sbin/agetty", "agetty", true)]
    [InlineData("/bin/login", "login", true)]
    [InlineData("/usr/sbin/cron", "cron", true)]
    [InlineData("/usr/sbin/crond", "crond", true)]
    [InlineData("/usr/sbin/rsyslogd", "rsyslogd", true)]
    [InlineData("/usr/lib/polkit-1/polkitd", "polkitd", true)]
    [InlineData("/usr/sbin/chronyd", "chronyd", true)]
    [InlineData("/usr/sbin/NetworkManager", "NetworkManager", true)]
    [InlineData("/usr/libexec/wsl-pro-service", "wsl-pro-service", true)]
    [InlineData("/usr/lib/snapd/snapd", "snapd", true)]
    [InlineData("/snap/snapd/1/usr/lib/snapd/snapd", "snapd", true)]
    [InlineData("/sbin/udevd", "udevd", true)]
    // Shells, containers and what is not known.
    [InlineData("/usr/bin/bash", "bash", false)]
    [InlineData("/usr/bin/dash", "sh", false)]
    [InlineData("/usr/bin/dockerd", "dockerd", false)]
    [InlineData("/usr/bin/containerd", "containerd", false)]
    [InlineData("/usr/bin/containerd-shim-runc-v2", "containerd-shim", false)]
    [InlineData("/usr/bin/podman", "podman", false)]
    [InlineData("/usr/sbin/sshd", "sshd", false)]
    [InlineData("/usr/local/bin/cron", "cron", false)]
    [InlineData("/home/me/login", "login", false)]
    [InlineData("/app/snapd", "snapd", false)]
    // The path decides where it is known, whatever the name says.
    [InlineData("/usr/bin/node", "systemd", false)]
    [InlineData("/usr/bin/systemd-inhibit", "systemd-inhibit", false)]
    [InlineData("/usr/bin/python3.12", "unattended-upgr", false)]
    // By the name, without a path.
    [InlineData(null, "init", true)]
    [InlineData(null, "init(fedora)", true)]
    [InlineData(null, "SessionLeader", true)]
    [InlineData(null, "Relay(7)", true)]
    [InlineData(null, "plan9", true)]
    [InlineData(null, "systemd", true)]
    [InlineData(null, "systemd-resolve", true)]
    [InlineData(null, "(sd-pam)", true)]
    [InlineData(null, "dbus-broker-lau", true)]
    [InlineData(null, "unattended-upgr", true)]
    [InlineData(null, "wsl-pro-service", true)]
    [InlineData(null, "cron", true)]
    [InlineData(null, "bash", false)]
    [InlineData(null, "node", false)]
    public void TheDistrosOwnProcessesAreTold(string? program, string name, bool own) =>
        Assert.Equal(own, WslRules.IsOwn(Make.Info(40, name: name, program: program, system: "fedora")));

    [Fact]
    public void Pid1AndTheScriptOfUnattendedUpgradesAreTheDistrosOwn()
    {
        Assert.True(WslRules.IsOwn(Make.Info(1, name: "whatever", program: "/opt/x")));
        Assert.True(WslRules.IsOwn(Make.Info(9, name: "unattended-upgr", program: "/usr/bin/python3.12",
            args: ["/usr/bin/python3", "/usr/share/unattended-upgrades/unattended-upgrade-shutdown"])));
        Assert.False(WslRules.IsOwn(Make.Info(9, name: "python3", program: "/usr/bin/python3.12", args: ["python3", "/srv/a.py"])));
    }

    [Fact]
    public void OnlyOwnSaysWhetherAnythingElseRuns()
    {
        var init = Make.Info(1, program: "/init");
        var cron = Make.Info(5, name: "cron");
        var shell = Make.Info(6, name: "bash");
        Assert.True(WslRules.OnlyOwn([init, cron]));
        Assert.False(WslRules.OnlyOwn([init, shell, cron]));
        // An ended process that its parent has not taken notice of yet.
        Assert.True(WslRules.OnlyOwn([init, shell with { Exited = true }]));
    }

    [Fact]
    public void TheShellOfTheSessionThatWslKeepsIsNoUseUntilItRunsSomething()
    {
        var init = Make.Info(1, program: "/usr/lib/systemd/systemd");
        var login = Make.Info(5, name: "login", program: "/usr/bin/login") with { ParentPid = 1 };
        var shell = Make.Info(6, name: "bash", program: "/usr/bin/bash") with { ParentPid = 5 };
        var child = Make.Info(7, name: "make", program: "/usr/bin/make") with { ParentPid = 6 };
        Assert.True(WslRules.OnlyOwn([init, login, shell]));
        Assert.False(WslRules.OnlyOwn([init, login, shell, child]));
        Assert.True(WslRules.OnlyOwn([init, login, shell, child with { Exited = true }]));
        // The shell of a terminal.
        Assert.False(WslRules.OnlyOwn([init, login, shell with { ParentPid = 1 }]));
        // Someone's own program with the name of login.
        Assert.False(WslRules.OnlyOwn([init, login with { Program = "/home/me/login" }, shell]));
    }

    [Theory]
    [InlineData("/usr/bin/networkd-dispatcher", true)]
    [InlineData("/home/me/networkd-dispatcher", false)]
    public void AServiceThatIsAScriptIsToldByItsPath(string script, bool own) =>
        Assert.Equal(own, WslRules.IsOwn(Make.Info(9, name: "python3", program: "/usr/bin/python3.12") with
        {
            Arguments = ["/usr/bin/python3", script, "--run-startup-triggers"],
        }));

    private static ProcessInfo[] Windows(params string[] names) => [.. names.Select((name, i) => Make.Info(100 + i, name: name))];

    [Theory]
    [InlineData(new[] { "a", "vmmemWSL" }, false, 1)]
    [InlineData(new[] { "vmmem", "VMMEMwsl.EXE" }, true, 1)]
    [InlineData(new[] { "a", "Vmmem.exe" }, true, 1)]
    [InlineData(new[] { "a", "vmmem" }, false, -1)]
    [InlineData(new[] { "vmmem", "vmmem" }, true, -1)]
    [InlineData(new[] { "vmmemCmZygote", "vmwp.exe" }, true, -1)]
    public void TheVirtualMachineIsFound(string[] names, bool distrosRun, int expected)
    {
        var processes = Windows(names);
        Assert.Equal(expected < 0 ? null : processes[expected], WslRules.VirtualMachine(processes, distrosRun));
    }

    [Theory]
    [InlineData("vmmemWSL", true)]
    [InlineData("vmmemwsl.exe", true)]
    [InlineData("VMMEM", true)]
    [InlineData("vmmemX", false)]
    public void AnyOfTheNamesIsAVirtualMachine(string name, bool expected)
    {
        Assert.Equal(expected, WslRules.IsVirtualMachine(Make.Info(4, name: name)));
        // Only Windows has it.
        Assert.False(WslRules.IsVirtualMachine(Make.Info(4, name: name, system: "fedora")));
    }
}
