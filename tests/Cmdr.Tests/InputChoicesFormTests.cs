using Cmdr.Core.Config;
using Cmdr.Core.Session;
using Cmdr.Tui;
using Shared.Processes;
using CmdrSession = Cmdr.Core.Session.Session;

namespace Cmdr.Tests;

/// <summary>
/// The input choices outside the dialog: the matching and the validation of the listed values, the command form keeping the setting,
/// and the info pane showing it for a command, a group and a file.
/// </summary>
public sealed class InputChoicesFormTests
{
    private static readonly InputRequest Scenario = new("scenario", false);
    private static readonly IReadOnlyList<string>?[] Listed = { new[] { "alpha", "beta" } };

    [Fact]
    public void A_listed_value_is_accepted_and_another_value_is_refused_by_name()
    {
        Assert.Empty(InputForm.ValidateChoices(new[] { Scenario }, new[] { "alpha" }, Listed));

        IReadOnlyList<string> errors = InputForm.ValidateChoices(new[] { Scenario }, new[] { "Alpha" }, Listed);

        Assert.Equal(new[] { "'scenario' must be one of the listed values." }, errors);
    }

    [Fact]
    public void An_empty_value_is_left_to_the_empty_rule_so_it_is_allowed_only_with_allow_empty()
    {
        var optional = new[] { new InputRequest("scenario", true) };

        Assert.Empty(InputForm.ValidateChoices(new[] { Scenario }, new[] { string.Empty }, Listed));
        Assert.Single(InputForm.Validate(new[] { Scenario }, new[] { string.Empty }));
        Assert.Empty(InputForm.Validate(optional, new[] { string.Empty }));
        Assert.Empty(InputForm.ValidateChoices(optional, new[] { string.Empty }, Listed));
    }

    [Fact]
    public void Free_text_inputs_are_not_checked_against_choices()
    {
        IReadOnlyList<IReadOnlyList<string>?> none = new IReadOnlyList<string>?[] { null };

        Assert.Empty(InputForm.ValidateChoices(new[] { Scenario }, new[] { "anything" }, none));
    }

    [Fact]
    public void The_command_form_keeps_the_input_choices_it_was_given()
    {
        var choices = new Dictionary<string, InputChoicesSpec>
        {
            ["scenario"] = new InputChoicesSpec { Program = "sh", Args = new List<string> { "-c", "echo '[\"a\"]'" } },
        };
        CommandFormValues values = Valid() with { InputChoices = choices };

        CommandSpec spec = CommandForm.Build(values);

        Assert.NotNull(spec.InputChoices);
        InputChoicesSpec kept = spec.InputChoices["scenario"];
        Assert.Equal("sh", kept.Program);
        Assert.Equal(new[] { "-c", "echo '[\"a\"]'" }, kept.Args);
        Assert.NotSame(choices["scenario"], kept);
        Assert.Null(CommandForm.Build(Valid()).InputChoices);
    }

    [Fact]
    public void The_command_and_group_details_show_their_input_choices_as_a_command_line()
    {
        var choices = new Dictionary<string, InputChoicesSpec>
        {
            ["scenario"] = new InputChoicesSpec { Program = "sh", Args = new List<string> { "-c", "echo hi" } },
        };
        string expected = "scenario: " + CommandLineFormatter.Format("sh", new[] { "-c", "echo hi" }, powerShell: false);
        using TempSession temp = TempSession.Open(new GroupSpec
        {
            Name = "g",
            InputChoices = choices,
            Items = { new CommandSpec { Name = "run", Program = "tool", Args = { "${input:scenario}" }, InputChoices = choices } },
        });
        CommandEntry entry = temp.Session.AllEntries.Single();
        string configDir = Path.GetFullPath(temp.Session.ConfigDir);

        IReadOnlyList<string> command = DetailsText.Plain(DetailsText.CommandLines(entry, configDir, windows: false, new Dictionary<string, string?>(), ':'));
        IReadOnlyList<string> group = DetailsText.Plain(DetailsText.GroupLines(entry.Group, configDir, windows: false));

        Assert.Contains("input choices:", command);
        Assert.Contains(expected, command);
        Assert.Contains("input choices:", group);
        Assert.Contains(expected, group);
    }

    [Fact]
    public void The_group_details_mark_a_suggest_input_choice_and_not_a_search_one()
    {
        var choices = new Dictionary<string, InputChoicesSpec>
        {
            ["scenario"] = new InputChoicesSpec { Program = "sh", Args = new List<string> { "-c", "echo hi" }, Mode = InputChoicesMode.Suggest },
            ["other"] = new InputChoicesSpec { Program = "sh", Args = new List<string> { "-c", "echo hi" }, Mode = InputChoicesMode.Search },
        };
        string suggestLine = "scenario: " + CommandLineFormatter.Format("sh", new[] { "-c", "echo hi" }, powerShell: false) + " (suggest)";
        string searchLine = "other: " + CommandLineFormatter.Format("sh", new[] { "-c", "echo hi" }, powerShell: false);
        using TempSession temp = TempSession.Open(new GroupSpec
        {
            Name = "g",
            InputChoices = choices,
            Items = { new CommandSpec { Name = "run", Program = "tool", Args = { "${input:scenario}" } } },
        });
        string configDir = Path.GetFullPath(temp.Session.ConfigDir);

        IReadOnlyList<string> group = DetailsText.Plain(DetailsText.GroupLines(temp.Session.AllEntries.Single().Group, configDir, windows: false));

        Assert.Contains(suggestLine, group);
        Assert.Contains(searchLine, group);
    }

    [Fact]
    public void The_file_details_show_the_input_choices_of_the_file()
    {
        string dir = Directory.CreateTempSubdirectory("cmdr-input-choices-").FullName;
        try
        {
            string path = Path.Combine(dir, "cmdr.json");
            var choices = new Dictionary<string, InputChoicesSpec>
            {
                ["scenario"] = new InputChoicesSpec { Program = "tool", Args = new List<string> { "list" } },
            };
            ConfigStore.Save(
                new CmdrConfig
                {
                    InputChoices = choices,
                    Groups = new List<GroupSpec> { new() { Name = "g", Items = { new CommandSpec { Name = "run", Program = "tool" } } } },
                },
                path);
            using CmdrSession session = CmdrSession.Load(path, SessionMode.Run);

            IReadOnlyList<string> lines = DetailsText.Plain(DetailsText.FileLines(session.MainSource, new Dictionary<string, string?>(), false, ':'));

            Assert.Contains("input choices:", lines);
            Assert.Contains("scenario: tool list", lines);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static CommandFormValues Valid() =>
        new("hello", string.Empty, "sh", "-c\necho hi", string.Empty, string.Empty, StopMethod.CtrlC, string.Empty, false, string.Empty, false, StdinMode.Pipe);
}
