using Cfgedit.Tui;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Cfgedit.Tests;

/// <summary>
/// The key hint texts of the tree: the schema hint is the last hint of every tree variant, so that a narrow row
/// cuts it first and the hints before it keep their places.
/// </summary>
public sealed class CfgeditHintsTests
{
    [Fact]
    public void The_standalone_tree_row_ends_with_Ctrl_K_Schema()
    {
        Assert.EndsWith("Enter Edit  ^K Schema", CfgeditHints.Tree(problems: false, help: false, table: false).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void With_problems_and_help_the_schema_hint_is_still_last()
    {
        string text = CfgeditHints.Tree(problems: true, help: true, table: true).Text;

        Assert.EndsWith("F8 Problem  F1 Help  ^K Schema", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_hosted_tree_row_has_no_schema_hint()
    {
        Assert.EndsWith("Enter Edit", CfgeditHints.Hosted(problems: false, help: false, table: false).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_right_part_of_the_hints_is_the_palette_key_then_the_quit_key()
    {
        Hint right = CfgeditHints.Right;

        Assert.Equal("^P Commands  ^Q Quit", right.Text);
        Assert.Equal(new[] { CommandPalette.OpenKey, Key.Q.WithCtrl }, right.Targets.Select(target => target.Key));
    }

    [Fact]
    public void The_hosted_right_part_of_the_hints_is_the_palette_key_then_Back_to_the_host()
    {
        Hint right = CfgeditHints.HostedRight("Host");

        Assert.Equal("^P Commands  ^Q Back to Host", right.Text);
        Assert.Equal(new[] { CommandPalette.OpenKey, Key.Q.WithCtrl }, right.Targets.Select(target => target.Key));
    }

    [Fact]
    public void Every_key_of_the_standalone_tree_hints_is_a_palette_command_of_the_tree()
    {
        AssertEveryKeyIsACommand(
            CfgeditHints.Tree(problems: true, help: true, table: true),
            CfgeditHints.TreeCommands(null, null, problems: true, help: true, table: true, xml: true));
    }

    [Fact]
    public void Every_key_of_the_hosted_tree_hints_is_a_palette_command_of_the_hosted_tree()
    {
        AssertEveryKeyIsACommand(
            CfgeditHints.Hosted(problems: true, help: true, table: true),
            CfgeditHints.TreeCommands("Host", null, problems: true, help: true, table: true, xml: true));
    }

    [Fact]
    public void Every_key_of_the_table_hints_is_a_palette_command_of_the_table()
    {
        AssertEveryKeyIsACommand(CfgeditHints.Table, CfgeditHints.TableCommands(help: true, host: null, backTo: null));
    }

    [Fact]
    public void Every_key_of_the_text_mode_hints_is_a_palette_command_of_the_text_mode()
    {
        AssertEveryKeyIsACommand(CfgeditHints.TextMode, CfgeditHints.TextCommands(null, null));
    }

    [Fact]
    public void The_palette_lists_the_flagged_tree_commands_only_when_their_flags_are_set()
    {
        string[] flagged = ["Add attribute", "Move attribute left", "Move attribute right", "Show as table", "Next problem", "Previous problem", "List problems", "Help"];
        IReadOnlyList<PaletteCommand> none = CfgeditHints.TreeCommands(null, null, problems: false, help: false, table: false, xml: false);
        IReadOnlyList<PaletteCommand> all = CfgeditHints.TreeCommands(null, null, problems: true, help: true, table: true, xml: true);

        Assert.All(flagged, name => Assert.DoesNotContain(none, command => command.Name == name));
        Assert.All(flagged, name => Assert.Contains(all, command => command.Name == name));
    }

    [Fact]
    public void The_hosted_palette_has_no_schema_or_open_file_command_and_quits_back_to_the_host()
    {
        IReadOnlyList<PaletteCommand> tree = CfgeditHints.TreeCommands("Host", null, problems: true, help: true, table: true, xml: true);
        IReadOnlyList<PaletteCommand> table = CfgeditHints.TableCommands(help: true, host: "Host", backTo: null);
        IReadOnlyList<PaletteCommand> text = CfgeditHints.TextCommands("Host", null);

        foreach (IReadOnlyList<PaletteCommand> commands in new[] { tree, table, text })
        {
            Assert.DoesNotContain(commands, command => command.Name is "Schema" or "Browse files");
            Assert.Equal(new PaletteCommand("Back to Host", Key.Q.WithCtrl, "^Q"), commands[^1]);
        }
    }

    [Fact]
    public void The_standalone_palette_ends_with_Quit_and_has_Schema_and_Open_file()
    {
        IReadOnlyList<PaletteCommand> tree = CfgeditHints.TreeCommands(null, null, problems: false, help: false, table: false, xml: false);

        Assert.Contains(tree, command => command.Name == "Schema" && command.KeyText == "^K");
        Assert.Contains(tree, command => command.Name == "Browse files" && command.KeyText == "^O");
        Assert.Equal(new PaletteCommand("Quit", Key.Q.WithCtrl, "^Q"), tree[^1]);
    }

    [Fact]
    public void The_embedded_tree_row_has_Open_file_and_no_schema_hint()
    {
        string text = CfgeditHints.Embedded(problems: false, help: false, table: false).Text;

        Assert.Contains("^O Browse", text, StringComparison.Ordinal);
        Assert.DoesNotContain("^K", text, StringComparison.Ordinal);
        Assert.EndsWith("Enter Edit", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_embedded_right_part_is_Back_to_the_tab_then_the_palette_then_Quit()
    {
        Hint right = CfgeditHints.EmbeddedRight("commands");

        Assert.Equal("F4 Back to commands  ^P Commands  ^Q Quit", right.Text);
        Assert.Equal(new[] { Key.F4, CommandPalette.OpenKey, Key.Q.WithCtrl }, right.Targets.Select(target => target.Key));
    }

    [Fact]
    public void The_embedded_palette_has_Back_to_the_tab_on_F4_before_a_Quit_as_in_a_tab_and_no_schema()
    {
        IReadOnlyList<PaletteCommand> tree = CfgeditHints.TreeCommands(null, "commands", problems: true, help: true, table: true, xml: true);
        IReadOnlyList<PaletteCommand> table = CfgeditHints.TableCommands(help: true, host: null, backTo: "commands");
        IReadOnlyList<PaletteCommand> text = CfgeditHints.TextCommands(null, "commands");

        foreach (IReadOnlyList<PaletteCommand> commands in new[] { tree, table, text })
        {
            Assert.Equal(new PaletteCommand("Back to commands", Key.F4, "F4"), commands[^2]);
            Assert.Equal(new PaletteCommand("Quit", Key.Q.WithCtrl, "^Q"), commands[^1]);
            Assert.DoesNotContain(commands, command => command.Name == "Schema");
            Assert.Contains(commands, command => command.Name == "Browse files" && command.KeyText == "^O");
        }
    }

    [Fact]
    public void A_host_may_name_the_command_that_browses()
    {
        IReadOnlyList<PaletteCommand> tree = CfgeditHints.TreeCommands(null, "cleanup", problems: false, help: false, table: false, xml: false,
            browseName: "Configs…");
        IReadOnlyList<PaletteCommand> table = CfgeditHints.TableCommands(help: false, host: null, backTo: "cleanup", browseName: "Configs…");
        IReadOnlyList<PaletteCommand> text = CfgeditHints.TextCommands(null, "cleanup", browseName: "Configs…");

        foreach (IReadOnlyList<PaletteCommand> commands in new[] { tree, table, text })
        {
            Assert.Contains(new PaletteCommand("Configs…", Key.O.WithCtrl, "^O"), commands);
            Assert.DoesNotContain(commands, command => command.Name == "Browse files");
        }

        Assert.Contains("^O Browse", CfgeditHints.Embedded(problems: false, help: false, table: false).Text, StringComparison.Ordinal);
        Assert.Contains("^O Configs", CfgeditHints.Embedded(problems: false, help: false, table: false, browse: "Configs").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_palette_key_of_a_single_character_is_the_character_the_window_reads_as_plain()
    {
        // The window's plain-character test: no Ctrl, no Alt, and the rune is the character. A raised (Key)'T' has the shift, which the test ignores.
        IEnumerable<PaletteCommand> commands = CfgeditHints.TreeCommands(null, null, problems: true, help: true, table: true, xml: true)
            .Concat(CfgeditHints.TableCommands(help: true, host: null, backTo: null))
            .Concat(CfgeditHints.TextCommands(null, null));
        int checkedKeys = 0;
        foreach (PaletteCommand command in commands.Where(command => command.KeyText.Length == 1))
        {
            Assert.False(command.Key.IsCtrl, command.Name);
            Assert.False(command.Key.IsAlt, command.Name);
            Assert.Equal(command.KeyText[0], (char)command.Key.AsRune.Value);
            checkedKeys++;
        }

        // The tree (14 with every flag), the table (5) and text mode (none).
        Assert.Equal(19, checkedKeys);
    }

    // Every target of the hint performs a key that some command of the list raises.
    private static void AssertEveryKeyIsACommand(Hint hint, IReadOnlyList<PaletteCommand> commands)
    {
        foreach (HintTarget target in hint.Targets)
        {
            Assert.Contains(commands, command => command.Key == target.Key);
        }
    }
}
