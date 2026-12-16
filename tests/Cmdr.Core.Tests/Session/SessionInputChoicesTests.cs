using Cmdr.Core.Config;
using Cmdr.Core.Session;
using Cmdr.Core.Tests.Config;
using CmdrSession = Cmdr.Core.Session.Session;

namespace Cmdr.Core.Tests.Session;

/// <summary>Input choices in a session: the declaration of each input, the innermost one winning, the launch of its program, and its failures.</summary>
public class SessionInputChoicesTests
{
    /// <summary>A program that prints the JSON array <paramref name="values"/> (each value is a plain word).</summary>
    private static InputChoicesSpec Listing(params string[] values) =>
        new()
        {
            Program = "sh",
            Args = new List<string> { "-c", "printf '%s' '[" + string.Join(",", values.Select(v => "\"" + v + "\"")) + "]'" },
        };

    /// <summary>A command that uses the input <paramref name="input"/> in its arguments.</summary>
    private static CommandSpec UsesInput(string name, string input) =>
        new() { Name = name, Program = "sh", Args = new List<string> { "-c", "true", "${input:" + input + "}" } };

    private static GroupSpec G(string name, Dictionary<string, InputChoicesSpec>? choices = null, params ItemSpec[] items) =>
        new() { Name = name, InputChoices = choices, Items = items.ToList() };

    private static Dictionary<string, InputChoicesSpec> Choices(string input, InputChoicesSpec spec) => new() { [input] = spec };

    private static CmdrSession Open(TempDir dir, CmdrConfig config)
    {
        ConfigStore.Save(config, dir.File("cmdr.json"));
        return CmdrSession.Load(dir.File("cmdr.json"), SessionMode.Run);
    }

    private static CommandEntry Cmd(CmdrSession session, string name) => session.AllEntries.Single(entry => entry.Name == name);

    [Fact]
    public async Task GroupDeclaration_ListsTheValuesOfItsInput()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        using CmdrSession session = Open(dir, new CmdrConfig
        {
            Groups = { G("g", Choices("x", Listing("a", "b")), UsesInput("c", "x")) },
        });
        IReadOnlyList<CommandEntry> commands = new[] { Cmd(session, "c") };

        Assert.True(session.HasInputChoices(commands, new[] { "x" }));
        IReadOnlyDictionary<string, InputChoicesOutcome> outcomes =
            await session.RunInputChoicesAsync(commands, new[] { "x" }, CancellationToken.None);

