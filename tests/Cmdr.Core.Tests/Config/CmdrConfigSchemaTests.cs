using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cmdr.Core.Config;
using Cmdr.Core.Session;
using SessionType = Cmdr.Core.Session.Session;
using Shared.Core;
using Shared.Processes;

namespace Cmdr.Core.Tests.Config;

/// <summary>
/// cmdr's configuration schema (<c>schemas/cmdr-config.schema.json</c>, copied to the test output). Three oracles keep it in step with
/// the model: the source-generated JSON metadata of each config type (drift), the loader and single-file validation (agreement), and
/// the README examples. The schema is compiled and evaluated by cfgedit's own engine, which is the one that reads it in the editor.
/// </summary>
public class CmdrConfigSchemaTests
{
    private static readonly JsonObject SchemaRoot =
        (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "cmdr-config.schema.json")))!;

    // The generated JSON context of the model. It is internal to Cmdr.Core, so it is reached by name; its metadata is the oracle.
    private static readonly JsonSerializerContext Context = (JsonSerializerContext)typeof(CmdrConfig).Assembly
        .GetType("Cmdr.Core.Config.ConfigJsonContext", throwOnError: true)!
        .GetProperty("Default", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!
        .GetValue(null)!;

    // ---- Drift: schema against the source-generated metadata ----------------------------------------------------------------------

    [Fact]
    public void CmdrConfig_matches_the_root_of_the_schema()
    {
        AssertObjectMatches(typeof(CmdrConfig), SchemaRoot);
    }

    [Fact]
    public void GroupSpec_matches_the_group_definition()
    {
        AssertObjectMatches(typeof(GroupSpec), Definition("group"));
    }

    [Fact]
    public void CommandSpec_matches_the_command_definition()
    {
        AssertObjectMatches(typeof(CommandSpec), Definition("command"));
    }

    [Fact]
    public void EnvScriptSpec_matches_the_envScript_definition()
    {
        AssertObjectMatches(typeof(EnvScriptSpec), Definition("envScript"));
    }

    [Fact]
    public void InputChoicesSpec_matches_the_inputChoices_definition()
    {
        AssertObjectMatches(typeof(InputChoicesSpec), Definition("inputChoices"));
    }

    [Fact]
    public void LogSpec_matches_the_log_definition()
    {
        AssertObjectMatches(typeof(LogSpec), Definition("log"));
    }

    [Fact]
    public void StopSpec_matches_the_stop_definition()
    {
        AssertObjectMatches(typeof(StopSpec), Definition("stop"));
    }

    [Fact]
    public void ReadySpec_matches_the_ready_definition()
    {
        AssertObjectMatches(typeof(ReadySpec), Definition("ready"));
    }

    [Fact]
    public void The_five_enums_are_all_reached_by_the_drift_check()
    {
        var enums = new HashSet<Type>();
        foreach (Type type in new[] { typeof(CmdrConfig), typeof(GroupSpec), typeof(CommandSpec), typeof(EnvScriptSpec), typeof(StopSpec) })
        {
            foreach (JsonPropertyInfo property in TypeInfo(type).Properties)
            {
                Type underlying = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
                if (underlying.IsEnum)
                {
                    enums.Add(underlying);
                }
            }
        }

        Assert.Equal(
            new HashSet<Type> { typeof(GroupMode), typeof(StopMethod), typeof(StdinMode), typeof(LeftoverMode), typeof(EnvScriptRerun) },
            enums);
    }

    [Fact]
    public void Every_object_of_the_schema_forbids_unknown_members()
    {
        foreach ((string path, JsonObject node) in ObjectsWithProperties(SchemaRoot, "#"))
        {
            Assert.True(node["additionalProperties"] is JsonValue { } flag && flag.GetValue<bool>() == false, $"{path} allows unknown members");
        }
    }

    [Fact]
    public void Every_property_of_the_schema_has_a_description()
    {
        foreach ((string path, JsonObject node) in ObjectsWithProperties(SchemaRoot, "#"))
        {
            foreach (KeyValuePair<string, JsonNode?> property in node["properties"]!.AsObject())
            {
                Assert.True(property.Value?["description"] is JsonValue, $"{path}/properties/{property.Key} has no description");
            }
        }
    }

    [Fact]
    public void Items_are_a_oneOf_of_a_titled_command_and_a_titled_group()
    {
        JsonArray branches = Definition("item")["oneOf"]!.AsArray();

        Assert.Equal(2, branches.Count);
        JsonObject command = branches[0]!.AsObject();
        JsonObject group = branches[1]!.AsObject();
        Assert.Equal("Command", command["title"]!.GetValue<string>());
        Assert.Equal("Group", group["title"]!.GetValue<string>());
        Assert.Equal(new[] { "program" }, Required(command));
        Assert.Equal(new[] { "items" }, Required(group));
        Assert.Equal(new[] { "program" }, Required(group["not"]!.AsObject()));
        Assert.Equal("#/definitions/command", Ref(command["allOf"]![0]!.AsObject()));
        Assert.Equal("#/definitions/group", Ref(group["allOf"]![0]!.AsObject()));
    }

    [Fact]
    public void The_schema_declares_its_id_and_draft_07()
    {
        Assert.Equal("http://json-schema.org/draft-07/schema#", SchemaRoot["$schema"]!.GetValue<string>());
        Assert.Equal(CmdrConfig.SchemaUri, SchemaRoot["$id"]!.GetValue<string>());
    }

    // ---- Agreement: the loader and single-file validation, against the schema ----------------------------------------------------
    //
    // The oracle is ConfigStore.Load (parse and Normalize) followed by CmdrConfig.Validate on that one file. A file is accepted when it
    // loads and every Validate message is about a rule a schema cannot state (see OutsideSchema). The schema is judged by cfgedit's
    // evaluator. Each row's bool is the verdict both must give.
    //
    // Validate rules the schema states: non-blank names, base and busy; a non-blank program, envScript program and ready pattern (a
    // ready pattern is required); bufferLines and timeoutSeconds at least 1; a stop input that is not empty when the method is input;
    // stdin console with the input method; no NUL character in env names and values, args, cwd, program, stop input and log path;
    // env names of baseEnv and secret (non-empty, no '='); baseEnv needs base; an envScript argument that is not null.
    // Normalise rules the schema states: a null name, program or pattern is refused (it becomes blank); a null list, env, stop,
    // log, args or ready is accepted (it becomes the default).
    //
    // Validate rules the schema cannot state, which OutsideSchema ignores: duplicate sibling names (items, env and secret names) and
    // duplicate top-level group names; group depth over 16 (also refused by Normalize, pinned below); ${cwd} and inputs in a cwd
    // ("is not allowed in cwd"); the syntax of every placeholder ("malformed", "unterminated", "unknown placeholder"); a regex that
    // .NET does not compile (ready.pattern, ready.busy). Outside Validate and outside the schema: log path conflicts (ValidateChain),
    // the base-file chain and its cycles (LoadChain), logsDir path validity (Session), and the int range.
    public static TheoryData<string, bool> Corpus() => new()
    {
        // Documents and top-level members.
        { "{}", true },
        { "[]", false },
        { "null", false },
        { """{ "$schema": "https://example.test/cmdr.schema.json", "groups": [] }""", true },
        { """{ "$schema": null }""", true },
        { """{ "$schema": 1 }""", false },
        { """{ "bufferLines": 5, "logsDir": "logs" }""", true },
        { """{ "bufferLines": 1.5 }""", false },
        { """{ "bufferLines": null }""", false },
        { """{ "bufferLines": "5" }""", false },
        { """{ "bufferLines": 0 }""", false },
        { """{ "bufferLines": -3 }""", false },
        { """{ "groups": null }""", true },
        { """{ "groups": [null] }""", false },
        { """{ "groups": [], "base": null, "logsDir": null, "env": null, "secret": null, "baseEnv": null }""", true },
        { """{ "base": "b.json", "baseEnv": ["X"], "secret": ["X"], "env": { "A": "1", "B": null } }""", true },
        { """{ "base": "b.json", "baseEnv": [] }""", true },
        { """{ "base": "" }""", false },
        { """{ "base": "  " }""", false },
        { """{ "baseEnv": ["X"] }""", false },
        { """{ "base": null, "baseEnv": ["X"] }""", false },
        { """{ "env": { "A": 1 } }""", false },
        { """{ "env": { "A\u0000": "1" } }""", false },
        { """{ "env": { "A": "x\u0000" } }""", false },
        { """{ "baseEnv": [1] }""", false },
        { """{ "baseEnv": ["A=B"] }""", false },
        { """{ "baseEnv": [""] }""", false },
        { """{ "baseEnv": [null] }""", false },
        { """{ "secret": "X" }""", false },
        { """{ "secret": ["A B"] }""", true },
        { """{ "secret": [""] }""", false },
        { """{ "envScript": { "program": "pwsh", "args": ["-File", "${configDir}/s.ps1"], "rerun": "eachStart", "timeoutSeconds": 5 } }""", true },
        { """{ "envScript": { "args": [] } }""", false },
        { """{ "envScript": { "program": "" } }""", false },
        { """{ "envScript": { "program": null } }""", false },
        { """{ "envScript": { "program": "p\u0000" } }""", false },
        { """{ "envScript": { "program": "p", "args": null } }""", true },
        { """{ "envScript": { "program": "p", "args": [null] } }""", false },
        { """{ "envScript": { "program": "p", "cwd": "a\u0000" } }""", false },
        { """{ "envScript": { "program": "p", "rerun": "always" } }""", false },
        { """{ "envScript": { "program": "p", "timeoutSeconds": 1.5 } }""", false },
        { """{ "envScript": { "program": "p", "timeoutSeconds": 0 } }""", false },
        { """{ "envScript": { "program": "p", "timeoutSeconds": 30 } }""", true },

        // Groups and items.
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p" } ] } ] }""", true },
        { """{ "groups": [ { "name": null, "items": null } ] }""", false },
        { """{ "groups": [ { "items": [] } ] }""", false },
        { """{ "groups": [ { "name": "", "items": [] } ] }""", false },
        { """{ "groups": [ { "name": "  ", "items": [] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "n", "items": [ { "name": "c", "program": "p" } ] } ] } ] }""", true },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c" } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "items": [] } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ null ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ "c" ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "program": "p" } ] }""", false },
        { """{ "groups": [ { "name": "g", "commands": [] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": 5 } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": null } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "" } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "  " } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p\u0000" } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "mode": "sequential", "items": [] } ] }""", true },
        { """{ "groups": [ { "name": "g", "mode": "sideways", "items": [] } ] }""", false },
        { """{ "groups": [ { "name": "g", "mode": "Sequential", "items": [] } ] }""", false },
        { """{ "groups": [ { "name": "g", "mode": 1, "items": [] } ] }""", false },
        { """{ "groups": [ { "name": "g", "mode": null, "items": [] } ] }""", false },
        { """{ "groups": [ { "name": "g", "expanded": null, "items": [] } ] }""", true },
        { """{ "groups": [ { "name": "g", "expanded": false, "items": [] } ] }""", true },
        { """{ "groups": [ { "name": "g", "cwd": "x\u0000", "items": [] } ] }""", false },
        { """{ "groups": [ { "name": "g", "env": { "A": "1", "B": null }, "items": [] } ] }""", true },

        // Commands and their settings.
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "args": ["a", null] } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "args": ["a\u0000"] } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "args": "x" } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "args": null, "env": null, "stop": null, "log": null, "ready": null } ] } ] }""", true },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "env": { "A": null, "B": "${env:A}" } } ] } ] }""", true },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "cwd": "a\u0000" } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "stop": { "method": "input", "input": "q\\n" } } ] } ] }""", true },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "stop": { "method": "kill" } } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "stop": { "method": null } } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "stop": { "method": "input" } } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "stop": { "method": "input", "input": "" } } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "stop": { "method": "input", "input": null } } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "stop": { "method": "ctrlC", "input": "" } } ] } ] }""", true },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "stop": { "method": "ctrlC", "input": "a\u0000" } } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "log": { "enabled": true, "path": "x.log" } } ] } ] }""", true },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "log": { "enabled": null } } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "log": { "enabled": true, "path": "a\u0000" } } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "ready": { "pattern": "up", "busy": "build" } } ] } ] }""", true },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "ready": { "pattern": "up", "busy": null } } ] } ] }""", true },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "ready": {} } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "ready": { "pattern": null } } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "ready": { "pattern": 5 } } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "ready": { "pattern": "  " } } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "ready": { "pattern": "up", "busy": "" } } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "ready": { "pattern": "(" } } ] } ] }""", true },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "leftovers": "detach" } ] } ] }""", true },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "leftovers": "wait" } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "leftovers": null } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "stdin": "console" } ] } ] }""", true },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "stdin": "console", "stop": { "method": "input", "input": "q" } } ] } ] }""", false },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "stdin": "tty" } ] } ] }""", false },

        // Validate rules a schema cannot state: ignored by the oracle, so the sample is judged on its other rules only.
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p" }, { "name": "c", "program": "q" } ] } ] }""", true },
        { """{ "groups": [ { "name": "g", "items": [] }, { "name": "g", "items": [] } ] }""", true },
        { """{ "groups": [ { "name": "g", "cwd": "${cwd}", "items": [] } ] }""", true },
        { """{ "groups": [ { "name": "g", "cwd": "${input:x}", "items": [] } ] }""", true },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "args": ["${env:}"] } ] } ] }""", true },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "env": { "A": "${PATH}" } } ] } ] }""", true },
        { """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "env": { "A": "${env:}" } } ] } ] }""", true },
    };

    [Theory]
    [MemberData(nameof(Corpus))]
    public void The_loader_and_the_schema_agree_on_each_sample(string sample, bool valid)
    {
        Assert.Equal(valid, LoaderAccepts(sample));
        Assert.Equal(valid, SchemaAccepts(sample).IsValid);
    }

    [Fact]
    public void An_unknown_member_is_a_schema_error_and_a_loader_no_op()
    {
        const string sample = """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "typo": true } ] } ] }""";

        Assert.True(LoaderAccepts(sample));
        EvaluationResult result = SchemaAccepts(sample);
        Assert.False(result.IsValid);
        // The item is a oneOf, so the error is reported at the item and the unknown member is in the best branch's errors.
        Assert.Contains("additionalProperties", KeywordsIncludingBranches(result.Errors));
    }

    // Known difference, not a corpus row: JSON Schema's "integer" takes 1.0 as an integer (it is the same number as 1), and the loader
    // refuses it. A schema cannot tell them apart, so the difference stays and is pinned here. Likewise the loader refuses an integer
    // outside the int range, which the schema cannot state.
    [Fact]
    public void A_whole_number_written_with_a_fraction_is_refused_by_the_loader_and_accepted_by_the_schema()
    {
        const string sample = """{ "bufferLines": 1.0 }""";

        Assert.False(LoaderAccepts(sample));
        Assert.True(SchemaAccepts(sample).IsValid);
    }

    // Known difference, not a corpus row: the nesting limit (CmdrConfig.MaxGroupDepth) is checked when the file is loaded, and the schema
    // cannot count recursive levels. Validate-side it is the same rule; here the schema accepts what the loader refuses.
    [Fact]
    public void Group_nesting_past_the_limit_is_refused_by_the_loader_and_not_by_the_schema()
    {
        string Nested(int levels)
        {
            var text = new StringBuilder("{ \"groups\": [");
            for (int i = 0; i < levels; i++)
            {
                text.Append("{ \"name\": \"g\", \"items\": [");
            }

            text.Append("{ \"name\": \"c\", \"program\": \"p\" }");
            for (int i = 0; i < levels; i++)
            {
                text.Append("] }");
            }

            return text.Append("] }").ToString();
        }

        Assert.True(LoaderAccepts(Nested(CmdrConfig.MaxGroupDepth)));
        Assert.False(LoaderAccepts(Nested(CmdrConfig.MaxGroupDepth + 1)));
        Assert.True(SchemaAccepts(Nested(CmdrConfig.MaxGroupDepth + 1)).IsValid);
    }

    // A non-string $schema is refused by the loader like any other type error: a ConfigException that names the file and the position.
    [Fact]
    public void A_non_string_schema_reference_is_a_configuration_error_with_the_file_and_position()
    {
        using var dir = new TempDir();
        string path = dir.File("cmdr.json");
        File.WriteAllText(path, "{\n  \"$schema\": 1\n}");

        ConfigException error = Assert.Throws<ConfigException>(() => ConfigStore.Load(path));

        Assert.Contains(path, error.Message, StringComparison.Ordinal);
        Assert.Contains("line 2", error.Message, StringComparison.Ordinal);
        Assert.Contains("position", error.Message, StringComparison.Ordinal);
    }

    // The messages of Validate that a schema cannot state (see the corpus comment). Anything else Validate says makes the file invalid.
    private static bool OutsideSchema(string message) =>
        message.Contains("duplicate name", StringComparison.OrdinalIgnoreCase)
        || message.Contains("Duplicate group name", StringComparison.Ordinal)
        || message.Contains("can be nested at most", StringComparison.Ordinal)
        || message.Contains("is not allowed in cwd", StringComparison.Ordinal)
        || message.Contains("malformed placeholder", StringComparison.Ordinal)
        || message.Contains("unterminated placeholder", StringComparison.Ordinal)
        || message.Contains("unknown placeholder", StringComparison.Ordinal)
        || message.Contains("is not a valid regular expression", StringComparison.Ordinal);

    private static IEnumerable<string> KeywordsIncludingBranches(IEnumerable<SchemaError> errors)
    {
        foreach (SchemaError error in errors)
        {
            yield return error.Keyword;
            foreach (IReadOnlyList<SchemaError> branch in error.Detail.Branches)
            {
                foreach (string keyword in KeywordsIncludingBranches(branch))
                {
                    yield return keyword;
                }
            }
        }
    }

    // ---- README examples: copied from README.md (Configuration and Running commands) ------------------------------------------------

    [Fact]
    public void The_README_configuration_example_is_valid_and_loads()
    {
        const string example = """
            {
              "bufferLines": 10000,
              "logsDir": "logs",
              "groups": [
                {
                  "name": "build",
                  "mode": "sequential",
                  "items": [
                    { "name": "restore", "program": "dotnet", "args": ["restore"] },
                    { "name": "build", "program": "dotnet", "args": ["build", "--no-restore"] }
                  ]
                },
                {
                  "name": "servers",
                  "description": "Dev servers.",
                  "items": [
                    {
                      "name": "web",
                      "description": "Frontend dev server.\nNeeds the api running first.",
                      "program": "pnpm",
                      "args": ["start"],
                      "cwd": "../web",
                      "env": { "FORCE_COLOR": "1", "SOME_VAR": null },
                      "ready": { "pattern": "listening on", "busy": "build started" }
                    },
                    {
                      "name": "tool",
                      "program": "/opt/tool/run",
                      "args": ["--db=${input:db-name}"],
                      "stop": { "method": "input", "input": "q\n" },
                      "log": { "enabled": true }
                    }
                  ]
                }
              ]
            }
            """;

        Assert.True(SchemaAccepts(example).IsValid);
        Assert.True(LoaderAccepts(example));
        Assert.Empty(LoadFrom(example).Validate());
    }

    [Fact]
    public void The_README_environment_script_example_is_valid_and_loads()
    {
        const string example = """
            {
              "envScript": {
                "program": "pwsh",
                "args": ["-NoProfile", "-NonInteractive", "-File", "${configDir}/scripts/env.ps1"],
                "rerun": "eachStart"
              }
            }
            """;

        Assert.True(SchemaAccepts(example).IsValid);
        Assert.True(LoaderAccepts(example));
        Assert.Empty(LoadFrom(example).Validate());
    }

    [Fact]
    public void The_README_readiness_example_is_valid_and_loads()
    {
        const string example = """
            {
              "groups": [
                {
                  "name": "g",
                  "items": [
                    {
                      "name": "c",
                      "program": "dotnet",
                      "args": ["watch"],
                      "ready": { "pattern": "Application started|changes applied", "busy": "File updated" }
                    }
                  ]
                }
              ]
            }
            """;

        Assert.True(SchemaAccepts(example).IsValid);
        Assert.True(LoaderAccepts(example));
        Assert.Empty(LoadFrom(example).Validate());
    }

    // ---- $schema: kept on save, written into new configurations --------------------------------------------------------------------

    [Fact]
    public void Save_keeps_a_schema_reference_first_and_unchanged()
    {
        using var dir = new TempDir();
        string source = dir.File("source.json");
        File.WriteAllText(source, """{ "groups": [], "$schema": "https://example.test/cmdr.schema.json", "bufferLines": 5 }""");

        ConfigStore.Save(ConfigStore.Load(source), dir.File("saved.json"));

        string saved = File.ReadAllText(dir.File("saved.json"));
        Assert.Equal("https://example.test/cmdr.schema.json", ConfigStore.Load(dir.File("saved.json")).Schema);
        Assert.Equal("$schema", FirstPropertyName(saved));
    }

    [Fact]
    public void Save_of_a_file_without_a_schema_reference_writes_none()
    {
        using var dir = new TempDir();
        string source = dir.File("source.json");
        File.WriteAllText(source, """{ "groups": [] }""");

        ConfigStore.Save(ConfigStore.Load(source), dir.File("saved.json"));

        Assert.Null(ConfigStore.Load(dir.File("saved.json")).Schema);
        Assert.DoesNotContain("$schema", File.ReadAllText(dir.File("saved.json")));
    }

    [Fact]
    public void A_missing_file_loads_with_the_schema_uri_and_saves_it_first()
    {
        using var dir = new TempDir();
        string path = dir.File("new.json");

        Assert.Equal(CmdrConfig.SchemaUri, ConfigStore.Load(path).Schema);
        ConfigStore.Save(ConfigStore.Load(path), path);

        Assert.Equal("$schema", FirstPropertyName(File.ReadAllText(path)));
        Assert.Equal(CmdrConfig.SchemaUri, ConfigStore.Load(path).Schema);
    }

    [Fact]
    public void A_session_creates_a_new_configuration_with_the_schema_and_keeps_an_existing_one_as_it_was()
    {
        using var dir = new TempDir();
        string created = dir.File("created.json");
        using (SessionType session = SessionType.Load(created, SessionMode.Edit))
        {
            session.Save();
        }

        string existing = dir.File("existing.json");
        File.WriteAllText(existing, """{ "groups": [] }""");
        using (SessionType session = SessionType.Load(existing, SessionMode.Edit))
        {
            session.Save();
        }

        Assert.Equal(CmdrConfig.SchemaUri, ConfigStore.Load(created).Schema);
        Assert.Equal("$schema", FirstPropertyName(File.ReadAllText(created)));
        Assert.Null(ConfigStore.Load(existing).Schema);
    }

    // ---- Helpers --------------------------------------------------------------------------------------------------------------------

    private static JsonTypeInfo TypeInfo(Type type) =>
        Context.GetTypeInfo(type) ?? throw new InvalidOperationException($"No generated metadata for {type.Name}.");

    private static JsonObject Definition(string name) =>
        SchemaRoot["definitions"]![name]!.AsObject();

    // The object a node stands for: a $ref is followed to its definition (only #/definitions/<name> occurs in the schema).
    private static JsonObject Resolve(JsonObject node) =>
        node["$ref"] is JsonValue { } reference
            ? Definition(reference.GetValue<string>()["#/definitions/".Length..])
            : node;

    private static string Ref(JsonObject node) => node["$ref"]!.GetValue<string>();

    private static string[] Required(JsonObject node) =>
        node["required"] is JsonArray required ? required.Select(r => r!.GetValue<string>()).ToArray() : Array.Empty<string>();

    private static IReadOnlyList<string> TypesOf(JsonObject node)
    {
        var types = new List<string>();
        if (node["type"] is JsonValue { } single)
        {
            types.Add(single.GetValue<string>());
        }
        else if (node["type"] is JsonArray many)
        {
            types.AddRange(many.Select(t => t!.GetValue<string>()));
        }

        return types;
    }

    // The JSON kind a C# property type is written as. Enums are strings; a class is an object; a null value is allowed by the schema
    // wherever the loader normalises one (see the corpus comment), so only the kind is compared here.
    private static string KindOf(Type type)
    {
        Type underlying = Nullable.GetUnderlyingType(type) ?? type;
        if (underlying == typeof(string) || underlying.IsEnum)
        {
            return "string";
        }

        if (underlying == typeof(int))
        {
            return "integer";
        }

        if (underlying == typeof(bool))
        {
            return "boolean";
        }

        if (underlying.IsGenericType && underlying.GetGenericTypeDefinition() == typeof(List<>))
        {
            return "array";
        }

        if (underlying.IsGenericType && underlying.GetGenericTypeDefinition() == typeof(Dictionary<,>))
        {
            return "object";
        }

        if (!underlying.IsValueType)
        {
            return "object";
        }

        throw new NotSupportedException($"No JSON schema kind for {type}.");
    }

    // The member names of an enum as the loader accepts them: the JsonStringEnumMemberName, or the C# name, in declaration order.
    private static string[] EnumNames(Type enumType) =>
        enumType.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => f.GetCustomAttribute<JsonStringEnumMemberNameAttribute>()?.Name ?? f.Name)
            .ToArray();

    // Every generated property of the type is in the schema object with a compatible kind, every schema property is a generated property,
    // and an enum's members are the schema's enum (with one description each).
    private static void AssertObjectMatches(Type type, JsonObject schemaObject)
    {
        JsonObject properties = schemaObject["properties"]!.AsObject();
        JsonTypeInfo info = TypeInfo(type);
        var modelNames = info.Properties.Select(p => p.Name).ToHashSet();

        foreach (string name in properties.Select(p => p.Key))
        {
            Assert.True(modelNames.Contains(name), $"{type.Name}: the schema has '{name}', which the model does not serialise.");
        }

        foreach (JsonPropertyInfo property in info.Properties)
        {
            Assert.True(properties.ContainsKey(property.Name), $"{type.Name}: the model serialises '{property.Name}', which the schema does not state.");

            JsonObject schemaProperty = Resolve(properties[property.Name]!.AsObject());
            string kind = KindOf(property.PropertyType);
            Assert.True(
                TypesOf(schemaProperty).Contains(kind),
                $"{type.Name}.{property.Name}: the model is {kind}, the schema says {string.Join("/", TypesOf(schemaProperty))}.");

            Type underlying = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (underlying.IsEnum)
            {
                string[] members = EnumNames(underlying);
                string[] schemaMembers = schemaProperty["enum"]!.AsArray().Select(m => m!.GetValue<string>()).ToArray();
                Assert.Equal(members, schemaMembers);
                Assert.Equal(members.Length, schemaProperty["enumDescriptions"]!.AsArray().Count);
            }
        }
    }

    // Every declared object with properties, with its path, depth first. The constraint subschemas (if, then, not) are not declared shapes
    // and are skipped: they name a few properties to test, not all of them.
    private static IEnumerable<(string Path, JsonObject Node)> ObjectsWithProperties(JsonNode? node, string path)
    {
        if (node is JsonObject obj)
        {
            if (obj["properties"] is JsonObject)
            {
                yield return (path, obj);
            }

            foreach (KeyValuePair<string, JsonNode?> child in obj)
            {
                if (child.Key is "if" or "then" or "not")
                {
                    continue;
                }

                foreach ((string childPath, JsonObject childNode) in ObjectsWithProperties(child.Value, $"{path}/{child.Key}"))
                {
                    yield return (childPath, childNode);
                }
            }
        }
        else if (node is JsonArray array)
        {
            for (int i = 0; i < array.Count; i++)
            {
                foreach ((string childPath, JsonObject childNode) in ObjectsWithProperties(array[i], $"{path}/{i}"))
                {
                    yield return (childPath, childNode);
                }
            }
        }
    }

    // True when the file loads (parse and Normalize) and Validate has no message outside the schema's reach.
    private static bool LoaderAccepts(string text)
    {
        using var dir = new TempDir();
        string path = dir.File("cmdr.json");
        File.WriteAllText(path, text);
        CmdrConfig config;
        try
        {
            config = ConfigStore.Load(path);
        }
        catch (ConfigException)
        {
            return false;
        }

        return config.Validate().All(OutsideSchema);
    }

    private static CmdrConfig LoadFrom(string text)
    {
        using var dir = new TempDir();
        string path = dir.File("cmdr.json");
        File.WriteAllText(path, text);
        return ConfigStore.Load(path);
    }

    private static readonly JsonSchemaSet Schema =
        JsonSchemaSet.Load(new Uri(CmdrConfig.SchemaUri), new SchemaResolver([new EmbeddedSchemaSource()]));

    // cfgedit's evaluator on the text, as cfgedit reads a JSON (with comments) document.
    private static EvaluationResult SchemaAccepts(string text)
    {
        ConfigDocument document = ConfigDocument.Parse(SourceText.Create(text, Encoding.UTF8, false), Formats.FromName("jsonc")!);
        Instance root = InstanceView.FromDocument(document)!;
        return JsonSchemaEvaluator.Evaluate(Schema, root);
    }

    private static string FirstPropertyName(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.EnumerateObject().First().Name;
    }
}
