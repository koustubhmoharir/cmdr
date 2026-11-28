using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The in-file <c>$schema</c> reference of the JSON family, and the conversion of a reference into a URI: URIs kept, Unix paths
/// resolved against the document's folder, Windows paths recognised on every platform and converted only on Windows.
/// </summary>
public sealed class SchemaReferenceTests
{
    private static readonly IConfigFormat Jsonc = Formats.FromName("jsonc")!;

    // A folder that is absolute on every platform, so that the document path is valid everywhere.
    private static readonly string DocumentPath = Path.Combine(Path.GetTempPath(), "cfgedit-refs", "app.json");

    [Theory]
    [InlineData("{\"$schema\": \"a.json\"}", "a.json")]
    [InlineData("{\"$schema\": \"a.json\", \"$schema\": \"b.json\"}", "b.json")]
    [InlineData("{\"$schema\": \"a.json\", \"$schema\": 5}", "a.json")]
    [InlineData("{\"$schema\": 5}", null)]
    [InlineData("{\"nested\": {\"$schema\": \"a.json\"}}", null)]
    [InlineData("[{\"$schema\": \"a.json\"}]", null)]
    [InlineData("{\"x\": 1}", null)]
    [InlineData("// note\n{ /* first */ \"$schema\": \"s.json\" }", "s.json")]
    public void Find_names_the_last_top_level_schema_member_whose_value_is_a_string(string text, string? expected)
    {
        FoundReference? found = SchemaReference.Find(ModelTestSupport.Parse(text, Jsonc));

        Assert.Equal(expected, found?.Text);
    }

    [Fact]
    public void The_reference_points_at_the_member_that_holds_it()
    {
        ConfigDocument document = ModelTestSupport.Parse("{\n  \"$schema\": \"s.json\"\n}", Jsonc);

        FoundReference found = Assert.IsType<FoundReference>(SchemaReference.Find(document));

        DocNode node = Assert.IsType<DocNode>(document.Resolve(found.Node));
        Assert.Contains(node.Parts, part => part.Kind == PartKind.Key && part.Value == "$schema");
    }

    [Theory]
    [InlineData("xml", "<root schema=\"s.json\"/>")]
    [InlineData("env", "SCHEMA_URL=s.json\n")]
    public void Formats_with_no_reference_give_null(string format, string text)
    {
        Assert.Null(SchemaReference.Find(ModelTestSupport.Parse(text, Formats.FromName(format)!)));
    }

    [Theory]
    [InlineData("# yaml-language-server: $schema=./a.json\nname: x\n", "./a.json")]
    [InlineData("name: x\n# yaml-language-server: $schema=b.json   \n", "b.json")]
    [InlineData("# yaml-language-server: $schema=first.json\n# yaml-language-server: $schema=second.json\nname: x\n", "first.json")]
    [InlineData("$schema: s.json\nname: x\n", "s.json")]
    [InlineData("# yaml-language-server: $schema=m.json\n$schema: s.json\n", "m.json")]
    [InlineData("name: x\n---\n$schema: s.json\n", null)]
    [InlineData("# yaml-language-server: schema=x.json\nname: x\n", null)]
    [InlineData("# $schema=x.json\nname: x\n", null)]
    [InlineData("nested:\n  $schema: s.json\n", null)]
    [InlineData("$schema: 5\n", null)]
    [InlineData("name: x\n", null)]
    public void Yaml_finds_the_first_modeline_in_the_file_and_then_the_first_documents_top_level_schema(string text, string? expected)
    {
        FoundReference? found = SchemaReference.Find(ModelTestSupport.Parse(text, EditTestSupport.Yaml));

        Assert.Equal(expected, found?.Text);
    }

    [Fact]
    public void A_yaml_modeline_points_at_its_comment_and_a_schema_key_at_its_member()
    {
        ConfigDocument modeline = ModelTestSupport.Parse("# yaml-language-server: $schema=s.json\nname: x\n", EditTestSupport.Yaml);
        ConfigDocument key = ModelTestSupport.Parse("$schema: s.json\nname: x\n", EditTestSupport.Yaml);

        DocNode comment = Assert.IsType<DocNode>(modeline.Resolve(Assert.IsType<FoundReference>(SchemaReference.Find(modeline)).Node));
        DocNode member = Assert.IsType<DocNode>(key.Resolve(Assert.IsType<FoundReference>(SchemaReference.Find(key)).Node));

        Assert.Equal(NodeKind.YamlComment, comment.Kind);
        Assert.Equal(" yaml-language-server: $schema=s.json", comment.Parts.Single(part => part.Kind == PartKind.Comment).Value);
        Assert.Equal(NodeKind.YamlScalar, member.Kind);
        Assert.Contains(member.Parts, part => part.Kind == PartKind.Key && part.Value == "$schema");
    }

    [Theory]
    [InlineData("#:schema ./a.toml\nname = \"x\"\n", "./a.toml")]
    [InlineData("# intro\n#:schema ./a.toml\n[server]\nport = 1\n", "./a.toml")]
    [InlineData("name = \"x\"\n#:schema ./a.toml\n", null)]
    [InlineData("[server]\n#:schema x.toml\nport = 1\n", null)]
    [InlineData("\"$schema\" = \"s.json\"\nname = \"x\"\n", "s.json")]
    [InlineData("#:schema m.toml\n\"$schema\" = \"s.json\"\n", "m.toml")]
    [InlineData("#: schema x.toml\n", null)]
    [InlineData("[server]\n\"$schema\" = \"s.json\"\n", null)]
    [InlineData("name = \"x\"\n", null)]
    public void Toml_finds_a_schema_directive_before_the_first_key_or_header_and_then_the_top_level_schema(string text, string? expected)
    {
        FoundReference? found = SchemaReference.Find(ModelTestSupport.Parse(text, EditTestSupport.Toml));

        Assert.Equal(expected, found?.Text);
    }

