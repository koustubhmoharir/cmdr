using System.Collections.Concurrent;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The JSON-Schema-Test-Suite for draft-04, draft-06, draft-07, 2019-09 and 2020-12: every required file (the top-level ones), every group,
/// every test; and the optional files that cfgedit covers (<see cref="OptionalFiles"/>, <see cref="OptionalFormatFiles"/>), which a draft
/// lacks are absent. Each group's schema is the root document, served by a <see cref="MapSchemaSource"/> with the suite's remotes
/// and the embedded meta-schemas behind it. Each theory row is one group; a failure lists each failing test with its file, group and
/// test descriptions. There is no skip list.
/// </summary>
public sealed class JsonSchemaSuiteTests
{
    private const string RootUri = "http://cfgedit.invalid/schema.json";

    private static readonly string SuiteRoot = Path.Combine(AppContext.BaseDirectory, "Fixtures", "json-schema-test-suite");
    private static readonly IConfigFormat StrictJson = Formats.FromName("json")!;
    private static readonly Lazy<MapSchemaSource> Remotes = new(() =>
        MapSchemaSource.FromDirectory(Path.Combine(SuiteRoot, "remotes"), new Uri("http://localhost:1234/")));
    private static readonly ConcurrentDictionary<string, Instance> ParsedFiles = new(StringComparer.Ordinal);

    /// <summary>Every group of every required draft-04 file: the file name, the group's index, and the group's description.</summary>
    public static IEnumerable<object[]> Draft4Groups() => GroupsOf("draft4");

    /// <summary>Every group of every required draft-06 file.</summary>
    public static IEnumerable<object[]> Draft6Groups() => GroupsOf("draft6");

    /// <summary>Every group of every required draft-07 file.</summary>
    public static IEnumerable<object[]> Draft7Groups() => GroupsOf("draft7");

    /// <summary>Every group of every required 2019-09 file.</summary>
    public static IEnumerable<object[]> Draft201909Groups() => GroupsOf("draft2019-09");

    /// <summary>Every group of every required 2020-12 file.</summary>
    public static IEnumerable<object[]> Draft202012Groups() => GroupsOf("draft2020-12");

    [Theory]
    [MemberData(nameof(Draft4Groups))]
    public void Draft4(string file, int groupIndex, string groupDescription) =>
        RunGroup(SchemaDialect.Draft4, "draft4", file, groupIndex, groupDescription);

    [Theory]
    [MemberData(nameof(Draft6Groups))]
    public void Draft6(string file, int groupIndex, string groupDescription) =>
        RunGroup(SchemaDialect.Draft6, "draft6", file, groupIndex, groupDescription);

    [Theory]
    [MemberData(nameof(Draft7Groups))]
    public void Draft7(string file, int groupIndex, string groupDescription) =>
        RunGroup(SchemaDialect.Draft7, "draft7", file, groupIndex, groupDescription);

    [Theory]
    [MemberData(nameof(Draft201909Groups))]
    public void Draft201909(string file, int groupIndex, string groupDescription) =>
        RunGroup(SchemaDialect.Draft201909, "draft2019-09", file, groupIndex, groupDescription);

    [Theory]
    [MemberData(nameof(Draft202012Groups))]
    public void Draft202012(string file, int groupIndex, string groupDescription) =>
        RunGroup(SchemaDialect.Draft202012, "draft2020-12", file, groupIndex, groupDescription);

    /// <summary>
    /// The optional files cfgedit runs, per draft: the files of <see cref="OptionalFiles"/> and of <see cref="OptionalFormatFiles"/> that the draft
    /// has. A format file is checked by <see cref="RunGroup"/> with <c>formatDiagnostics</c>: a test passes when the instance has a format
    /// diagnostic (a warning or an error) exactly when the test is invalid.
    /// </summary>
    private static readonly string[] OptionalFiles =
    [
        "bignum.json", "float-overflow.json", "ecmascript-regex.json", "non-bmp-regex.json", "zeroTerminatedFloats.json", "format-assertion.json",
    ];

