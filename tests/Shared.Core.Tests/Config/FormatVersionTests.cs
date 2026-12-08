using System.Text.Json;
using Shared.Core;

namespace Shared.Core.Tests.Config;

public class FormatVersionTests
{
    // The detail for a newer format, as cmdr reports it; the version text is the assembly's and is not checked exactly.
    private const string Prefix = "uses configuration format ";
    private const string Suffix = " reads formats up to 2. Upgrade cmdr to open it.";

    private static string? TooNew(string json, int supported = 2, string app = "cmdr")
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return FormatVersion.TooNew(document.RootElement, supported, app);
    }

    [Fact]
    public void Pointer_IsTheVersionMember()
    {
        Assert.Equal("/version", FormatVersion.Pointer);
    }

    [Fact]
    public void MissingVersion_IsNotTooNew()
    {
        Assert.Null(TooNew("""{ "groups": [] }"""));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("0")]
    [InlineData("-5")]
    public void VersionNotAboveSupported_IsNotTooNew(string version)
    {
        Assert.Null(TooNew($$"""{ "version": {{version}} }"""));
    }

    [Fact]
    public void VersionAboveSupported_NamesTheFormatAndTheApp()
    {
        string? detail = TooNew("""{ "version": 3 }""");

        Assert.NotNull(detail);
        Assert.StartsWith(Prefix + "3, but cmdr ", detail);
        Assert.EndsWith(Suffix, detail);
        Assert.DoesNotContain('+', detail);
    }

    [Fact]
    public void VersionAboveSupported_UsesTheGivenAppAndLimit()
    {
        string? detail = TooNew("""{ "version": 2 }""", supported: 1, app: "logvu");

        Assert.NotNull(detail);
        Assert.StartsWith(Prefix + "2, but logvu ", detail);
        Assert.EndsWith(" reads formats up to 1. Upgrade logvu to open it.", detail);
    }

    [Theory]
    [InlineData("2.5")]
    [InlineData("3.5")]
    [InlineData("-1e30")]
    [InlineData("\"3\"")]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("[3]")]
    public void NonIntegerNonNumberOrNegative_IsNotTooNew(string version)
    {
        Assert.Null(TooNew($$"""{ "version": {{version}} }"""));
    }

    [Fact]
    public void HugeInteger_IsTooNew_AndReportsTheRawText()
    {
        string? detail = TooNew("""{ "version": 99999999999 }""");

        Assert.NotNull(detail);
        Assert.StartsWith(Prefix + "99999999999, but cmdr ", detail);
    }

    [Fact]
    public void HugeNumberBeyondDouble_IsTooNew_AndReportsTheRawText()
    {
        string? detail = TooNew("""{ "version": 1e400 }""");

        Assert.NotNull(detail);
        Assert.StartsWith(Prefix + "1e400, but cmdr ", detail);
    }

    [Fact]
    public void HugeNumber_IsTooNew_AndReportsTheRawText()
    {
        string? detail = TooNew("""{ "version": 1e30 }""");

        Assert.NotNull(detail);
        Assert.StartsWith(Prefix + "1e30, but cmdr ", detail);
    }

    [Theory]
    [InlineData("[ { \"version\": 3 } ]")]
    [InlineData("3")]
    [InlineData("\"version\"")]
    [InlineData("null")]
    public void NonObjectRoot_IsNotTooNew(string json)
    {
        Assert.Null(TooNew(json));
    }
}
