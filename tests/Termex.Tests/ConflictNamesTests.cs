using Shared.Core;
using Termex;

namespace Termex.Tests;

public sealed class ConflictNamesTests
{
    [Theory]
    [InlineData("report.tar.gz", "_new", false, "report.tar_new.gz")]
    [InlineData(".gitignore", "_bkp", false, ".gitignore_bkp")]
    [InlineData("docs.txt", "_new", true, "docs.txt_new")]
    public void Suffix_precedes_last_extension_except_for_dotfiles_and_folders(string name, string suffix, bool folder, string expected)
    {
        Assert.Equal(expected, ConflictNames.WithSuffix(name, suffix, folder));
    }

    [Fact]
    public void Validation_refuses_reserved_and_duplicate_proposed_names()
    {
        string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        var first = new FileConflict(Path.Combine(dir, "a", "x"), Path.Combine(dir, "x"), false, true, null, null, null, null);
        var second = first with { Source = Path.Combine(dir, "b", "x") };
        var batch = new ConflictBatch(FileJobKind.Copy, dir, [first, second], 2, false, [Path.Combine(dir, "reserved")]);
        var assigned = new Dictionary<string, ConflictDecision>();
        Assert.NotNull(ConflictNames.Validate(batch, [first], false, assigned, ["reserved"], false));
        Assert.NotNull(ConflictNames.Validate(batch, [first, second], false, assigned, ["same", "same"], false));
        Assert.Null(ConflictNames.Validate(batch, [first, second], false, assigned, ["first", "second"], false));
    }
    [Fact]
    public void Validation_refuses_an_occupied_suffix()
    {
        string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "a_new.txt"), "existing");
            var item = new FileConflict(Path.Combine(dir, "source", "a.txt"), Path.Combine(dir, "a.txt"), false, true, null, null, null, null);
            var batch = new ConflictBatch(FileJobKind.Copy, dir, [item], 1, false, []);
            Assert.NotNull(ConflictNames.Validate(batch, [item], false, new Dictionary<string, ConflictDecision>(), ["a_new.txt"]));
        }
        finally { Directory.Delete(dir, true); }
    }
}
