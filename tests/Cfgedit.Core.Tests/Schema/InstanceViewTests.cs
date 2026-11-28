using System.Globalization;
using System.Text;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>The instance view of JSON-family documents: kinds, values, node paths, duplicates, strings and depth.</summary>
public sealed class InstanceViewTests
{
    private static readonly IConfigFormat StrictJson = Formats.FromName("json")!;
    private static readonly IConfigFormat Jsonc = Formats.FromName("jsonc")!;
    private static readonly IConfigFormat Json5 = Formats.FromName("json5")!;

    private static Instance Root(string text, IConfigFormat format)
    {
        ConfigDocument document = ModelTestSupport.Parse(text, format);
        Instance? root = InstanceView.FromDocument(document);
        Assert.NotNull(root);
        return root;
    }

    private static NodePath Path(params PathStep[] steps)
    {
        return new NodePath(steps);
    }

    private static int At(string text, string fragment)
    {
        int index = text.IndexOf(fragment, StringComparison.Ordinal);
        Assert.True(index >= 0, "fragment not found: " + fragment);
        return index;
    }

    private static JsonNumber Num(string text)
    {
        Assert.True(JsonNumber.TryParse(text, out JsonNumber value));
        return value!;
    }

    private static Instance Member(Instance obj, string key)
    {
        Assert.True(obj.TryGetMember(key, out Instance? value), "missing member " + key);
        return value!;
    }

    // ----- JSON -----

    [Fact]
    public void Json_document_gives_kinds_values_and_hand_written_paths()
    {
        const string text = "{\"name\":\"x\",\"n\":[1,2.5,-3e2],\"ok\":true,\"no\":false,\"nil\":null,\"o\":{}}";
        ConfigDocument document = ModelTestSupport.Parse(text, StrictJson);

        Instance root = InstanceView.FromDocument(document)!;

        Assert.Equal(InstanceKind.Object, root.Kind);
        Assert.Equal(Path(new ItemStep(0)), root.Node);
        Assert.Equal(new[] { "name", "n", "ok", "no", "nil", "o" }, root.Keys.ToArray());

        Instance name = Member(root, "name");
        Assert.Equal(InstanceKind.String, name.Kind);
        Assert.Equal("x", name.String);
        Assert.Equal(Path(new ItemStep(0), new MemberStep("name", 0)), name.Node);

        Instance numbers = Member(root, "n");
        Assert.Equal(InstanceKind.Array, numbers.Kind);
        Assert.Equal(3, numbers.Items.Count);
        Assert.Equal("1", numbers.Items[0].NumberText);
        Assert.Equal("2.5", numbers.Items[1].NumberText);
        Assert.Equal(Num("2.5"), numbers.Items[1].Number);
        Assert.Equal(Num("-300"), numbers.Items[2].Number);
        Assert.Equal("-3e2", numbers.Items[2].NumberText);
        Assert.Equal(Path(new ItemStep(0), new MemberStep("n", 0), new ItemStep(1)), numbers.Items[1].Node);
        Assert.Equal(At(text, "2.5"), numbers.Items[1].Start);
        Assert.Equal(At(text, "2.5") + 3, numbers.Items[1].End);

        Assert.Equal(InstanceKind.Boolean, Member(root, "ok").Kind);
        Assert.True(Member(root, "ok").Boolean);
        Assert.False(Member(root, "no").Boolean);
        Assert.Equal(InstanceKind.Null, Member(root, "nil").Kind);

        Instance empty = Member(root, "o");
        Assert.Equal(InstanceKind.Object, empty.Kind);
        Assert.Empty(empty.Members);
        Assert.Equal(Path(new ItemStep(0), new MemberStep("o", 0)), empty.Node);

        // The member's span runs from its key to the end of its value; the key's span is given separately.
        InstanceMember nameMember = root.Members[0];
        Assert.Equal(At(text, "\"name\""), nameMember.KeyStart);
        Assert.Equal(At(text, "\"name\"") + 6, nameMember.KeyEnd);
        Assert.Equal(At(text, "\"name\""), nameMember.Value.Start);
        Assert.Equal(At(text, "\"x\"") + 3, nameMember.Value.End);
        Assert.False(nameMember.IsDuplicate);
    }

    [Fact]
    public void Every_instance_path_resolves_to_a_tree_node_at_the_same_span()
    {
        const string text = "{\"a\":[{\"b\":1},[true,null]],\"c\":\"d\"}";
        ConfigDocument document = ModelTestSupport.Parse(text, StrictJson);
        Instance root = InstanceView.FromDocument(document)!;

        AssertPathsResolve(document, root);

        Assert.Equal(Path(new ItemStep(0), new MemberStep("a", 0), new ItemStep(0), new MemberStep("b", 0)), Member(Member(root, "a").Items[0], "b").Node);
        Assert.Equal(Path(new ItemStep(0), new MemberStep("a", 0), new ItemStep(1), new ItemStep(1)), Member(root, "a").Items[1].Items[1].Node);
    }

