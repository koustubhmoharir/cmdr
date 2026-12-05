using Dbx.Core;

namespace Dbx.Core.Tests;

public sealed class DbxExceptionTests
{
    [Fact]
    public void Message_and_inner_exception_are_kept()
    {
        var inner = new InvalidOperationException("inner");

        var ex = new DbxException("outer message", inner);

        Assert.Equal("outer message", ex.Message);
        Assert.Same(inner, ex.InnerException);
    }
}
