using Cfgedit.Tui;

namespace Cfgedit.Tests;

/// <summary>
/// The key hint texts of the tree: Shift+F1 (the file path) is the last hint of every tree variant, after the schema hint, so that a narrow row
/// cuts it first and the hints before it keep their places.
/// </summary>
public sealed class CfgeditHintsTests
{
    [Fact]
    public void The_standalone_tree_row_ends_with_Ctrl_K_Schema_and_then_Shift_F1_Path()
    {
        Assert.EndsWith("Enter Edit  ^K Schema  ⇧F1 Path", CfgeditHints.Tree(problems: false, help: false, table: false).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void With_problems_and_help_the_path_hint_is_still_last()
    {
        string text = CfgeditHints.Tree(problems: true, help: true, table: true).Text;

        Assert.EndsWith("F8 Problem  F1 Help  ^K Schema  ⇧F1 Path", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_hosted_tree_row_has_no_schema_hint_and_ends_with_Shift_F1_Path()
    {
        Assert.EndsWith("Enter Edit  ⇧F1 Path", CfgeditHints.Hosted(problems: false, help: false, table: false).Text, StringComparison.Ordinal);
    }
}
