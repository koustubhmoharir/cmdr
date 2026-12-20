using System.Text.Json;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Termex;
using Termex.Lsp;

namespace Termex.Tests;

public sealed class CodeNavigationTests
{
    [Fact]
    public void Code_jumps_reuse_dirty_tabs_and_preserve_history_including_same_file()
    {
        string folder = Path.Combine(Path.GetTempPath(), "termex-nav-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        string first = Path.Combine(folder, "first.cs");
        string second = Path.Combine(folder, "second.cs");
        File.WriteAllText(first, "first\na😀bc\nlast");
        File.WriteAllText(second, "other\nline");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            var errors = new List<string>();
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, null) { ReportError = errors.Add };
            UiScenario.Run(app, workspace, Steps);

            IEnumerable<bool> Steps()
            {
                Assert.True(workspace.Open(first));
                var original = Assert.IsType<TextEditorSession>(workspace.Active);
                var area = Assert.IsType<TextEditorView>(original.View).Area;
                yield return true;
                area.CaretOffset = area.Text.Length;
                app.Keyboard.RaiseKeyDownEvent(Key.X);
                Assert.True(original.IsDirty);
                area.CaretOffset = 0;
                workspace.GoToCode(first, 2, 3);
                yield return true;
                Assert.Same(original, workspace.Active);
                Assert.Equal("first\na😀".Length, area.CaretOffset);
                workspace.History(false);
                yield return true;
                Assert.Equal(0, area.CaretOffset);
                workspace.History(true);
                yield return true;
                Assert.Equal("first\na😀".Length, area.CaretOffset);
                workspace.GoToCode(second, 2, 2);
                yield return true;
                var other = Assert.IsType<TextEditorSession>(workspace.Active);
                Assert.Equal("other\nli".Length, Assert.IsType<TextEditorView>(other.View).Area.CaretOffset);
                workspace.GoToCode(first, 2, 3);
                yield return true;
                Assert.Same(original, workspace.Active);
                Assert.True(original.IsDirty);
                Assert.Equal("first\na😀".Length, area.CaretOffset);
                string missing = Path.Combine(folder, "missing.cs");
                workspace.GoToCode(missing, 1, 0);
                Assert.Single(errors);
                Assert.False(File.Exists(missing));
                Assert.Same(original, workspace.Active);
                workspace.History(false);
                yield return true;
                Assert.Same(other, workspace.Active);
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Parse_locations_deduplicates_links_and_uses_selection_range()
    {
        using var json = JsonDocument.Parse("""
        [{"targetUri":"file:///tmp/example.cs","targetRange":{"start":{"line":1,"character":0}},"targetSelectionRange":{"start":{"line":2,"character":4}}},
         {"uri":"file:///tmp/example.cs","range":{"start":{"line":2,"character":4}}}]
        """);
        var location = Assert.Single(CodeLocation.Parse(json.RootElement));
        Assert.Equal("/tmp/example.cs", location.Path);
        Assert.Equal(2, location.Start.Line);
        Assert.Equal(4, location.Start.Character);
    }

    [Fact]
    public void Parse_outline_keeps_qualified_names_for_filtering()
    {
        using var json = JsonDocument.Parse("""
        [{"name":"Outer","selectionRange":{"start":{"line":1,"character":0}},"children":[{"name":"Inner","selectionRange":{"start":{"line":3,"character":2}}}]}]
        """);
        var locations = CodeLocation.Parse(json.RootElement, "/tmp/example.cs");
        Assert.Equal(2, locations.Count);
        Assert.Equal("Outer", locations[0].Symbol);
        Assert.Equal("Outer › Inner", locations[1].Symbol);
        Assert.Equal(3, locations[1].Start.Line);
        Assert.Equal(2, locations[1].Start.Character);
    }

    [Fact]
    public void Outline_uses_enclosing_ranges_and_keeps_ancestors_of_filter_matches()
    {
        using var json = JsonDocument.Parse("""
        [{"name":"Service","kind":5,"range":{"start":{"line":1,"character":0},"end":{"line":20,"character":1}},
          "children":[{"name":"Validate","kind":6,"range":{"start":{"line":4,"character":0},"end":{"line":8,"character":1}},
                       "selectionRange":{"start":{"line":5,"character":7}}}]}]
        """);
        var items = CodeLocation.Parse(json.RootElement, "/tmp/file.cs");
        Assert.Equal(1, CodeOutlineDialog.Current(items, new(6, 0)));
        Assert.Equal(0, CodeOutlineDialog.Current(items, new(10, 0)));
        var rows = CodeOutlineDialog.Rows(items, "valid", 32);
        Assert.True(rows[0].IsContext);
        Assert.False(rows[1].IsContext);
        Assert.StartsWith("  Validate", rows[1].Label);
        Assert.EndsWith("  6", rows[1].Label);
        Assert.Equal(2, CodeOutlineDialog.Rows(items, "service", 32).Count);
        Assert.Empty(CodeOutlineDialog.Rows(items, "absent", 32));
    }

    [Fact]
    public void Flat_server_symbols_use_their_named_container_when_available()
    {
        using var json = JsonDocument.Parse("""
        [{"name":"Save","containerName":"Service","location":{"range":{"start":{"line":4,"character":7}}}},
         {"name":"Service","location":{"range":{"start":{"line":0,"character":2}}}}]
        """);
        var items = CodeLocation.Parse(json.RootElement, "/tmp/service.go");
        var rows = CodeOutlineDialog.Rows(items, "Save", 45);
        Assert.True(rows[0].IsContext);
        Assert.StartsWith("  Save", rows[1].Label);
    }
}
