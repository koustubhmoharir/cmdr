using System.Text.Json;
using System.Text.Json.Serialization;
using FormattedEditing;
using Mdedit.Tui;
using Shared.Core;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.Drivers;

namespace Mdedit.Tests;

public sealed partial class MainWindowTests
{
    private sealed record Example(string Id, string Document, string[] Formats, State Start, Operation[] Steps,
        int[]? Widths = null, string[]? Endings = null, int[]? Gaps = null, int Row = 0);
    private sealed record Operation(State Expect, string? Key = null, string? Type = null,
        int[]? Click = null, int? Resize = null, string? Paste = null, State? Literal = null);
    private sealed record State(JsonElement Source, string View, JsonElement Bold = default, string Italic = "",
        string Active = "", string Mode = "formatted", bool Saved = false, string? Clipboard = null, string? Typing = null);

    private static string Corpus(string folder, string name) =>
        Path.Combine(AppContext.BaseDirectory, "FormattedEditing", folder, name);

    private static readonly JsonSerializerOptions ScenarioJson = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private static readonly Lazy<Dictionary<string, Example>> Examples = new(() =>
        Directory.GetFiles(Corpus("Scenarios", ""), "*.json").Order()
            .SelectMany(path => JsonSerializer.Deserialize<Example[]>(File.ReadAllText(path), ScenarioJson)!)
            .ToDictionary(s => s.Id));

    public static IEnumerable<object[]> EditingExamples()
    {
        foreach (var s in Examples.Value.Values)
        foreach (string format in s.Formats)
        foreach (int width in s.Widths ?? [80])
        foreach (string ending in s.Endings ?? ["LF"])
        foreach (int gap in s.Gaps ?? [0])
            yield return [s.Id, format, width, ending, gap];
    }

    [Theory]
    [MemberData(nameof(EditingExamples))]
    public void FormattedScenario(string id, string format, int width, string ending, int gap)
        => RunFormattedScenario(id, format, width, ending, gap, false);

    [Theory]
    [MemberData(nameof(EditingExamples))]
    public void FormattedScenarioRoundTrip(string id, string format, int width, string ending, int gap)
        => RunFormattedScenario(id, format, width, ending, gap, true);

