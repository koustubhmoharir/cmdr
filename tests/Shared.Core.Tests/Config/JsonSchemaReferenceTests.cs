using System.Text;
using Shared.Core;

namespace Shared.Core.Tests.Config;

public class JsonSchemaReferenceTests
{
    private const string Schema = "https://example.test/schemas/cmdr-config.schema.json";

    [Fact]
    public void Read_returns_the_schema_on_the_first_line()
    {
        using var dir = new TempDir();
        string path = Write(dir, "{\"$schema\": \"" + Schema + "\"}");

        Assert.Equal(Schema, JsonSchemaReference.Read(path));
    }

    [Fact]
    public void Read_finds_the_schema_after_other_members()
    {
        using var dir = new TempDir();
        string path = Write(dir, "{\"version\": 4, \"groups\": [{\"name\": \"a\"}], \"$schema\": \"" + Schema + "\"}");

        Assert.Equal(Schema, JsonSchemaReference.Read(path));
    }

    [Fact]
    public void Read_skips_comments_and_allows_trailing_commas()
    {
        using var dir = new TempDir();
        string path = Write(dir, "// the config\n{ /* first */ \"groups\": [1,], \"$schema\": \"" + Schema + "\", }");

        Assert.Equal(Schema, JsonSchemaReference.Read(path));
    }

    [Fact]
    public void Read_ignores_a_nested_schema_member()
    {
        using var dir = new TempDir();
        string path = Write(dir, "{\"groups\": [{\"$schema\": \"nested\"}], \"meta\": {\"$schema\": \"deep\"}, \"$schema\": \"" + Schema + "\"}");

        Assert.Equal(Schema, JsonSchemaReference.Read(path));
    }

    [Fact]
    public void Read_gives_null_when_the_schema_is_only_nested()
    {
        using var dir = new TempDir();
        string path = Write(dir, "{\"groups\": [{\"$schema\": \"" + Schema + "\"}]}");

        Assert.Null(JsonSchemaReference.Read(path));
    }

    [Fact]
    public void Read_gives_null_beyond_the_first_4096_bytes()
    {
        using var dir = new TempDir();
        string padding = new string('x', JsonSchemaReference.MaxBytes);
        string path = Write(dir, "{\"pad\": \"" + padding + "\", \"$schema\": \"" + Schema + "\"}");

        Assert.Null(JsonSchemaReference.Read(path));
    }

    [Fact]
    public void Read_finds_the_schema_within_the_first_4096_bytes()
    {
        using var dir = new TempDir();
        string padding = new string('x', JsonSchemaReference.MaxBytes / 2);
        string path = Write(dir, "{\"pad\": \"" + padding + "\", \"$schema\": \"" + Schema + "\"}");

        Assert.Equal(Schema, JsonSchemaReference.Read(path));
    }

    [Fact]
    public void Read_skips_a_utf8_byte_order_mark()
    {
        using var dir = new TempDir();
        string path = dir.File("bom.json");
        byte[] bom = [0xEF, 0xBB, 0xBF];
        File.WriteAllBytes(path, [.. bom, .. Encoding.UTF8.GetBytes("{\"$schema\": \"" + Schema + "\"}")]);

        Assert.Equal(Schema, JsonSchemaReference.Read(path));
    }

    [Fact]
    public void Read_gives_null_for_a_utf16_file()
    {
        using var dir = new TempDir();
        string path = dir.File("utf16.json");
        File.WriteAllText(path, "{\"$schema\": \"" + Schema + "\"}", Encoding.Unicode);

        Assert.Null(JsonSchemaReference.Read(path));
    }

    [Fact]
    public void Read_gives_null_for_malformed_json_before_the_member()
    {
        using var dir = new TempDir();
        string path = Write(dir, "{\"groups\": [1,,], \"$schema\": \"" + Schema + "\"}");

        Assert.Null(JsonSchemaReference.Read(path));
    }

    [Fact]
    public void Read_keeps_a_schema_found_before_malformed_json()
    {
        using var dir = new TempDir();
        string path = Write(dir, "{\"$schema\": \"" + Schema + "\", ]]] broken");

        Assert.Equal(Schema, JsonSchemaReference.Read(path));
    }

    [Fact]
    public void Read_gives_the_schema_of_a_file_cut_off_after_it()
    {
        using var dir = new TempDir();
        string path = Write(dir, "{\"$schema\": \"" + Schema + "\", \"groups\": [{\"name\": \"a");

        Assert.Equal(Schema, JsonSchemaReference.Read(path));
    }

    [Fact]
    public void Read_gives_null_for_a_file_cut_off_before_the_schema()
    {
        using var dir = new TempDir();
        string path = Write(dir, "{\"groups\": [{\"name\": \"a\"}], \"$sch");

        Assert.Null(JsonSchemaReference.Read(path));
    }

    [Fact]
    public void Read_gives_null_when_the_schema_is_not_a_string()
    {
        using var dir = new TempDir();
        string path = Write(dir, "{\"$schema\": 4}");

        Assert.Null(JsonSchemaReference.Read(path));
    }

    [Fact]
    public void Read_gives_null_for_a_schema_with_an_unpaired_surrogate()
    {
        using var dir = new TempDir();
        string path = Write(dir, "{\"$schema\": \"\\ud800\"}");

        Assert.Null(JsonSchemaReference.Read(path));
    }

    [Fact]
    public void Read_gives_null_for_a_root_that_is_not_an_object()
    {
        using var dir = new TempDir();
        string path = Write(dir, "[{\"$schema\": \"" + Schema + "\"}]");

        Assert.Null(JsonSchemaReference.Read(path));
    }

    [Fact]
    public void Read_gives_null_for_a_missing_file_and_for_a_directory()
    {
        using var dir = new TempDir();

        Assert.Null(JsonSchemaReference.Read(dir.File("missing.json")));
        Assert.Null(JsonSchemaReference.Read(dir.Path));
    }

    [Theory]
    [InlineData("https://example.test/schemas/cmdr-config.schema.json")]
    [InlineData("https://example.test/schemas/cmdr-config.schema.json#")]
    [InlineData("https://mirror.test/other/cmdr-config.schema.json")]
    [InlineData("../schemas/cmdr-config.schema.json")]
    [InlineData("..\\schemas\\cmdr-config.schema.json")]
    [InlineData("https://mirror.test/cmdr-config.schema.json?version=2#top")]
    public void Names_accepts_the_schema_by_its_last_segment(string reference)
    {
        using var dir = new TempDir();
        string path = Write(dir, "{\"$schema\": \"" + reference.Replace("\\", "\\\\") + "\"}");

        Assert.True(JsonSchemaReference.Names(path, Schema));
    }

    [Theory]
    [InlineData("https://example.test/schemas/other.schema.json")]
    [InlineData("https://example.test/schemas/cmdr-config.schema.json.bak")]
    [InlineData("https://example.test/")]
    [InlineData("")]
    public void Names_rejects_another_schema(string reference)
    {
        using var dir = new TempDir();
        string path = Write(dir, "{\"$schema\": \"" + reference + "\"}");

        Assert.False(JsonSchemaReference.Names(path, Schema));
    }

    [Fact]
    public void Names_is_false_without_a_readable_schema()
    {
        using var dir = new TempDir();
        string path = Write(dir, "{\"groups\": []}");

        Assert.False(JsonSchemaReference.Names(path, Schema));
        Assert.False(JsonSchemaReference.Names(dir.File("missing.json"), Schema));
    }

    private static string Write(TempDir dir, string text)
    {
        string path = dir.File("config.json");
        File.WriteAllText(path, text);
        return path;
    }
}