    [Fact]
    public void A_toml_directive_points_at_its_comment()
    {
        ConfigDocument document = ModelTestSupport.Parse("#:schema s.toml\nname = \"x\"\n", EditTestSupport.Toml);

        DocNode comment = Assert.IsType<DocNode>(document.Resolve(Assert.IsType<FoundReference>(SchemaReference.Find(document)).Node));

        Assert.Equal(NodeKind.TomlComment, comment.Kind);
        Assert.Equal(":schema s.toml", comment.Parts.Single(part => part.Kind == PartKind.Comment).Value);
    }

    [SkippableFact]
    public void A_unix_absolute_path_is_a_file_uri()
    {
        Skip.If(OperatingSystem.IsWindows(), "The expected URI is a Unix path's; on Windows the same text is a Windows path.");

        Uri uri = SchemaReferences.ToUri("/srv/schemas/app.json", "/home/u/app.json");

        Assert.Equal("file:///srv/schemas/app.json", uri.AbsoluteUri);
    }

    [SkippableFact]
    public void A_relative_path_resolves_against_the_document_folder()
    {
        Skip.If(OperatingSystem.IsWindows(), "The expected URI is a Unix path's.");

        Uri uri = SchemaReferences.ToUri("schemas/app.schema.json", "/home/u/proj/app.json");

        Assert.Equal("file:///home/u/proj/schemas/app.schema.json", uri.AbsoluteUri);
    }

    [SkippableFact]
    public void Parent_folders_are_normalised()
    {
        Skip.If(OperatingSystem.IsWindows(), "The expected URI is a Unix path's.");

        Uri uri = SchemaReferences.ToUri("../shared/s.json", "/home/u/proj/app.json");

        Assert.Equal("file:///home/u/shared/s.json", uri.AbsoluteUri);
    }

    [SkippableFact]
    public void Spaces_and_hash_signs_in_a_path_are_kept_in_the_path()
    {
        Skip.If(OperatingSystem.IsWindows(), "The path is a Unix path.");

        Uri uri = SchemaReferences.ToUri("/tmp/my schema#1.json", "/x/app.json");

        Assert.Equal("/tmp/my schema#1.json", uri.LocalPath);
        Assert.Equal("file:///tmp/my%20schema%231.json", uri.AbsoluteUri);
    }

    [Theory]
    [InlineData("file:///x/s.json", "file:///x/s.json")]
    [InlineData("https://example.test/s.json", "https://example.test/s.json")]
    [InlineData("urn:example:schema", "urn:example:schema")]
    [InlineData("http://json-schema.org/draft-07/schema#", "http://json-schema.org/draft-07/schema#")]
    public void An_absolute_uri_is_kept(string reference, string expected)
    {
        Uri uri = SchemaReferences.ToUri(reference, DocumentPath);

        Assert.Equal(expected, uri.AbsoluteUri);
    }

    [Theory]
    [InlineData("", "the schema reference is empty")]
    [InlineData("   ", "the schema reference is empty")]
    [InlineData("http://", "'http://' is not a valid URI")]
    [InlineData("http://[bad", "'http://[bad' is not a valid URI")]
    [InlineData("https:///schema.json", "'https:///schema.json' is not a valid URI")]
    public void A_reference_that_is_neither_a_uri_nor_a_path_is_an_error_naming_it(string reference, string message)
    {
        CfgeditException ex = Assert.Throws<CfgeditException>(() => SchemaReferences.ToUri(reference, DocumentPath));

        Assert.Equal(message, ex.Message);
    }

    [SkippableFact]
    public void Windows_path_forms_are_file_uris_on_windows()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "A Windows path is converted to a file URI only on Windows.");

        Uri drive = SchemaReferences.ToUri(@"C:\x\s.json", DocumentPath);
        Uri unc = SchemaReferences.ToUri(@"\\server\share\s.json", DocumentPath);

        Assert.Equal("file", drive.Scheme);
        Assert.Equal(@"C:\x\s.json", drive.LocalPath);
        Assert.Equal("file", unc.Scheme);
        Assert.Equal(@"\\server\share\s.json", unc.LocalPath);
    }

    [SkippableFact]
    public void Windows_path_forms_are_a_problem_on_other_systems()
    {
        Skip.If(OperatingSystem.IsWindows(), "On Windows a Windows path is a file URI.");

        CfgeditException drive = Assert.Throws<CfgeditException>(() => SchemaReferences.ToUri(@"C:\x\s.json", DocumentPath));
        CfgeditException unc = Assert.Throws<CfgeditException>(() => SchemaReferences.ToUri(@"\\server\share\s.json", DocumentPath));

        Assert.Equal(@"'C:\x\s.json' is a Windows path, which cannot be used on this system", drive.Message);
        Assert.Equal(@"'\\server\share\s.json' is a Windows path, which cannot be used on this system", unc.Message);
    }
}