    private void RunFormattedScenario(string id, string format, int width, string ending, int gap, bool roundTrip)
    {
        var scenario = Examples.Value[id];
        var trace = new ScenarioTrace($"{id}-{format}-{width}-{ending}-{gap}" + (roundTrip ? "-roundtrip" : ""));
        string newline = ending switch { "LF" => "\n", "CRLF" => "\r\n", _ => throw new InvalidDataException(ending) };
        string Variant(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.Undefined => "",
            JsonValueKind.String => value.GetString()!,
            _ => value.GetProperty(format).GetString()!
        };
        string Marked(State state) => Variant(state.Source).ReplaceLineEndings(newline);
        string name = scenario.Document + "." + format;
        string text = File.ReadAllText(Corpus("Documents", name)).ReplaceLineEndings(newline);
        string initial = Marked(scenario.Start);
        string region = initial.Replace("¦", "");
        int start = text.IndexOf(region, StringComparison.Ordinal);
        if (start < 0 || start != text.LastIndexOf(region, StringComparison.Ordinal) || !initial.Contains('¦'))
            throw new InvalidDataException($"{id} needs a unique marked source region in {name}");
        string prefix = text[..start], suffix = text[(start + region.Length)..];
        if (gap > 0) suffix = string.Concat(Enumerable.Repeat(newline, gap)) + suffix.TrimStart('\r', '\n');
        OpenedFile file = Opened(name, prefix + region + suffix);
        const int height = 18;
        int number = 0;
        State previous = scenario.Start;
        int originalWidth = width;
        int replayThrough = 0;
        bool replay = false;
        var clipboard = new FakeClipboard();
        do
        {
            RunSession();
            if (replay)
            {
                // Probing individual edits splits typing runs. Replay the natural
                // prefix before the script uses its own undo stack.
                replayThrough = number;
                number = 0;
                width = originalWidth;
                previous = scenario.Start;
                clipboard = new FakeClipboard();
                file = Opened(name, prefix + region + suffix);
                replay = false;
                continue;
            }
            if (number == scenario.Steps.Length) break;
            file = MdeditHost.Load(file.Path);
        } while (true);

        void RunSession()
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(width, height);
            app.Driver.Clipboard = clipboard;
            var host = new FakeEditorHost(app);
            using var window = new MainWindow(file, host, (_, _) => () => { }, display: NoLineNumbers(),
                language: format == "adoc" ? DocumentLanguage.Asciidoc : DocumentLanguage.Markdown);
            host.Window = window;
            window.ShowEditableView();
            window.ActivateSession();
            var view = window.View;
            TerminalHarness.RunWindow(app, window, width, height, () =>
            {
                if (number == 0)
                {
                    int at = start + initial.IndexOf('¦');
                    view.PlaceCaret(at, null);
                    view.SetInsertionOffset(at);
                    Check("start", scenario.Start);
                }
                else
                {
                    var reopen = scenario.Steps[number++];
                    Check($"{number}: Reopen", reopen.Expect);
                    previous = reopen.Expect;
                }
                bool probed = false;
                while (number < scenario.Steps.Length)
                {
                    var step = scenario.Steps[number];
                    if (probed && step.Key is "Ctrl+Z" or "Ctrl+Y")
                    {
                        replay = true;
                        break;
                    }
                    if (step.Key == "Reopen") break;
                    string label;
                    if (step.Paste is string pasted)
                    {
                        label = $"paste '{pasted}'";
                        clipboard.SetClipboardData(pasted);
                        app.Keyboard.RaiseKeyDownEvent(Key.V.WithCtrl);
                    }
                    else if (step.Click is [int col, int row])
                    {
                        label = $"click {col},{row}";
                        view.HandleMouse(new Mouse { Flags = MouseFlags.LeftButtonPressed, Position = new(col + 2, row) });
                    }
                    else if (step.Resize is int size)
                    {
                        label = $"resize {size}";
                        width = size;
                        app.Driver.SetScreenSize(width, height);
                        window.Width = width;
                    }
                    else
                    {
                        label = step.Key ?? $"type '{step.Type}'";
                        var key = step.Type is { Length: 1 } typed ? new Key(typed[0]) : ScenarioKey(step.Key!);
                        app.Keyboard.RaiseKeyDownEvent(new Key(key));
                    }
                    Check($"{++number}: {label}", step.Expect);
                    bool changed = Marked(previous).Replace("¦", "").Replace("«", "") !=
                                   Marked(step.Expect).Replace("¦", "").Replace("«", "");
                    if (roundTrip && number > replayThrough && changed && step.Key is not ("Ctrl+Z" or "Ctrl+Y" or "Ctrl+S")
                        && previous.Mode == "formatted" && step.Expect.Mode == "formatted")
                    {
                        probed = true;
                        void UndoRedo(Key key, string action, State expected)
                        {
                            app.Keyboard.RaiseKeyDownEvent(key);
                            Check($"{number}: {label} / {action}", expected with { Saved = false, Clipboard = null });
                        }
                        if (step.Literal is State literal)
                            UndoRedo(Key.Z.WithCtrl, "undo recognition", literal);
                        UndoRedo(Key.Z.WithCtrl, "undo edit", previous);
                        UndoRedo(Key.Y.WithCtrl, "redo edit", step.Literal ?? step.Expect);
                        if (step.Literal is not null)
                            UndoRedo(Key.Y.WithCtrl, "redo recognition", step.Expect);
                    }
                    previous = step.Expect;
                }
            });

            void Check(string label, State state)
            {
                var screen = TerminalHarness.Snapshot(app, window, width, height);
                string source = window.Editor.Buffer.Text;
                int caret = window.InEditMode ? window.Editor.CaretOffset : view.InsertionOffset;
                int? anchor = window.InEditMode ? window.Editor.SelectionAnchor : view.SelectionAnchor;
                string marked = source.Insert(caret, "¦");
                if (anchor is int other) marked = marked.Insert(other + (other > caret ? 1 : 0), "«");
                string expected = prefix + Marked(state) + suffix;
                var rows = (state.View == "@source" ? Marked(state).ReplaceLineEndings("\n") : state.View).Split('\n');
                int index = Array.FindIndex(rows, r => r.Contains('¦'));
                int column = DisplayWidth.Of(rows[index].AsSpan(0, rows[index].IndexOf('¦')));
                var lines = rows.Select(r => r.Replace("¦", "").TrimEnd().Normalize()).ToArray();
                var actualLines = Enumerable.Range(scenario.Row, lines.Length)
                    .Select(y => string.Concat(screen.Cells[y].Skip(2).Select(c => c.Grapheme)).TrimEnd().Normalize()).ToArray();
                string Styled(TextStyle style) => string.Concat(Enumerable.Range(scenario.Row, lines.Length)
                    .SelectMany(y => screen.Cells[y].Skip(2)).Where(c => (c.Attribute.Style & style) != 0)
                    .Select(c => c.Grapheme)).TrimEnd().Normalize();
                var point = window.InEditMode ? window.Editor.Cursor.Position ?? new System.Drawing.Point(-1, -1)
                    : view.CursorScreenPosition;
                var mode = window.InEditMode ? "source" : window.InReadMode ? "read" : view.HasFocus ? "formatted" : "other";
                trace.Check(label, new
                {
                    source = expected, view = lines, row = scenario.Row + index, column,
                    screenColumn = Math.Min(column, width - 3), state.Mode,
                    bold = Variant(state.Bold), state.Italic, state.Active,
                    state.Typing, state.Clipboard, disk = state.Saved ? expected.Replace("¦", "").Replace("«", "") : null
                }, new
                {
                    source = marked, view = actualLines, row = point.Y,
                    column = window.InEditMode ? point.X - 2 : view.CursorColumn - 2, screenColumn = point.X - 2, mode,
                    bold = Styled(TextStyle.Bold), italic = Styled(TextStyle.Italic), active = Styled(TextStyle.DoubleUnderline),
                    typing = state.Typing == null ? null : window.TypingIndicator,
                    clipboard = state.Clipboard == null ? null : clipboard.GetClipboardData(),
                    disk = state.Saved ? File.ReadAllText(file.Path) : null
                });
            }
        }
    }

    private static Key ScenarioKey(string key) => key switch
    {
        "Left" => Key.CursorLeft, "Right" => Key.CursorRight, "Up" => Key.CursorUp, "Down" => Key.CursorDown,
        "Shift+Left" => Key.CursorLeft.WithShift, "Shift+Right" => Key.CursorRight.WithShift,
        "Tab" => Key.Tab, "Shift+Tab" => Key.Tab.WithShift,
        "Ctrl+C" => Key.C.WithCtrl, "Ctrl+X" => Key.X.WithCtrl, "Ctrl+V" => Key.V.WithCtrl,
        "Shift+Down" => Key.CursorDown.WithShift, "Shift+Up" => Key.CursorUp.WithShift,
        "Shift+End" => Key.End.WithShift, "Shift+Home" => Key.Home.WithShift,
        "Home" => Key.Home, "End" => Key.End, "Enter" => Key.Enter, "Shift+Enter" => Key.Enter.WithShift,
        "Backspace" => Key.Backspace, "Delete" => Key.Delete, "Space" => Key.Space, "Ctrl+W" => Key.W.WithCtrl,
        "Ctrl+B" => Key.B.WithCtrl, "Ctrl+I" => Key.I.WithCtrl, "Ctrl+S" => Key.S.WithCtrl,
        "Ctrl+Z" => Key.Z.WithCtrl, "Ctrl+Y" => Key.Y.WithCtrl, "Alt+E" => Key.E.WithAlt,
        _ => throw new InvalidDataException(key)
    };
}
