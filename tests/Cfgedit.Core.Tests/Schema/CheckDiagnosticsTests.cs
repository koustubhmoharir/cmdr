using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;
using Shared.Core;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The mapping of check problems to the instance's nodes (<see cref="CheckDiagnostics.Locate"/>), to diagnostics (<see cref="CheckDiagnostics.Run"/>)
/// and the merge with the schema's diagnostics (<see cref="CheckDiagnostics.Merge"/>).
/// </summary>
public sealed class CheckDiagnosticsTests
{
    private const string Uri = "https://example.test/checked.schema.json";

    // "a~b" and "c/d" are the escaped names; "dup" is repeated; "list" holds a scalar and an object.
    private const string Text = """
        {"name": "x", "obj": {"k": 1}, "list": [10, {"q": 2}], "dup": 1, "dup": 2, "a~b": 3, "c/d": 4, "empty": {}}
        """;

    private static readonly IConfigFormat StrictJson = Formats.FromName("json")!;

    private static ConfigDocument Doc(string text = Text) => ModelTestSupport.Parse(text, StrictJson);

    private static Instance Root(ConfigDocument document) => InstanceView.FromDocument(document)!;

    // The value of the last member with the key, as the schema diagnostics read a repeated key.
    private static Instance Value(Instance root, string key) => root.Members.Last(member => member.Key == key).Value;

    private static Instance Value(Instance root, string key, int index) => Value(root, key).Items[index];

    // ----- Locate -----

    [Fact]
    public void A_value_pointer_on_a_scalar_gives_its_value_part()
    {
        Instance root = Root(Doc());

        (NodePath? node, PartKind? part) = CheckDiagnostics.Locate(root, "/name", false);

        Assert.Equal(Value(root, "name").Node, node);
        Assert.NotNull(node);
        Assert.Equal(PartKind.Value, part);
    }

    [Fact]
    public void A_value_pointer_on_a_container_gives_its_node_with_no_part()
    {
        Instance root = Root(Doc());

        (NodePath? node, PartKind? part) = CheckDiagnostics.Locate(root, "/obj", false);

        Assert.Equal(Value(root, "obj").Node, node);
        Assert.Null(part);
    }

    [Fact]
    public void OnKey_on_an_existing_member_gives_the_member_with_the_key_part()
    {
        Instance root = Root(Doc());
        InstanceMember member = root.Members.Last(item => item.Key == "name");

        (NodePath? node, PartKind? part) = CheckDiagnostics.Locate(root, "/name", true);

        Assert.Equal(member.Node, node);
        Assert.Equal(PartKind.Key, part);
    }

    [Fact]
    public void OnKey_on_a_nested_member_gives_its_key_part()
    {
        Instance root = Root(Doc());
        InstanceMember member = Value(root, "obj").Members.Single();

        (NodePath? node, PartKind? part) = CheckDiagnostics.Locate(root, "/obj/k", true);

        Assert.Equal(member.Node, node);
        Assert.Equal(PartKind.Key, part);
    }

    [Fact]
    public void An_array_item_is_found_by_its_index()
    {
        Instance root = Root(Doc());

        (NodePath? scalar, PartKind? scalarPart) = CheckDiagnostics.Locate(root, "/list/0", false);
        (NodePath? container, PartKind? containerPart) = CheckDiagnostics.Locate(root, "/list/1", false);
        (NodePath? member, PartKind? memberPart) = CheckDiagnostics.Locate(root, "/list/1/q", false);

        Assert.Equal(Value(root, "list", 0).Node, scalar);
        Assert.Equal(PartKind.Value, scalarPart);
        Assert.Equal(Value(root, "list", 1).Node, container);
        Assert.Null(containerPart);
        Assert.Equal(Value(root, "list", 1).Members.Single().Value.Node, member);
        Assert.Equal(PartKind.Value, memberPart);
    }

    [Fact]
    public void A_missing_member_is_placed_on_its_parent_object_with_or_without_OnKey()
    {
        Instance root = Root(Doc());

        (NodePath? plain, PartKind? plainPart) = CheckDiagnostics.Locate(root, "/missing", false);
        (NodePath? key, PartKind? keyPart) = CheckDiagnostics.Locate(root, "/missing", true);
        (NodePath? nested, PartKind? nestedPart) = CheckDiagnostics.Locate(root, "/obj/missing", true);

        Assert.Equal(root.Node, plain);
        Assert.Null(plainPart);
        Assert.Equal(root.Node, key);
        Assert.Null(keyPart);
        Assert.Equal(Value(root, "obj").Node, nested);
        Assert.Null(nestedPart);
    }