    [Fact]
    public void A_root_scalar_is_the_root_value()
    {
        Instance root = Root("\"hi\"", StrictJson);

        Assert.Equal(InstanceKind.String, root.Kind);
        Assert.Equal("hi", root.String);
        Assert.Equal(Path(new ItemStep(0)), root.Node);
        Assert.Equal(0, root.Start);
        Assert.Equal(4, root.End);
    }

    [Fact]
    public void Negative_zero_is_the_number_zero_and_keeps_its_text()
    {
        Instance root = Root("-0", StrictJson);

        Assert.Equal(InstanceKind.Number, root.Kind);
        Assert.Equal(Num("0"), root.Number);
        Assert.Equal("-0", root.NumberText);
    }

    [Fact]
    public void Empty_object_root_has_no_members_and_its_span_is_the_braces()
    {
        Instance root = Root("{}", StrictJson);

        Assert.Equal(InstanceKind.Object, root.Kind);
        Assert.Empty(root.Members);
        Assert.Empty(root.Keys);
        Assert.Equal(Path(new ItemStep(0)), root.Node);
        Assert.Equal(0, root.Start);
        Assert.Equal(2, root.End);
    }

    [Fact]
    public void Surrounding_whitespace_is_not_part_of_the_root_span()
    {
        Instance root = Root("  [ ]  ", StrictJson);

        Assert.Equal(InstanceKind.Array, root.Kind);
        Assert.Empty(root.Items);
        Assert.Equal(2, root.Start);
        Assert.Equal(5, root.End);
    }

    [Fact]
    public void A_duplicate_key_is_marked_on_the_later_member_and_the_last_one_wins()
    {
        Instance root = Root("{\"a\":1,\"a\":2}", StrictJson);

        Assert.Equal(2, root.Members.Count);
        Assert.False(root.Members[0].IsDuplicate);
        Assert.True(root.Members[1].IsDuplicate);
        Assert.Equal(Path(new ItemStep(0), new MemberStep("a", 0)), root.Members[0].Node);
        Assert.Equal(Path(new ItemStep(0), new MemberStep("a", 1)), root.Members[1].Node);
        Assert.Equal(new[] { "a" }, root.Keys.ToArray());
        Assert.True(root.TryGetMember("a", out Instance? last));
        Assert.Equal("2", last!.NumberText);
    }

    [Fact]
    public void Strings_are_decoded_exactly_for_every_nasty_string_as_a_value_and_as_a_key()
    {
        foreach (string nasty in NastyStrings.All)
        {
            string text = "{\"" + JsonEscape(nasty) + "\":\"" + JsonEscape(nasty) + "\"}";
            ConfigDocument document = ModelTestSupport.Parse(text, StrictJson);

            Instance root = InstanceView.FromDocument(document)!;

            Assert.Single(root.Members);
            Assert.True(string.Equals(nasty, root.Members[0].Key, StringComparison.Ordinal), "key: " + Describe(nasty));
            Assert.True(string.Equals(nasty, root.Members[0].Value.String, StringComparison.Ordinal), "value: " + Describe(nasty));
        }
    }

    [Fact]
    public void Nested_depth_200_builds_and_its_leaf_has_the_matching_path()
    {
        string text = new string('[', 200) + "1" + new string(']', 200);
        ConfigDocument document = ModelTestSupport.Parse(text, StrictJson);

        Instance node = InstanceView.FromDocument(document)!;
        // 200 arrays: the root array is at /Item(0), and the number is the first item of the 200th array, at 201 steps.
        for (int level = 1; level <= 200; level++)
        {
            Assert.Equal(InstanceKind.Array, node.Kind);
            Assert.Single(node.Items);
            node = node.Items[0];
        }

        Assert.Equal(InstanceKind.Number, node.Kind);
        Assert.Equal("1", node.NumberText);
        Assert.Equal(new NodePath(Enumerable.Repeat<PathStep>(new ItemStep(0), 201)), node.Node);
        DocNode? leaf = document.Resolve(node.Node!);
        Assert.NotNull(leaf);
        Assert.Equal(NodeKind.JsonScalar, leaf.Kind);
    }

    [Fact]
    public void A_document_in_a_format_with_no_instance_view_gives_null()
    {
        // XML and .env have no instance view. TOML and YAML have one from S4 (see InstanceViewTomlTests and InstanceViewYamlTests).
        Assert.Null(InstanceView.FromDocument(ModelTestSupport.Parse("<a/>", Formats.FromName("xml")!)));
        Assert.Null(InstanceView.FromDocument(ModelTestSupport.Parse("A=1", Formats.FromName("env")!)));
    }

    // ----- JSONC -----

    [Fact]
    public void Jsonc_comments_are_not_data_and_the_root_is_still_found()
    {
        const string text = "// head\n{ // c1\n  \"a\": /* x */ 1, /* y */ \"b\": [ // z\n    2 ], \"c\": \"s\" // tail\n}\n// end";
        ConfigDocument document = ModelTestSupport.Parse(text, Jsonc);

        Instance root = InstanceView.FromDocument(document)!;

        Assert.Equal(InstanceKind.Object, root.Kind);
        Assert.Equal(new[] { "a", "b", "c" }, root.Keys.ToArray());
        Assert.Equal(3, root.Members.Count);
        Instance b = Member(root, "b");
        Assert.Single(b.Items);
        Assert.Equal("2", b.Items[0].NumberText);
        Assert.Equal(Path(new ItemStep(0), new MemberStep("b", 0), new ItemStep(0)), b.Items[0].Node);
        Assert.Equal("s", Member(root, "c").String);
        Assert.Equal(Path(new ItemStep(0), new MemberStep("c", 0)), Member(root, "c").Node);
        AssertPathsResolve(document, root);
    }

