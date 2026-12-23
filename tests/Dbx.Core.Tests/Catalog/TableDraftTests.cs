using Dbx.Core.Catalog;
using Dbx.Core.Providers;
using Xunit;

namespace Dbx.Core.Tests.Catalog;

public sealed class TableDraftTests
{
    [Fact]
    public void GeneratesOrderedKeysAndDefaults()
    {
        var draft = new TableDraft("s", "t", [new("a", "integer", false, 2), new("b", "text", false, 1, "'hello'")]);
        Assert.Equal("CREATE TABLE \"s\".\"t\" (\n    \"a\" integer NOT NULL,\n    \"b\" text DEFAULT 'hello' NOT NULL,\n    PRIMARY KEY (\"b\", \"a\")\n)", draft.Sql(KnownProviders.PostgreSql));
    }

    [Fact]
    public void RejectsInvalidKeysAndInjectedDefaults()
    {
        var draft = new TableDraft("", "t", [new("a", "integer", true, 2, "0; DROP TABLE t")]);
        var problems = draft.Problems(KnownProviders.PostgreSql);
        Assert.Contains(problems, p => p.Column == 2);
        Assert.Contains(problems, p => p.Column == 3);
        Assert.Contains(problems, p => p.Column == 4);
        Assert.Throws<DbxException>(() => draft.Sql(KnownProviders.PostgreSql));
    }
}