    [Fact]
    public void A_deeper_missing_path_is_placed_on_the_deepest_existing_value()
    {
        Instance root = Root(Doc());

        (NodePath? scalar, PartKind? scalarPart) = CheckDiagnostics.Locate(root, "/obj/k/zz/yy", false);
        (NodePath? container, PartKind? containerPart) = CheckDiagnostics.Locate(root, "/obj/nope/x", false);
        (NodePath? index, PartKind? indexPart) = CheckDiagnostics.Locate(root, "/list/5", false);

        Assert.Equal(Value(Value(root, "obj"), "k").Node, scalar);
        Assert.Equal(PartKind.Value, scalarPart);
        Assert.Equal(Value(root, "obj").Node, container);
        Assert.Null(containerPart);
        Assert.Equal(Value(root, "list").Node, index);
        Assert.Null(indexPart);
    }

    [Fact]
    public void A_null_pointer_gives_no_node()
    {
        Instance root = Root(Doc());

        (NodePath? node, PartKind? part) = CheckDiagnostics.Locate(root, null, false);

        Assert.Null(node);
        Assert.Null(part);
    }

    [Fact]
    public void The_empty_pointer_gives_the_root()
    {
        Instance root = Root(Doc());

        (NodePath? node, PartKind? part) = CheckDiagnostics.Locate(root, string.Empty, true);

        Assert.Equal(root.Node, node);
        Assert.Null(part);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("x/y")]
    public void A_pointer_that_is_not_a_JSON_pointer_gives_no_node(string pointer)
    {
        Instance root = Root(Doc());

        (NodePath? node, PartKind? part) = CheckDiagnostics.Locate(root, pointer, false);

        Assert.Null(node);
        Assert.Null(part);
    }

    [Fact]
    public void Without_an_instance_every_pointer_gives_no_node()
    {
        (NodePath? node, PartKind? part) = CheckDiagnostics.Locate(null, "/name", false);

        Assert.Null(node);
        Assert.Null(part);
    }

    [Fact]
    public void Escaped_names_are_unescaped_before_the_lookup()
    {
        Instance root = Root(Doc());

        (NodePath? tilde, _) = CheckDiagnostics.Locate(root, "/a~0b", false);
        (NodePath? slash, _) = CheckDiagnostics.Locate(root, "/c~1d", false);
        (NodePath? keyOfSlash, PartKind? keyPart) = CheckDiagnostics.Locate(root, "/c~1d", true);

        Assert.Equal(Value(root, "a~b").Node, tilde);
        Assert.Equal(Value(root, "c/d").Node, slash);
        Assert.Equal(root.Members.Single(member => member.Key == "c/d").Node, keyOfSlash);
        Assert.Equal(PartKind.Key, keyPart);
    }

    [Fact]
    public void A_repeated_key_is_the_last_member()
    {
        Instance root = Root(Doc());
        InstanceMember last = root.Members.Last(member => member.Key == "dup");

        (NodePath? value, _) = CheckDiagnostics.Locate(root, "/dup", false);
        (NodePath? key, PartKind? keyPart) = CheckDiagnostics.Locate(root, "/dup", true);

        Assert.Equal(last.Value.Node, value);
        Assert.Equal(last.Node, key);
        Assert.Equal(PartKind.Key, keyPart);
    }

    // ----- Run: the diagnostics -----

    [Fact]
    public void A_problem_becomes_a_diagnostic_with_the_check_name_pointer_and_keyword()
    {
        Instance root = Root(Doc());
        var check = new FakeConfigCheck(Uri, "cmdr")
        {
            Problems =
            [
                new ConfigCheckProblem(ConfigCheckSeverity.Error, "Duplicate group name 'x'.", "/name"),
                new ConfigCheckProblem(ConfigCheckSeverity.Warning, "suspicious", "/obj/k", OnKey: true),
            ],
        };

        IReadOnlyList<SchemaDiagnostic> found = CheckDiagnostics.Run([check], "/work/app.json", Doc());

        Assert.Equal(2, found.Count);
        Assert.Equal(SchemaSeverity.Error, found[0].Severity);
        Assert.Equal("cmdr: Duplicate group name 'x'.", found[0].Message);
        Assert.Equal("/name", found[0].InstanceLocation);
        Assert.Equal("check:cmdr", found[0].KeywordLocation);
        Assert.Equal(Value(root, "name").Node, found[0].Node);
        Assert.Equal(PartKind.Value, found[0].Part);
        Assert.Equal(SchemaSeverity.Warning, found[1].Severity);
        Assert.Equal("cmdr: suspicious", found[1].Message);
        Assert.Equal("/obj/k", found[1].InstanceLocation);
        Assert.Equal(Value(root, "obj").Members.Single().Node, found[1].Node);
        Assert.Equal(PartKind.Key, found[1].Part);
        Assert.Equal("/work/app.json", check.LastPath);
        Assert.Equal(Text, check.LastText);
    }

