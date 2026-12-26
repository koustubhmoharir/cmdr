using System.Text.Json;
using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Scratchpad.Tests;
using Scratchpad.Tui;
using Termex.Tests;
using Terminal.Gui.Input;

namespace FormattedEditing;

[Collection("Terminal GUI")]
public sealed class FormattedScenarios
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private static string Fixture(string folder, string name) => Path.Combine(AppContext.BaseDirectory, "FormattedEditing", folder, name);

    public static IEnumerable<object[]> Cases() => Directory.GetFiles(Fixture("Scenarios", ""), "scratchpad*.json")
        .OrderBy(path => path).Select(path => new object[] { Path.GetFileNameWithoutExtension(path) });

    [Theory]
    [MemberData(nameof(Cases))]
    public void Product_scenario(string id)
    {
        var scenario = JsonSerializer.Deserialize<Scenario>(File.ReadAllText(Fixture("Scenarios", id + ".json")), Json)!;
        var trace = new ScenarioTrace(scenario.Id);
        string? document = File.ReadAllText(Fixture("Documents", scenario.Document));
        int index = 0;
        bool reopened = false;
        while (document is not null)
        {
            string content = document;
            document = null;
            PadRig.Run(content, Steps, width: 80, height: 25);
        }

        IEnumerable<bool> Steps(PadRig rig)
        {
            rig.App.Driver!.Clipboard = new Terminal.Gui.Drivers.FakeClipboard();
            rig.Window.WriteRaw = _ => { };
            while (index < scenario.Steps.Length)
            {
                Step step = scenario.Steps[index];
                if (step.Key == "Reopen" && !reopened)
                {
                    document = rig.File();
                    reopened = true;
                    yield break;
                }
                if (step.Key == "Reopen") reopened = false;
                else if (step.Type is not null) rig.Type(step.Type);
                else if (step.Key == "BackgroundSave")
                {
                    foreach (bool tick in rig.Saved()) yield return tick;
                }
                else if (step.Key == "Teal") rig.Menu(PadWindow.ColorKey, Key.T, Key.E, Key.A, Key.L, Key.Enter);
                else if (step.Key == "Save")
                {
                    bool? saved = null;
                    rig.Session.Save(ok => saved = ok);
                    foreach (bool tick in UiScenario.Until(() => saved is not null, "Explicit save")) yield return tick;
                    Assert.True(saved);
                }
                else rig.Press(ParseKey(step.Key!));

                var actual = new Dictionary<string, object?>();
                foreach (JsonProperty property in step.Expect.EnumerateObject())
                {
                    actual[property.Name] = property.Name switch
                    {
                        "cursor" => rig.Cursor.GetType().Name,
                        "caretVisible" => rig.Window.Canvas.Cursor.Position is not null,
                        "caretX" => rig.Window.Canvas.Cursor.Position?.X,
                        "caretY" => rig.Window.Canvas.Cursor.Position?.Y,
                        "offset" => (rig.Cursor as TextCursor)?.Offset,
                        "anchor" => (rig.Cursor as TextCursor)?.Anchor,
                        "text" => ((TextBlock)rig.Pad.Blocks[0]).Content,
                        "items" => string.Join("|", ((ListBlock)rig.Pad.Blocks[1]).Items.Select(item => new string('*', item.Level + 1) + item.Text)),
                        "cells" => string.Join("/", ((GridBlock)rig.Pad.Blocks[2]).Rows.Select(row => string.Join("|", row))),
                        "fileLine" => rig.File().ReplaceLineEndings("\n").Split('\n').FirstOrDefault(line => line.StartsWith("alpha", StringComparison.Ordinal)),
                        _ => throw new InvalidOperationException($"Unknown expectation {property.Name}")
                    };
                }
                trace.Check($"{index + 1}: {step.Key ?? $"type '{step.Type}'"}", step.Expect, actual);
                index++;
            }
        }
    }

    private static Key ParseKey(string key) => key switch
    {
        "Enter" => Key.Enter, "ShiftEnter" => Key.Enter.WithShift, "End" => Key.End, "Home" => Key.Home,
        "CtrlA" => Key.A.WithCtrl, "CtrlC" => Key.C.WithCtrl, "CtrlX" => Key.X.WithCtrl, "CtrlV" => Key.V.WithCtrl,
        "Left" => Key.CursorLeft, "Right" => Key.CursorRight, "Down" => Key.CursorDown, "Tab" => Key.Tab, "Esc" => Key.Esc,
        "CtrlShiftLeft" => Key.CursorLeft.WithCtrl.WithShift,
        "ShiftDown" => Key.CursorDown.WithShift, "ShiftRight" => Key.CursorRight.WithShift,
        "CtrlB" => Key.B.WithCtrl, "CtrlI" => Key.I.WithCtrl, "CtrlZ" => Key.Z.WithCtrl,
        _ => throw new InvalidOperationException($"Unknown key {key}")
    };

    private sealed record Scenario(string Id, string Document, Step[] Steps);
    private sealed record Step(string? Key, string? Type, JsonElement Expect);
}
