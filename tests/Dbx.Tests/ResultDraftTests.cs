using Dbx.Core.Execution;
using Dbx.Core.Providers;
using Dbx.Tui;

namespace Dbx.Tests;

public class ResultDraftTests
{
    [Fact]
    public void PreservesNamesAndUnsupportedTypesWithoutRows()
    {
        var columns = new[] { new ResultColumn("alias", "mystery", typeof(string)), new ResultColumn("name", "nvarchar", typeof(string)) };
        var draft = MainWindow.ResultDraft(columns, KnownProviders.SqlServer);
        Assert.Equal("alias", draft.Columns[0].Name);
        Assert.Equal("mystery", draft.Columns[0].Type);
        Assert.Equal("nvarchar(max)", draft.Columns[1].Type);
        Assert.All(draft.Columns, column => Assert.True(column.Nullable));
    }
}
