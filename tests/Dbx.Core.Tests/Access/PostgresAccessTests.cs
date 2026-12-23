using Dbx.Core.Access;

namespace Dbx.Core.Tests.Access;

public class PostgresAccessTests
{
    [Fact]
    public void QuotesIdentifiersAndEscapeLiterals()
    {
        Assert.Equal("CREATE ROLE \"a\"\"b\" LOGIN PASSWORD E'x\\\\y''z'", PostgresAccess.Create("a\"b", "x\\y'z"));
        Assert.Equal("GRANT CONNECT ON DATABASE \"a\"\"b\" TO \"user\"", PostgresAccess.Connect("user", "a\"b", true));
    }

    [Fact]
    public void RejectsBuiltinsAndNul()
    {
        Assert.Throws<ArgumentException>(() => PostgresAccess.SetLogin("pg_test", true));
        Assert.Equal("GRANT \"pg_read_all_data\" TO \"user\"", PostgresAccess.Membership("pg_read_all_data", "user", true));
        Assert.Throws<ArgumentException>(() => PostgresAccess.Create("a\0b", null));
    }

    [Fact]
    public void RejectsInvalidPasswordsAndLongNewRoleNames()
    {
        Assert.Throws<ArgumentException>(() => PostgresAccess.Create("user", ""));
        Assert.Throws<ArgumentException>(() => PostgresAccess.SetPassword("user", "secret\n"));
        Assert.Throws<ArgumentException>(() => PostgresAccess.Create(new string('é', 32), null));
        Assert.Contains("NOLOGIN", PostgresAccess.Create(new string('é', 31), null));
    }
}
