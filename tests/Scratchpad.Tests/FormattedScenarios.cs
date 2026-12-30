using System.Text.Json;
using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Scratchpad.Tests;
using Scratchpad.Tui;
using Shared.Tui.TestSupport;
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
        RunPass(scenario, false);
        RunPass(scenario, true);
    }

    private static void RunPass(Scenario scenario, bool roundTrip)
    {
        var trace = new ScenarioTrace(scenario.Id + (roundTrip ? "-roundtrip" : ""));
        string initial = File.ReadAllText(Fixture("Documents", scenario.Document));
        string? document = initial;
        int replayThrough = -1;
        bool probed = false;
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
                // Rebuild the original typing groups before an explicit history command.
                if (probed && step.Key is "CtrlZ" or "CtrlY")
                {
                    replayThrough = index;
                    probed = false;
                    document = initial;
                    index = 0;
                    yield break;
                }
                var before = Snapshot(rig);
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

                var after = Snapshot(rig);
                var actual = new Dictionary<string, object?>();
                foreach (JsonProperty property in step.Expect.EnumerateObject())
                {
                    actual[property.Name] = property.Name switch
                    {
                        "cursor" => after.Cursor,
                        "caretVisible" => after.CaretX.HasValue,
                        "caretX" => after.CaretX,
                        "caretY" => after.CaretY,
                        "offset" => after.Offset,
                        "anchor" => after.Anchor,
                        "text" => after.Text,
                        "items" => after.Items,
                        "cells" => after.Cells,
                        "fileLine" => rig.File().ReplaceLineEndings("\n").Split('\n').FirstOrDefault(line => line.StartsWith("alpha", StringComparison.Ordinal)),
                        _ => throw new InvalidOperationException($"Unknown expectation {property.Name}")
                    };
                }
                if (index >= replayThrough)
                    trace.Check($"{index + 1}: {step.Key ?? $"type '{step.Type}'"}", step.Expect, actual);
                if (roundTrip && index > replayThrough && step.Key is not ("CtrlZ" or "CtrlY" or "Reopen" or "Save" or "BackgroundSave")
                    && (before.Text, before.Items, before.Cells) != (after.Text, after.Items, after.Cells))
                {
                    rig.Press(Key.Z.WithCtrl);
                    trace.Check($"{index + 1}: undo", before, Snapshot(rig));
                    rig.Press(Key.Y.WithCtrl);
                    trace.Check($"{index + 1}: redo", after, Snapshot(rig));
                    probed = true;
                }
                index++;
            }
        }
    }

    private sealed record PadSnapshot(string Text, string Items, string Cells, string Cursor,
        int? Offset, int? Anchor, int? CaretX, int? CaretY);

    private static PadSnapshot Snapshot(PadRig rig) => new(
        ((TextBlock)rig.Pad.Blocks[0]).Content,
        string.Join("|", ((ListBlock)rig.Pad.Blocks[1]).Items.Select(item => new string('*', item.Level + 1) + item.Text)),
        string.Join("/", ((GridBlock)rig.Pad.Blocks[2]).Rows.Select(row => string.Join("|", row))),
        rig.Cursor.GetType().Name, (rig.Cursor as TextCursor)?.Offset, (rig.Cursor as TextCursor)?.Anchor,
        rig.Window.Canvas.Cursor.Position?.X, rig.Window.Canvas.Cursor.Position?.Y);

    private static Key ParseKey(string key) => key switch
    {
        "Enter" => Key.Enter, "ShiftEnter" => Key.Enter.WithShift, "Backspace" => Key.Backspace, "End" => Key.End, "Home" => Key.Home,
        "CtrlA" => Key.A.WithCtrl, "CtrlC" => Key.C.WithCtrl, "CtrlX" => Key.X.WithCtrl, "CtrlV" => Key.V.WithCtrl,
        "Left" => Key.CursorLeft, "Right" => Key.CursorRight, "Down" => Key.CursorDown, "Tab" => Key.Tab, "Esc" => Key.Esc,
        "CtrlShiftLeft" => Key.CursorLeft.WithCtrl.WithShift,
        "ShiftDown" => Key.CursorDown.WithShift, "ShiftRight" => Key.CursorRight.WithShift,
        "CtrlB" => Key.B.WithCtrl, "CtrlI" => Key.I.WithCtrl, "CtrlZ" => Key.Z.WithCtrl, "CtrlY" => Key.Y.WithCtrl,
        _ => throw new InvalidOperationException($"Unknown key {key}")
    };

    private sealed record Scenario(string Id, string Document, Step[] Steps);
    private sealed record Step(string? Key, string? Type, JsonElement Expect);
}
