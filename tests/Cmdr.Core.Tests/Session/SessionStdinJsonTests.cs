using System.Text.Json.Nodes;
using Cmdr.Core.Config;
using Cmdr.Core.Session;
using Cmdr.Core.Tests.Config;
using Shared.Processes;
using static Cmdr.Core.Tests.Processes.ProcessTestHelpers;
using static Cmdr.Core.Tests.Session.SessionTestHelpers;
using CmdrSession = Cmdr.Core.Session.Session;

namespace Cmdr.Core.Tests.Session;

/// <summary>
/// A command's <c>stdinJson</c> at launch (expanded, written to stdin, stdin closed), the input requests it adds, and the input entries of
/// <c>secret</c> lists (Linux only).
/// </summary>
public class SessionStdinJsonTests
{
    /// <summary>A command that copies its standard input to <c>out.json</c> in the config directory: it exits only when stdin is closed.</summary>
    private static CommandSpec Reader(string name, Dictionary<string, string> stdinJson, Dictionary<string, string?>? env = null) =>
        new()
        {
            Name = name,
            Program = "sh",
            Args = new List<string> { "-c", "cat > out.json" },
            StdinJson = stdinJson,
            Env = env ?? new Dictionary<string, string?>(),
        };

    [Fact]
    public void StdinJson_ExpandsInputsAndEnv_WritesValidJson_AndClosesStdin()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CommandSpec cmd = Reader(
            "reader",
            new Dictionary<string, string> { ["token"] = "${input:x}", ["v"] = "${env:V}" },
            new Dictionary<string, string?> { ["V"] = "a\"b\\c" });
        CmdrSession session = OpenWith(dir, Group("g", GroupMode.Parallel, cmd));
        try
        {
            CommandEntry entry = session.Groups[0].Commands[0];

            Assert.Null(session.Activate(new[] { entry }, new Dictionary<string, string> { ["x"] = "line\n\"one\"" }));

            // The child exits only once its stdin is closed, so this also checks the close.
            WaitForExited(entry.Process);
            JsonObject json = JsonNode.Parse(File.ReadAllText(dir.File("out.json")))!.AsObject();
            Assert.Equal("line\n\"one\"", json["token"]!.GetValue<string>());
            Assert.Equal("a\"b\\c", json["v"]!.GetValue<string>());
            Assert.DoesNotContain("could not write", Text(entry.Process), StringComparison.Ordinal);
            Assert.Equal("${input:x}", entry.Spec.StdinJson!["token"]);
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void InputsForActivate_HiddenOnlyWhenTheCommandDeclaresTheInputSecret()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CommandSpec secret = Reader("a", new Dictionary<string, string> { ["k"] = "${input:x}" });
        secret.Secret = new List<string> { "input:x" };
        CommandSpec plain = Reader("b", new Dictionary<string, string> { ["k"] = "${input:y}" });
        CmdrSession session = OpenWith(dir, Group("g", GroupMode.Parallel, secret, plain));
        try
        {
            CommandEntry a = session.Groups[0].Commands[0];
            CommandEntry b = session.Groups[0].Commands[1];

            Assert.Equal(new[] { new InputRequest("x", false, Hidden: true) }, session.InputsForActivate(new[] { a }));
            Assert.Equal(new[] { new InputRequest("y", false) }, session.InputsForActivate(new[] { b }));
            Assert.Equal(
                new[] { new InputRequest("x", false, Hidden: true), new InputRequest("y", false) },
                session.InputsForActivate(new[] { a, b }));
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void InputsForActivate_Hidden_FollowsTheGroupAboveAndNotASibling()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        var hiddenGroup = Group("g1", GroupMode.Parallel, Reader("a", new Dictionary<string, string> { ["k"] = "${input:x}" }));
        hiddenGroup.Secret = new List<string> { "input:x" };
        CmdrSession session = OpenWith(dir, hiddenGroup, Group("g2", GroupMode.Parallel, Reader("b", new Dictionary<string, string> { ["k"] = "${input:x}" })));
        try
        {
            CommandEntry a = session.Groups[0].Commands[0];
            CommandEntry b = session.Groups[1].Commands[0];

            Assert.Equal(new[] { new InputRequest("x", false, Hidden: true) }, session.InputsForActivate(new[] { a }));
            Assert.Equal(new[] { new InputRequest("x", false) }, session.InputsForActivate(new[] { b }));
            Assert.Equal(new[] { new InputRequest("x", false, Hidden: true) }, session.InputsForActivate(session.Groups[0]));
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void InputsForActivate_Hidden_FollowsTheFileTopLevelSecret()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        ConfigStore.Save(
            new CmdrConfig
            {
                Secret = new List<string> { "input:x" },
                Groups = { Group("g", GroupMode.Parallel, Reader("a", new Dictionary<string, string> { ["k"] = "${input:x}" })) },
            },
            dir.File("cmdr.json"));
        using CmdrSession session = CmdrSession.Load(dir.File("cmdr.json"), SessionMode.Run);

        Assert.Equal(new[] { new InputRequest("x", false, Hidden: true) }, session.InputsForActivate(new[] { session.Groups[0].Commands[0] }));
    }

    [Fact]
    public void SecretNamesFor_LeavesOutInputEntries()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CommandSpec cmd = Reader("a", new Dictionary<string, string> { ["k"] = "${input:x}" });
        cmd.Secret = new List<string> { "input:x", "TOKEN" };
        CmdrSession session = OpenWith(dir, Group("g", GroupMode.Parallel, cmd));
        try
        {
            IReadOnlySet<string> names = session.SecretNamesFor(session.Groups[0].Commands[0]);

            Assert.Contains("TOKEN", names);
            Assert.DoesNotContain("input:x", names);
            Assert.DoesNotContain("x", names);
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void SecretNamesFor_File_LeavesOutInputEntries()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        ConfigStore.Save(new CmdrConfig { Secret = new List<string> { "input:y" } }, dir.File("cmdr.json"));
        using CmdrSession session = CmdrSession.Load(dir.File("cmdr.json"), SessionMode.Run);

        Assert.Empty(session.SecretNamesFor(session.MainSource));
    }
}