    [Fact]
    public void A_problem_with_no_pointer_has_no_node_and_an_empty_location()
    {
        var check = new FakeConfigCheck(Uri) { Problems = [new ConfigCheckProblem(ConfigCheckSeverity.Error, "whole document", null)] };

        SchemaDiagnostic only = Assert.Single(CheckDiagnostics.Run([check], "/work/app.json", Doc()));

        Assert.Null(only.Node);
        Assert.Null(only.Part);
        Assert.Equal(string.Empty, only.InstanceLocation);
        Assert.Equal("fake: whole document", only.Message);
        Assert.Equal("check:fake", only.KeywordLocation);
    }

    [Fact]
    public void A_check_that_throws_gives_one_warning_with_no_node_and_the_others_still_run()
    {
        var failing = new FakeConfigCheck(Uri, "broken") { Throw = new InvalidOperationException("boom") };
        var working = new FakeConfigCheck(Uri, "fine") { Problems = [new ConfigCheckProblem(ConfigCheckSeverity.Error, "bad", "/name")] };

        IReadOnlyList<SchemaDiagnostic> found = CheckDiagnostics.Run([failing, working], "/work/app.json", Doc());

        Assert.Equal(2, found.Count);
        Assert.Null(found[0].Node);
        Assert.Equal(SchemaSeverity.Warning, found[0].Severity);
        Assert.Equal("broken check failed: boom", found[0].Message);
        Assert.Equal("check:broken", found[0].KeywordLocation);
        Assert.Equal("fine: bad", found[1].Message);
    }

    // ----- Merge -----

    [Fact]
    public void A_check_diagnostic_on_the_same_node_and_severity_as_a_schema_diagnostic_is_dropped()
    {
        Instance root = Root(Doc());
        NodePath? node = Value(root, "name").Node;
        var schema = new[] { new SchemaDiagnostic(node, PartKind.Value, SchemaSeverity.Error, "schema says", "/name", "#/properties/name") };
        var checks = new[] { new SchemaDiagnostic(node, PartKind.Value, SchemaSeverity.Error, "fake: bad", "/name", "check:fake") };

        IReadOnlyList<SchemaDiagnostic> merged = CheckDiagnostics.Merge(schema, checks, Doc());

        SchemaDiagnostic only = Assert.Single(merged);
        Assert.Equal("schema says", only.Message);
    }

    [Fact]
    public void A_check_diagnostic_with_another_severity_on_the_same_node_is_kept()
    {
        Instance root = Root(Doc());
        NodePath? node = Value(root, "name").Node;
        var schema = new[] { new SchemaDiagnostic(node, PartKind.Value, SchemaSeverity.Warning, "schema warns", "/name", "#/x") };
        var checks = new[] { new SchemaDiagnostic(node, PartKind.Value, SchemaSeverity.Error, "fake: bad", "/name", "check:fake") };

        IReadOnlyList<SchemaDiagnostic> merged = CheckDiagnostics.Merge(schema, checks, Doc());

        Assert.Equal(2, merged.Count);
    }

    [Fact]
    public void A_check_diagnostic_with_no_node_is_never_dropped()
    {
        var schema = new[] { new SchemaDiagnostic(null, null, SchemaSeverity.Error, "schema whole", string.Empty, "#/required") };
        var checks = new[] { new SchemaDiagnostic(null, null, SchemaSeverity.Error, "fake: whole", string.Empty, "check:fake") };

        IReadOnlyList<SchemaDiagnostic> merged = CheckDiagnostics.Merge(schema, checks, Doc());

        Assert.Equal(2, merged.Count);
    }

    [Fact]
    public void The_merged_list_is_in_document_order_with_schema_diagnostics_first_at_one_position()
    {
        ConfigDocument document = Doc("{\n  \"a\": 1,\n  \"b\": 2\n}");
        Instance root = Root(document);
        NodePath? a = Value(root, "a").Node;
        NodePath? b = Value(root, "b").Node;
        var schema = new[] { new SchemaDiagnostic(b, PartKind.Value, SchemaSeverity.Error, "schema b", "/b", "#/b") };
        var checks = new[]
        {
            new SchemaDiagnostic(b, PartKind.Value, SchemaSeverity.Warning, "fake b", "/b", "check:fake"),
            new SchemaDiagnostic(a, PartKind.Value, SchemaSeverity.Error, "fake a", "/a", "check:fake"),
        };

        IReadOnlyList<string> messages = CheckDiagnostics.Merge(schema, checks, document).Select(item => item.Message).ToList();

        Assert.Equal(["fake a", "schema b", "fake b"], messages);
    }
}
