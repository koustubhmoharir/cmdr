using System.Text.Json;
using Cfgedit.Core.Schema;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The embedded meta-schemas. The expected URIs are written out here, not taken from the source's table, and each document is read
/// with System.Text.Json, so that the check does not depend on the code it tests.
/// </summary>
public sealed class EmbeddedSchemaSourceTests
{
    [Theory]
    [InlineData("http://json-schema.org/draft-04/schema", "id")]
    [InlineData("http://json-schema.org/draft-06/schema", "$id")]
    [InlineData("http://json-schema.org/draft-07/schema", "$id")]
    [InlineData("https://json-schema.org/draft/2019-09/schema", "$id")]
    [InlineData("https://json-schema.org/draft/2019-09/meta/core", "$id")]
    [InlineData("https://json-schema.org/draft/2019-09/meta/applicator", "$id")]
    [InlineData("https://json-schema.org/draft/2019-09/meta/validation", "$id")]
    [InlineData("https://json-schema.org/draft/2019-09/meta/meta-data", "$id")]
    [InlineData("https://json-schema.org/draft/2019-09/meta/format", "$id")]
    [InlineData("https://json-schema.org/draft/2019-09/meta/content", "$id")]
    [InlineData("https://json-schema.org/draft/2020-12/schema", "$id")]
    [InlineData("https://json-schema.org/draft/2020-12/meta/core", "$id")]
    [InlineData("https://json-schema.org/draft/2020-12/meta/applicator", "$id")]
    [InlineData("https://json-schema.org/draft/2020-12/meta/unevaluated", "$id")]
    [InlineData("https://json-schema.org/draft/2020-12/meta/validation", "$id")]
    [InlineData("https://json-schema.org/draft/2020-12/meta/meta-data", "$id")]
    [InlineData("https://json-schema.org/draft/2020-12/meta/format-annotation", "$id")]
    [InlineData("https://json-schema.org/draft/2020-12/meta/format-assertion", "$id")]
    [InlineData("https://json-schema.org/draft/2020-12/meta/content", "$id")]
    public void Each_embedded_document_loads_and_declares_its_own_uri(string uri, string idMember)
    {
        string? text = new EmbeddedSchemaSource().Load(new Uri(uri));

        Assert.NotNull(text);
        using JsonDocument json = JsonDocument.Parse(text);
        string? declared = json.RootElement.GetProperty(idMember).GetString();
        Assert.True(declared == uri || declared == uri + "#", $"the document declares '{declared}', not '{uri}'");
    }

    [Fact]
    public void The_empty_fragment_spelling_loads_the_same_document()
    {
        var source = new EmbeddedSchemaSource();

        string? plain = source.Load(new Uri("http://json-schema.org/draft-07/schema"));
        string? withFragment = source.Load(new Uri("http://json-schema.org/draft-07/schema#"));

        Assert.NotNull(withFragment);
        Assert.Equal(plain, withFragment);
    }

    [Theory]
    [InlineData("https://json-schema.org/draft/2099-01/schema")]
    [InlineData("https://json-schema.org/draft-07/schema")]
    [InlineData("https://json-schema.org/draft/2020-12/meta/nonexistent")]
    [InlineData("http://json-schema.org/draft/2020-12/schema")]
    [InlineData("http://example.test/schema.json")]
    public void A_uri_that_is_not_an_embedded_document_returns_null(string uri)
    {
        Assert.Null(new EmbeddedSchemaSource().Load(new Uri(uri)));
    }

    [Fact]
    public void A_relative_uri_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new EmbeddedSchemaSource().Load(new Uri("draft-07/schema", UriKind.Relative)));
    }
}
