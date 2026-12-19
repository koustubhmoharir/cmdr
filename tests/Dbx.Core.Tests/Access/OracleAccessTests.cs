using Dbx.Core.Access;
using Xunit;

namespace Dbx.Core.Tests.Access;

public class OracleAccessTests
{
    [Fact]
    public void QuotesIdentifiersAndBuildsDirectGrants()
    {
        Assert.Equal("CREATE USER \"a\"\"b\" IDENTIFIED BY \"secret\"", OracleAccess.CreateUser("a\"b", "secret"));
        Assert.Equal("GRANT \"reader\" TO \"alice\"", OracleAccess.Role("alice", "reader", true));
        Assert.Equal("REVOKE CREATE SESSION FROM \"alice\"", OracleAccess.Session("alice", false));
    }
    [Fact]
    public void RejectsUnsafePasswordsAndProtectedUsers()
    {
        foreach (var password in new[] { "", "bad\"password", "bad\npassword" })
        {
            var ex = Assert.Throws<ArgumentException>(() => OracleAccess.Password("alice", password));
            Assert.DoesNotContain(password.Length == 0 ? "bad sentinel" : password, ex.Message);
        }
        Assert.Throws<ArgumentException>(() => OracleAccess.Lock("sys", true));
        Assert.Throws<ArgumentException>(() => OracleAccess.Session("PDBADMIN", true));
        Assert.Throws<ArgumentException>(() => OracleAccess.CreateRole("a\nb"));
    }
}