    private static readonly string[] OptionalFormatFiles =
    [
        "date-time.json", "date.json", "time.json", "duration.json", "email.json", "hostname.json", "ipv4.json", "ipv6.json", "uri.json",
        "uri-reference.json", "uuid.json", "regex.json",
    ];

    /// <summary>Every group of every optional file that draft-04 has.</summary>
    public static IEnumerable<object[]> Draft4OptionalGroups() => OptionalGroupsOf("draft4");

    /// <summary>Every group of every optional file that draft-06 has.</summary>
    public static IEnumerable<object[]> Draft6OptionalGroups() => OptionalGroupsOf("draft6");

    /// <summary>Every group of every optional file that draft-07 has.</summary>
    public static IEnumerable<object[]> Draft7OptionalGroups() => OptionalGroupsOf("draft7");

    /// <summary>Every group of every optional file that 2019-09 has.</summary>
    public static IEnumerable<object[]> Draft201909OptionalGroups() => OptionalGroupsOf("draft2019-09");

    /// <summary>Every group of every optional file that 2020-12 has.</summary>
    public static IEnumerable<object[]> Draft202012OptionalGroups() => OptionalGroupsOf("draft2020-12");

    [Theory]
    [MemberData(nameof(Draft4OptionalGroups))]
    public void Draft4_optional(string file, int groupIndex, string groupDescription) =>
        RunOptionalGroup(SchemaDialect.Draft4, "draft4", file, groupIndex, groupDescription);

    [Theory]
    [MemberData(nameof(Draft6OptionalGroups))]
    public void Draft6_optional(string file, int groupIndex, string groupDescription) =>
        RunOptionalGroup(SchemaDialect.Draft6, "draft6", file, groupIndex, groupDescription);

    [Theory]
    [MemberData(nameof(Draft7OptionalGroups))]
    public void Draft7_optional(string file, int groupIndex, string groupDescription) =>
        RunOptionalGroup(SchemaDialect.Draft7, "draft7", file, groupIndex, groupDescription);

    [Theory]
    [MemberData(nameof(Draft201909OptionalGroups))]
    public void Draft201909_optional(string file, int groupIndex, string groupDescription) =>
        RunOptionalGroup(SchemaDialect.Draft201909, "draft2019-09", file, groupIndex, groupDescription);

    [Theory]
    [MemberData(nameof(Draft202012OptionalGroups))]
    public void Draft202012_optional(string file, int groupIndex, string groupDescription) =>
        RunOptionalGroup(SchemaDialect.Draft202012, "draft2020-12", file, groupIndex, groupDescription);

    private static void RunOptionalGroup(SchemaDialect dialect, string draft, string file, int groupIndex, string groupDescription) =>
        RunGroup(dialect, draft, file, groupIndex, groupDescription, formatDiagnostics: file.StartsWith("optional/format/", StringComparison.Ordinal));

    private static IEnumerable<object[]> OptionalGroupsOf(string draft)
    {
        var files =OptionalFiles.Select(name => "optional/" + name)
            .Concat(OptionalFormatFiles.Select(name => "optional/format/" + name));
        foreach (string relative in files)
        {
            if (!File.Exists(Path.Combine(SuiteRoot, "tests", draft, relative)))
            {
                continue;
            }

            Instance groups = LoadFile(draft, relative);
            for (int index = 0; index < groups.Items.Count; index++)
            {
                yield return [relative, index, TextOf(groups.Items[index], "description")];
            }
        }
    }

