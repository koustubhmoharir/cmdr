using Dbx.Core.Catalog;

namespace Dbx.Core.Tests.Catalog;

/// <summary>
/// The major version read from a server's version text. The texts are the ones PostgreSQL and SQL Server give, and the ones a server
/// that is not one of them might give; a text with no leading number is unknown (null), never an error.
/// </summary>
public sealed class CatalogServerVersionTests
{
    [Theory]
    [InlineData("16.14", 16)]
    [InlineData("15.00.4470", 15)]
    [InlineData("16.4 (Debian 16.4-1.pgdg120+1)", 16)]
    [InlineData("9.6.24", 9)]
    [InlineData("12", 12)]
    [InlineData("  16.1", 16)]
    [InlineData("16beta1", 16)]
    public void The_major_version_is_the_leading_number(string text, int major)
    {
        Assert.Equal(major, CatalogServerVersion.MajorOf(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("unknown")]
    [InlineData("v16")]
    [InlineData(".16")]
    [InlineData("99999999999999999999")]
    public void A_text_with_no_readable_major_version_is_unknown(string? text)
    {
        Assert.Null(CatalogServerVersion.MajorOf(text));
    }
}