        Assert.True(outcomes["x"].Succeeded, outcomes["x"].Failure);
        Assert.Equal(new[] { "a", "b" }, outcomes["x"].Choices);
        Assert.Null(outcomes["x"].Failure);
    }

    [Fact]
    public async Task CommandDeclaration_WinsOverGroup_AndGroupOverFile()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CommandSpec command = UsesInput("c", "x");
        command.InputChoices = Choices("x", Listing("command"));
        using CmdrSession session = Open(dir, new CmdrConfig
        {
            InputChoices = Choices("x", Listing("file")),
            Groups = { G("g", Choices("x", Listing("group")), command) },
        });

        IReadOnlyDictionary<string, InputChoicesOutcome> outcomes =
            await session.RunInputChoicesAsync(new[] { Cmd(session, "c") }, new[] { "x" }, CancellationToken.None);

        Assert.Equal(new[] { "command" }, outcomes["x"].Choices);
    }

    [Fact]
    public async Task GroupDeclaration_WinsOverFile_WhenTheCommandHasNone()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        using CmdrSession session = Open(dir, new CmdrConfig
        {
            InputChoices = Choices("x", Listing("file")),
            Groups = { G("g", Choices("x", Listing("group")), UsesInput("c", "x")) },
        });

        IReadOnlyDictionary<string, InputChoicesOutcome> outcomes =
            await session.RunInputChoicesAsync(new[] { Cmd(session, "c") }, new[] { "x" }, CancellationToken.None);

        Assert.Equal(new[] { "group" }, outcomes["x"].Choices);
    }

    [Fact]
    public async Task FileDeclaration_AppliesToEveryCommandOfTheFile()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        using CmdrSession session = Open(dir, new CmdrConfig
        {
            InputChoices = Choices("x", Listing("file")),
            Groups = { G("outer", null, G("inner", null, UsesInput("c", "x"))) },
        });

        IReadOnlyDictionary<string, InputChoicesOutcome> outcomes =
            await session.RunInputChoicesAsync(new[] { Cmd(session, "c") }, new[] { "x" }, CancellationToken.None);

        Assert.Equal(new[] { "file" }, outcomes["x"].Choices);
    }

    [Fact]
    public async Task TheFirstCommandWithADeclaration_IsTheOneThatDeclares()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        using CmdrSession session = Open(dir, new CmdrConfig
        {
            Groups =
            {
                G("g1", null, UsesInput("first", "x")),
                G("g2", Choices("x", Listing("second")), UsesInput("second", "x")),
            },
        });

        IReadOnlyList<CommandEntry> commands = new[] { Cmd(session, "first"), Cmd(session, "second") };
        IReadOnlyDictionary<string, InputChoicesOutcome> outcomes =
            await session.RunInputChoicesAsync(commands, new[] { "x" }, CancellationToken.None);

        Assert.Equal(new[] { "second" }, outcomes["x"].Choices);
    }

    [Fact]
    public async Task GroupEnv_IsVisibleToTheProgram()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        var group = G("g", Choices("x", new InputChoicesSpec
        {
            Program = "sh",
            Args = new List<string> { "-c", """printf '["%s"]' "$LISTED" """ },
        }), UsesInput("c", "x"));
        group.Env = new Dictionary<string, string?> { ["LISTED"] = "from-group" };
        using CmdrSession session = Open(dir, new CmdrConfig { Groups = { group } });

        IReadOnlyDictionary<string, InputChoicesOutcome> outcomes =
            await session.RunInputChoicesAsync(new[] { Cmd(session, "c") }, new[] { "x" }, CancellationToken.None);

        Assert.Equal(new[] { "from-group" }, outcomes["x"].Choices);
    }

    [Fact]
    public async Task EnvScriptValues_AreNotVisibleToTheProgram()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        var group = G("g", Choices("x", new InputChoicesSpec
        {
            Program = "sh",
            Args = new List<string> { "-c", """if [ -n "$SCRIPTED" ]; then v=set; else v=unset; fi; printf '["%s"]' "$v" """ },
        }), UsesInput("c", "x"));
        group.EnvScript = new EnvScriptSpec { Program = "sh", Args = new List<string> { "-c", """printf '{"SCRIPTED":"yes"}'""" } };
        // The program only sees the variable when a script value reaches it; the script's own ${...} would be a placeholder, so none is written.
        using CmdrSession session = Open(dir, new CmdrConfig { Groups = { group } });

        IReadOnlyDictionary<string, InputChoicesOutcome> outcomes =
            await session.RunInputChoicesAsync(new[] { Cmd(session, "c") }, new[] { "x" }, CancellationToken.None);

        Assert.Equal(new[] { "unset" }, outcomes["x"].Choices);
    }

    [Fact]
    public async Task FileCwd_ResolvesAgainstTheFileFolder()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        string expected = Path.GetFullPath(Path.Combine(dir.Path, "list-dir"));
        Directory.CreateDirectory(expected);
        using CmdrSession session = Open(dir, new CmdrConfig
        {
            InputChoices = Choices("x", new InputChoicesSpec
            {
                Program = "sh",
                Args = new List<string> { "-c", """printf '["%s"]' "$(pwd -P)" """ },
                Cwd = "list-dir",
            }),
            Groups = { G("g", null, UsesInput("c", "x")) },
        });

        IReadOnlyDictionary<string, InputChoicesOutcome> outcomes =
            await session.RunInputChoicesAsync(new[] { Cmd(session, "c") }, new[] { "x" }, CancellationToken.None);

        Assert.Equal(new[] { expected }, outcomes["x"].Choices);
    }

    [Fact]
    public async Task CommandDeclaration_RunsInTheCommandsCwd()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        string expected = Path.GetFullPath(Path.Combine(dir.Path, "work"));
        Directory.CreateDirectory(expected);
        CommandSpec command = UsesInput("c", "x");
        command.Cwd = "work";
        command.InputChoices = Choices("x", new InputChoicesSpec
        {
            Program = "sh",
            Args = new List<string> { "-c", """printf '["%s"]' "$(pwd -P)" """ },
        });
        using CmdrSession session = Open(dir, new CmdrConfig { Groups = { G("g", null, command) } });

        IReadOnlyDictionary<string, InputChoicesOutcome> outcomes =
            await session.RunInputChoicesAsync(new[] { Cmd(session, "c") }, new[] { "x" }, CancellationToken.None);

        Assert.Equal(new[] { expected }, outcomes["x"].Choices);
    }

    [Fact]
    public async Task FailedProgram_GivesAFailureWithItsExitCodeAndStdErr()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        using CmdrSession session = Open(dir, new CmdrConfig
        {
            Groups = { G("g", Choices("x", new InputChoicesSpec
            {
                Program = "sh",
                Args = new List<string> { "-c", "echo first >&2; echo boom >&2; exit 2" },
            }), UsesInput("c", "x")) },
        });

        IReadOnlyDictionary<string, InputChoicesOutcome> outcomes =
            await session.RunInputChoicesAsync(new[] { Cmd(session, "c") }, new[] { "x" }, CancellationToken.None);

        Assert.False(outcomes["x"].Succeeded);
        Assert.Null(outcomes["x"].Choices);
        Assert.Equal("listing failed: exited with code 2 (boom)", outcomes["x"].Failure);
    }

    [Fact]
    public async Task UnsetVariableInTheCwd_IsAFailureOutcome_NotAnException()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        using CmdrSession session = Open(dir, new CmdrConfig
        {
            InputChoices = Choices("x", new InputChoicesSpec { Program = "sh", Args = new List<string> { "-c", "true" }, Cwd = "${env:CMDR_TEST_UNSET_VARIABLE_QQ}" }),
            Groups = { G("g", null, UsesInput("c", "x")) },
        });

        IReadOnlyDictionary<string, InputChoicesOutcome> outcomes =
            await session.RunInputChoicesAsync(new[] { Cmd(session, "c") }, new[] { "x" }, CancellationToken.None);

        Assert.False(outcomes["x"].Succeeded);
        Assert.StartsWith("listing failed: ", outcomes["x"].Failure, StringComparison.Ordinal);
        Assert.Contains("CMDR_TEST_UNSET_VARIABLE_QQ", outcomes["x"].Failure);
    }

    [Fact]
    public async Task InputWithoutDeclaration_IsAbsent_AndHasNoChoices()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        var command = new CommandSpec
        {
            Name = "c",
            Program = "sh",
            Args = new List<string> { "-c", "true", "${input:x}", "${input:y}" },
        };
        using CmdrSession session = Open(dir, new CmdrConfig
        {
            Groups = { G("g", Choices("x", Listing("a")), command) },
        });
        IReadOnlyList<CommandEntry> commands = new[] { Cmd(session, "c") };

        Assert.False(session.HasInputChoices(commands, new[] { "y" }));
        IReadOnlyDictionary<string, InputChoicesOutcome> outcomes =
            await session.RunInputChoicesAsync(commands, new[] { "x", "y" }, CancellationToken.None);

        Assert.Equal(new[] { "x" }, outcomes.Keys.ToArray());
        Assert.Equal(new[] { "a" }, outcomes["x"].Choices);
    }

    [Fact]
    public void HasInputChoices_IsFalse_WhenNoCommandUsesTheInput()
    {
        using var dir = new TempDir();
        using CmdrSession session = Open(dir, new CmdrConfig
        {
            Groups = { G("g", Choices("x", Listing("a")), UsesInput("c", "x")) },
        });

        Assert.False(session.HasInputChoices(new[] { Cmd(session, "c") }, new[] { "other" }));
        Assert.False(session.HasInputChoices(Array.Empty<CommandEntry>(), new[] { "x" }));
    }

    [Fact]
    public async Task SuggestDeclaration_GivesAOutcomeMarkedSuggest()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        InputChoicesSpec spec = Listing("a", "b");
        spec.Mode = InputChoicesMode.Suggest;
        using CmdrSession session = Open(dir, new CmdrConfig
        {
            Groups = { G("g", Choices("x", spec), UsesInput("c", "x")) },
        });

        IReadOnlyDictionary<string, InputChoicesOutcome> outcomes =
            await session.RunInputChoicesAsync(new[] { Cmd(session, "c") }, new[] { "x" }, CancellationToken.None);

        Assert.True(outcomes["x"].Succeeded, outcomes["x"].Failure);
        Assert.True(outcomes["x"].Suggest);
        Assert.Equal(new[] { "a", "b" }, outcomes["x"].Choices);
    }

    [Fact]
    public async Task SearchDeclaration_GivesAOutcomeNotMarkedSuggest()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        InputChoicesSpec spec = Listing("a", "b");
        spec.Mode = InputChoicesMode.Search;
        using CmdrSession session = Open(dir, new CmdrConfig
        {
            Groups = { G("g", Choices("x", spec), UsesInput("c", "x")) },
        });

        IReadOnlyDictionary<string, InputChoicesOutcome> outcomes =
            await session.RunInputChoicesAsync(new[] { Cmd(session, "c") }, new[] { "x" }, CancellationToken.None);

        Assert.True(outcomes["x"].Succeeded, outcomes["x"].Failure);
        Assert.False(outcomes["x"].Suggest);
    }

    [Fact]
    public async Task DefaultDeclaration_GivesAOutcomeNotMarkedSuggest()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        using CmdrSession session = Open(dir, new CmdrConfig
        {
            Groups = { G("g", Choices("x", Listing("a")), UsesInput("c", "x")) },
        });

        IReadOnlyDictionary<string, InputChoicesOutcome> outcomes =
            await session.RunInputChoicesAsync(new[] { Cmd(session, "c") }, new[] { "x" }, CancellationToken.None);

        Assert.False(outcomes["x"].Suggest);
    }
}
