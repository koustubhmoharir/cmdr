using Shared.Core;
using Termex;

namespace Termex.Tests;

public sealed class ConflictReviewModelTests
{
    private static FileConflict Item(string source, string target) => new(source, target, false, true, 1, null, 2, null);

    [Fact]
    public void Pending_tree_keeps_duplicate_targets_and_checks_independently_of_decisions()
    {
        var a = Item("/a", "/dest/dir/name");
        var b = Item("/b", "/dest/dir/name");
        var model = new ConflictReviewModel(new(FileJobKind.Copy, "/dest", [a, b], 2, true, []));
        Assert.Equal(3, model.Rows.Count);
        model.Toggle(model.Rows[0]);
        Assert.Equal('x', model.Box(model.Rows[0]));
        model.Decisions[a.Source] = new(ConflictAction.Skip);
        Assert.Equal(2, model.Checked.Count);
        model.Filter = "/a";
        model.Refresh();
        model.Toggle(model.Rows[0]);
        Assert.DoesNotContain(a.Source, model.Checked);
        Assert.Contains(b.Source, model.Checked);
        Assert.Equal(ConflictAction.Skip, model.Decisions[a.Source].Action);
    }

    [Fact]
    public void Top_level_list_and_action_compatibility()
    {
        var file = Item("/a", "/dest/a") with { CanOverwrite = false };
        var folder = Item("/b", "/dest/b") with { SourceIsFolder = true, TargetIsFolder = true };
        var model = new ConflictReviewModel(new(FileJobKind.Move, "/dest", [file, folder], 2, false, []));
        Assert.Equal(2, model.Rows.Count);
        Assert.False(ConflictReviewModel.Compatible(file, ConflictAction.Overwrite));
        Assert.False(ConflictReviewModel.Compatible(file, ConflictAction.Merge));
        Assert.True(ConflictReviewModel.Compatible(folder, ConflictAction.Merge));
        Assert.False(ConflictReviewModel.Compatible(folder with { IncomingCollision = true }, ConflictAction.Merge));
    }
}
