using Dbx.Core.Language;
using Dbx.Core.Templates;

namespace Dbx.Core.Tests.Language;

public sealed class OracleLanguageTests
{
    [Theory]
    [InlineData("EMPLOYEES", "EMPLOYEES")]
    [InlineData("Employees", "\"Employees\"")]
    [InlineData("employees", "\"employees\"")]
    [InlineData("SELECT", "\"SELECT\"")]
    [InlineData("A\"B", "\"A\"\"B\"")]
    public void Identifiers_preserve_case_and_escape_quotes(string name, string expected) =>
        Assert.Equal(expected, SqlNames.Identifier(name, SqlDialectKind.Oracle));

    [Fact]
    public void Oracle_vocabulary_is_available()
    {
        Assert.Same(SqlVocabulary.Oracle, SqlVocabulary.For(OracleDialect.Instance));
        Assert.Contains("select", SqlVocabulary.Oracle.Keywords);
        Assert.Contains("nvl", SqlVocabulary.Oracle.Functions);
        Assert.Contains("varchar2", SqlVocabulary.Oracle.Types);
    }
}
