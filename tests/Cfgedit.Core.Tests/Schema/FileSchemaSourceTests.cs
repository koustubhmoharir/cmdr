using System.Text;
using Cfgedit.Core.Schema;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>Reading schema documents from <c>file:</c> URIs, on a temporary folder that each test makes and removes.</summary>
public sealed class FileSchemaSourceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("cfgedit-schema-files-").FullName;

    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void A_missing_file_returns_null()
    {
        var uri = new Uri(Path.Combine(_folder, "missing.json"));

        Assert.Null(new FileSchemaSource().Load(uri));
    }

    [Fact]
    public void An_existing_file_returns_its_text()
    {
        string path = Path.Combine(_folder, "schema.json");
        File.WriteAllText(path, "{\"title\": \"x\"}", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        Assert.Equal("{\"title\": \"x\"}", new FileSchemaSource().Load(new Uri(path)));
    }

    [Fact]
    public void A_file_of_exactly_the_limit_loads()
    {
        string path = Path.Combine(_folder, "exact.json");
        File.WriteAllBytes(path, new byte[16]);

        Assert.NotNull(new FileSchemaSource(maxBytes: 16).Load(new Uri(path)));
    }

    [Fact]
    public void A_file_just_over_the_limit_is_refused_with_its_uri()
    {
        string path = Path.Combine(_folder, "big.json");
        File.WriteAllBytes(path, new byte[17]);
        var uri = new Uri(path);

        CfgeditException ex = Assert.Throws<CfgeditException>(() => new FileSchemaSource(maxBytes: 16).Load(uri));

        Assert.Contains("schema is larger than 16 bytes", ex.Message);
        Assert.Equal(uri.AbsoluteUri, ex.Path);
    }

    [Fact]
    public void The_default_limit_is_ten_megabytes_in_the_message()
    {
        string path = Path.Combine(_folder, "huge.json");
        using (FileStream stream = File.Create(path))
        {
            stream.SetLength(SchemaResolver.MaxDocumentBytes + 1L);
        }

        CfgeditException ex = Assert.Throws<CfgeditException>(() => new FileSchemaSource().Load(new Uri(path)));

        Assert.Equal("schema is larger than 10 MB", ex.Message);
    }

    [Fact]
    public void A_folder_is_a_cfgedit_exception_with_its_uri()
    {
        string folder = Path.Combine(_folder, "a-folder.json");
        Directory.CreateDirectory(folder);
        var uri = new Uri(folder);

        CfgeditException ex = Assert.Throws<CfgeditException>(() => new FileSchemaSource().Load(uri));

        Assert.Contains("is a folder", ex.Message);
        Assert.Equal(uri.AbsoluteUri, ex.Path);
    }

    [Fact]
    public void A_utf16_file_with_a_byte_order_mark_decodes_without_the_mark()
    {
        const string content = "{\"title\": \"café\"}";
        string path = Path.Combine(_folder, "utf16.json");
        byte[] preamble = Encoding.Unicode.GetPreamble();
        File.WriteAllBytes(path, [.. preamble, .. Encoding.Unicode.GetBytes(content)]);

        Assert.Equal(content, new FileSchemaSource().Load(new Uri(path)));
    }

    [Fact]
    public void A_uri_that_is_not_a_file_uri_returns_null_without_reading_anything()
    {
        Assert.Null(new FileSchemaSource().Load(new Uri("http://localhost:1234/integer.json")));
    }

    [Fact]
    public void A_relative_uri_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new FileSchemaSource().Load(new Uri("schema.json", UriKind.Relative)));
    }
}