    [Fact]
    public void Jsonc_comments_around_the_root_are_skipped()
    {
        Instance root = Root("/* lead */ [1] /* trail */", Jsonc);

        Assert.Equal(InstanceKind.Array, root.Kind);
        Assert.Single(root.Items);
        Assert.Equal(Path(new ItemStep(0)), root.Node);
    }

    // ----- JSON5 -----

    [Fact]
    public void Json5_forms_are_kinds_and_values_with_their_source_text()
    {
        const string text = "{ unquoted: 0x1F, 'single': 'it\\'s', inf: Infinity, neg: -Infinity, nan: NaN, plus: +5, half: .5, trail: 5., big: 1e3, }";
        ConfigDocument document = ModelTestSupport.Parse(text, Json5);

        Instance root = InstanceView.FromDocument(document)!;

        Assert.Equal(new[] { "unquoted", "single", "inf", "neg", "nan", "plus", "half", "trail", "big" }, root.Keys.ToArray());

        Instance hex = Member(root, "unquoted");
        Assert.Equal(InstanceKind.Number, hex.Kind);
        Assert.Equal("0x1F", hex.NumberText);
        Assert.Equal(Num("31"), hex.Number);
        Assert.Equal(At(text, "unquoted"), root.Members[0].KeyStart);

        InstanceMember single = root.Members[1];
        Assert.Equal("single", single.Key);
        Assert.Equal("it's", single.Value.String);
        Assert.Equal(At(text, "'single'"), single.KeyStart);
        Assert.Equal(At(text, "'single'") + 8, single.KeyEnd);

        Assert.Equal(JsonNumber.PositiveInfinity, Member(root, "inf").Number);
        Assert.Equal("Infinity", Member(root, "inf").NumberText);
        Assert.Equal(JsonNumber.NegativeInfinity, Member(root, "neg").Number);
        Assert.Equal("-Infinity", Member(root, "neg").NumberText);
        Assert.Equal(JsonNumber.NaN, Member(root, "nan").Number);
        Assert.Equal("+5", Member(root, "plus").NumberText);
        Assert.Equal(Num("5"), Member(root, "plus").Number);
        Assert.Equal(Num("0.5"), Member(root, "half").Number);
        Assert.Equal("5.", Member(root, "trail").NumberText);
        Assert.Equal(Num("5"), Member(root, "trail").Number);
        Assert.Equal(Num("1000"), Member(root, "big").Number);
        AssertPathsResolve(document, root);
    }

    [Fact]
    public void Json5_non_finite_numbers_are_not_integers()
    {
        Instance root = Root("[Infinity, NaN]", Json5);

        Assert.False(root.Items[0].Number.IsInteger);
        Assert.False(root.Items[1].Number.IsInteger);
        Assert.False(root.Items[0].Number.IsFinite);
    }

    // ----- Duplicates across the tree -----

    [Fact]
    public void Member_paths_number_repeated_keys_within_their_own_object_only()
    {
        Instance root = Root("{\"x\":{\"a\":1,\"a\":2},\"a\":3}", StrictJson);

        Instance inner = Member(root, "x");
        Assert.Equal(Path(new ItemStep(0), new MemberStep("x", 0), new MemberStep("a", 1)), inner.Members[1].Node);
        Assert.Equal(Path(new ItemStep(0), new MemberStep("a", 0)), root.Members[1].Node);
        Assert.True(inner.Members[1].IsDuplicate);
        Assert.False(root.Members[1].IsDuplicate);
    }

    // ----- Helpers -----

    private static void AssertPathsResolve(ConfigDocument document, Instance instance)
    {
        if (instance.Node is not null)
        {
            DocNode? node = document.Resolve(instance.Node);
            Assert.NotNull(node);
            Assert.Equal(instance.Start, node.Start);
            Assert.Equal(instance.End, node.End);
        }

        foreach (Instance item in instance.Items)
        {
            AssertPathsResolve(document, item);
        }

        foreach (InstanceMember member in instance.Members)
        {
            AssertPathsResolve(document, member.Value);
        }
    }

    /// <summary>Escapes a string for a JSON literal: quote, backslash, and every control or non-ASCII character as \uXXXX.</summary>
    private static string JsonEscape(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            switch (c)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                default:
                    if (c < 0x20 || c >= 0x7F)
                    {
                        builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(c);
                    }

                    break;
            }
        }

        return builder.ToString();
    }

    private static string Describe(string value)
    {
        return string.Join(" ", value.Select(c => ((int)c).ToString("x4", CultureInfo.InvariantCulture)));
    }
}