    private static void RunGroup(SchemaDialect dialect, string draft, string file, int groupIndex, string groupDescription, bool formatDiagnostics = false)
    {
        Instance group = LoadFile(draft, file).Items[groupIndex];
        string where = $"{draft}/{file} group {groupIndex} \"{groupDescription}\"";

        if (!group.TryGetMember("schema", out Instance? schema))
        {
            Assert.Fail($"{where}: the group has no schema");
            return;
        }

        JsonSchemaSet set;
        try
        {
            var documents = new Dictionary<string, string> { [RootUri] = InstanceWriter.ToJson(schema) };
            var resolver = new SchemaResolver([new MapSchemaSource(documents), Remotes.Value, new EmbeddedSchemaSource()]);
            set = JsonSchemaSet.Load(new Uri(RootUri), resolver, dialect);
        }
        catch (Exception ex)
        {
            Assert.Fail($"{where}: the schema did not load: {ex.GetType().Name}: {ex.Message}");
            return;
        }

        var failures = new List<string>();
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        IReadOnlyDictionary<string, string> exclusions = ExclusionsFor(file, groupDescription);
        int total = 0;
        if (group.TryGetMember("tests", out Instance? tests))
        {
            foreach (Instance test in tests.Items)
            {
                total++;
                string testDescription = TextOf(test, "description");
                bool expected = test.TryGetMember("valid", out Instance? valid) && valid.Boolean;
                if (!test.TryGetMember("data", out Instance? data))
                {
                    failures.Add($"test \"{testDescription}\": no data");
                    continue;
                }

                try
                {
                    EvaluationResult result = JsonSchemaEvaluator.Evaluate(set, data);

                    // A format diagnostic is a warning or an error with the keyword "format". It is expected exactly when the instance is invalid.
                    bool agrees;
                    string detail;
                    if (formatDiagnostics)
                    {
                        bool diagnosed = result.Errors.Any(error => error.Keyword == "format");
                        agrees = diagnosed != expected;
                        detail = $"expected a format diagnostic={Lower(!expected)}, got {Lower(diagnosed)}";
                    }
                    else
                    {
                        agrees = result.IsValid == expected;
                        detail = $"expected valid={Lower(expected)}, got valid={Lower(result.IsValid)}";
                    }

                    if (exclusions.TryGetValue(testDescription, out string? reason))
                    {
                        excluded.Add(testDescription);

                        // An excluded case must still disagree, so the list cannot go stale.
                        if (agrees)
                        {
                            failures.Add($"test \"{testDescription}\" is excluded ({reason}) but now agrees with the suite: remove it from the exclusion list");
                        }
                    }
                    else if (!agrees)
                    {
                        failures.Add($"test \"{testDescription}\": {detail}");
                    }
                }
                catch (Exception ex)
                {
                    failures.Add($"test \"{testDescription}\": {ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        foreach (string name in exclusions.Keys.Where(name => !excluded.Contains(name)))
        {
            failures.Add($"exclusion \"{name}\" matches no test in this group: fix the description or remove it");
        }

        Assert.True(failures.Count == 0,
            $"{where}: {failures.Count} of {total} tests failed:\n  " + string.Join("\n  ", failures));
    }

    private const string HostnameFile = "optional/format/hostname.json";
    private const string HostnameGroup = "validation of A-label (punycode) host names";

    // The hostname cases that need IDNA 2008 code-point categories or context rules, which cfgedit does not carry. Each is excluded by its
    // exact test description, with its reason. RunGroup fails when an excluded case starts agreeing with the suite, and when an excluded
    // description matches no test, so the list cannot go stale. Nothing else is excluded.
    private static readonly IReadOnlyDictionary<string, string> HostnameExclusions = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["contains illegal char U+302E Hangul single dot tone mark"] = "IDNA 2008 disallowed code point (U+302E is a combining mark)",
        ["Begins with a Spacing Combining Mark"] = "IDNA 2008 disallowed code point (a label may not begin with a combining mark)",
        ["Begins with a Nonspacing Mark"] = "IDNA 2008 disallowed code point (a label may not begin with a combining mark)",
        ["Begins with an Enclosing Mark"] = "IDNA 2008 disallowed code point (a label may not begin with a combining mark)",
        ["Exceptions that are DISALLOWED, right-to-left chars"] = "IDNA 2008 disallowed code point (right-to-left exception characters)",
        ["Exceptions that are DISALLOWED, left-to-right chars"] = "IDNA 2008 disallowed code point (left-to-right exception characters)",
        ["MIDDLE DOT with no preceding 'l'"] = "IDNA 2008 context rule (CONTEXTO: U+00B7 only between two 'l')",
        ["MIDDLE DOT with nothing preceding"] = "IDNA 2008 context rule (CONTEXTO: U+00B7 only between two 'l')",
        ["MIDDLE DOT with no following 'l'"] = "IDNA 2008 context rule (CONTEXTO: U+00B7 only between two 'l')",
        ["MIDDLE DOT with nothing following"] = "IDNA 2008 context rule (CONTEXTO: U+00B7 only between two 'l')",
        ["Greek KERAIA not followed by Greek"] = "IDNA 2008 context rule (CONTEXTO: U+0375 must be followed by Greek)",
        ["Greek KERAIA not followed by anything"] = "IDNA 2008 context rule (CONTEXTO: U+0375 must be followed by Greek)",
        ["Hebrew GERESH not preceded by Hebrew"] = "IDNA 2008 context rule (CONTEXTO: U+05F3 must be preceded by Hebrew)",
        ["Hebrew GERESH not preceded by anything"] = "IDNA 2008 context rule (CONTEXTO: U+05F3 must be preceded by Hebrew)",
        ["Hebrew GERSHAYIM not preceded by Hebrew"] = "IDNA 2008 context rule (CONTEXTO: U+05F4 must be preceded by Hebrew)",
        ["Hebrew GERSHAYIM not preceded by anything"] = "IDNA 2008 context rule (CONTEXTO: U+05F4 must be preceded by Hebrew)",
        ["KATAKANA MIDDLE DOT with no Hiragana, Katakana, or Han"] = "IDNA 2008 context rule (CONTEXTO: U+30FB needs Hiragana, Katakana or Han)",
        ["KATAKANA MIDDLE DOT with no other characters"] = "IDNA 2008 context rule (CONTEXTO: U+30FB needs Hiragana, Katakana or Han)",
        ["Arabic-Indic digits mixed with Extended Arabic-Indic digits"] = "IDNA 2008 context rule (CONTEXTO: the two digit sets may not mix)",
        ["ZERO WIDTH JOINER not preceded by Virama"] = "IDNA 2008 context rule (CONTEXTJ: U+200D must follow a virama)",
        ["ZERO WIDTH JOINER not preceded by anything"] = "IDNA 2008 context rule (CONTEXTJ: U+200D must follow a virama)",
    };

    // The exclusions of one group: the hostname list, for its one group, and none for every other group.
    private static IReadOnlyDictionary<string, string> ExclusionsFor(string file, string groupDescription) =>
        file == HostnameFile && groupDescription == HostnameGroup
            ? HostnameExclusions
            : new Dictionary<string, string>(StringComparer.Ordinal);

    private static IEnumerable<object[]> GroupsOf(string draft)
    {
        foreach (string path in Directory.GetFiles(Path.Combine(SuiteRoot, "tests", draft), "*.json").Order(StringComparer.Ordinal))
        {
            string file = Path.GetFileName(path);
            Instance groups = LoadFile(draft, file);
            for (int index = 0; index < groups.Items.Count; index++)
            {
                yield return [file, index, TextOf(groups.Items[index], "description")];
            }
        }
    }

    private static Instance LoadFile(string draft, string file)
    {
        string path = Path.Combine(SuiteRoot, "tests", draft, file);
        return ParsedFiles.GetOrAdd(path, _ =>
        {
            ConfigDocument document = ModelTestSupport.Parse(File.ReadAllText(path), StrictJson);
            return InstanceView.FromDocument(document)
                ?? throw new InvalidOperationException($"{path} is not a JSON document.");
        });
    }

    private static string TextOf(Instance value, string key) =>
        value.TryGetMember(key, out Instance? text) && text.Kind == InstanceKind.String ? text.String! : "";

    private static string Lower(bool value) => value ? "true" : "false";
}
