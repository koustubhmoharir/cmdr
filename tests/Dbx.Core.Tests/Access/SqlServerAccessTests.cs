using Dbx.Core.Access;
using Xunit;

namespace Dbx.Core.Tests.Access;

public class SqlServerAccessTests
{
    [Fact]
    public void BuildsStatementsWithQuotedValues()
    {
        Assert.Equal("CREATE LOGIN [a]]b] WITH PASSWORD = N'p''q'", SqlServerAccess.CreateLogin("a]b", "p'q"));
        Assert.Equal("ALTER LOGIN [a] WITH PASSWORD = N'p'", SqlServerAccess.Password("a", "p"));
        Assert.Equal("ALTER LOGIN [a] ENABLE", SqlServerAccess.Enable("a", true));
        Assert.Equal("ALTER LOGIN [a] DISABLE", SqlServerAccess.Enable("a", false));
        Assert.Equal("ALTER LOGIN [a] WITH DEFAULT_DATABASE = [d]]b]", SqlServerAccess.DefaultDatabase("a", "d]b"));
        Assert.Equal("ALTER SERVER ROLE [r] ADD MEMBER [a]", SqlServerAccess.ServerRole("a", "r", true));
        Assert.Equal("ALTER SERVER ROLE [r] DROP MEMBER [a]", SqlServerAccess.ServerRole("a", "r", false));
        Assert.Equal("USE [d]]b]; CREATE USER [u] FOR LOGIN [a]", SqlServerAccess.CreateUser("d]b", "u", "a"));
        Assert.Equal("USE [d]; ALTER USER [u] WITH LOGIN = [a]", SqlServerAccess.Remap("d", "u", "a"));
        Assert.Equal("USE [d]; ALTER ROLE [r] ADD MEMBER [u]", SqlServerAccess.DatabaseRole("d", "u", "r", true));
        Assert.Equal("USE [d]; ALTER ROLE [r] DROP MEMBER [u]", SqlServerAccess.DatabaseRole("d", "u", "r", false));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a\nb")]
    public void RejectsInvalidValues(string value)
    {
        Assert.Throws<ArgumentException>(() => SqlServerAccess.CreateLogin(value, "password"));
        Assert.Throws<ArgumentException>(() => SqlServerAccess.CreateLogin("login", value));
        Assert.Throws<ArgumentException>(() => SqlServerAccess.DatabaseRole(value, "user", "role", true));
    }

    [Fact]
    public void RejectsValuesLongerThan128Characters()
    {
        var value = new string('x', 129);
        Assert.Throws<ArgumentException>(() => SqlServerAccess.CreateLogin(value, "password"));
        Assert.Throws<ArgumentException>(() => SqlServerAccess.CreateLogin("login", value));
        Assert.Contains(new string('x', 128), SqlServerAccess.Enable(new string('x', 128), true));
    }
}
