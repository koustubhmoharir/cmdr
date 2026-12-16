using System.Text;
using Cfgedit.Core;
using Cfgedit.Tui;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cfgedit.Tests;

/// <summary>
/// The embedded editor of a tab, opened and left through <see cref="TabConfigEditor"/> with a fake host: the covered view is hidden and comes back,
/// the unsaved-changes question, the close from the window, and the failures of the load.
/// </summary>
public sealed class TabConfigEditorTests
{
    [Fact]
    public void Open_hides_the_covered_view_and_shows_the_editor_in_the_container()
    {
        TabFixture.Run(80, 24, fixture =>
        {
            fixture.Open(fixture.Write(TabFixture.Document));

            Assert.False(fixture.Covered.Visible);
            Assert.NotNull(fixture.Editor.Session);
            Assert.True(fixture.Editor.Session!.View.Visible);
            Assert.Contains(fixture.Editor.Session.View, fixture.Container.SubViews);
            Assert.Empty(fixture.Closed);
        });
    }

    [Fact]
    public void Open_raises_Changed_and_Leave_raises_it_again()
    {
        int changes = 0;
        TabFixture.Run(80, 24, fixture =>
        {
            fixture.Editor.Changed += () => changes++;
            fixture.Open(fixture.Write(TabFixture.Document));
            Assert.Equal(1, changes);

            fixture.Editor.Leave();
            Assert.Equal(2, changes);
        });
    }

    [Fact]
    public void Leave_on_a_clean_document_closes_the_editor_and_reports_no_save()
    {
        TabFixture.Run(80, 24, fixture =>
        {
            fixture.Open(fixture.Write(TabFixture.Document));

            fixture.Editor.Leave();

            Assert.Null(fixture.Editor.Session);
            Assert.Equal([false], fixture.Closed);
            Assert.True(fixture.Covered.Visible);
        });
    }

    [Fact]
    public void Leave_after_a_save_reports_that_a_save_succeeded()
    {
        TabFixture.Run(80, 24, fixture =>
        {
            string path = fixture.Write(TabFixture.Document);
            fixture.Open(path);
            TabFixture.EditFirstValue(fixture.Window);
            bool saved = false;
            fixture.Editor.Session!.Save(ok => saved = ok);
            Assert.True(saved);

            fixture.Editor.Leave();

            Assert.Equal([true], fixture.Closed);
            Assert.Contains("\"y\"", File.ReadAllText(path), StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Leave_with_unsaved_changes_and_Save_saves_the_file_and_closes()
    {
        TabFixture.Run(80, 24, fixture =>
        {
            string path = fixture.Write(TabFixture.Document);
            fixture.Open(path);
            TabFixture.EditFirstValue(fixture.Window);
            using var answer = new ConfirmAnswer(fixture.App, "Save");

            fixture.Editor.Leave();

            Assert.True(answer.Answered);
            Assert.Equal([true], fixture.Closed);
            Assert.Contains("\"y\"", File.ReadAllText(path), StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Leave_with_unsaved_changes_and_Discard_closes_and_leaves_the_file_as_it_was()
    {
        TabFixture.Run(80, 24, fixture =>
        {
            string path = fixture.Write(TabFixture.Document);
            fixture.Open(path);
            TabFixture.EditFirstValue(fixture.Window);
            using var answer = new ConfirmAnswer(fixture.App, "Discard");

            fixture.Editor.Leave();

            Assert.True(answer.Answered);
            Assert.Null(fixture.Editor.Session);
            Assert.Equal([false], fixture.Closed);
            Assert.Equal(TabFixture.Document, File.ReadAllText(path));
        });
    }

    [Fact]
    public void Leave_with_unsaved_changes_and_Cancel_keeps_the_editor_open()
    {
        TabFixture.Run(80, 24, fixture =>
        {
            fixture.Open(fixture.Write(TabFixture.Document));
            TabFixture.EditFirstValue(fixture.Window);
            using var answer = new ConfirmAnswer(fixture.App, "Cancel");

            fixture.Editor.Leave();

            Assert.True(answer.Answered);
            Assert.NotNull(fixture.Editor.Session);
            Assert.False(fixture.Covered.Visible);
            Assert.Empty(fixture.Closed);
        });
    }

    [Fact]
    public void A_file_that_cannot_be_read_throws_and_leaves_the_covered_view_as_it_was()
    {
        TabFixture.Run(80, 24, fixture =>
        {
            string missing = Path.Combine(Path.GetDirectoryName(fixture.Write(TabFixture.Document))!, "missing.json");

            Assert.Throws<CfgeditException>(() => fixture.Open(missing));

            Assert.True(fixture.Covered.Visible);
            Assert.Null(fixture.Editor.Session);
            Assert.Empty(fixture.Closed);
        });
    }

    [Fact]
    public void Close_from_the_embedded_window_closes_the_editor_and_not_the_tab()
    {
        TabFixture.Run(80, 24, fixture =>
        {
            string path = fixture.Write(TabFixture.Document);
            fixture.Open(path);
            File.Delete(path);
            using var answer = new ConfirmAnswer(fixture.App, "Close", "Deleted on disk");

            // Activation checks the disk: the deleted file is asked about, and Close stops the window.
            fixture.Editor.Session!.Deactivate();
            fixture.Editor.Session.Activate();

            Assert.True(answer.Answered);
            Assert.Null(fixture.Editor.Session);
            Assert.Equal([false], fixture.Closed);
            Assert.True(fixture.Covered.Visible);
            Assert.Empty(fixture.Host.Closed);
        });
    }

    [Fact]
    public void Dispose_disposes_the_editor_without_calling_closed()
    {
        TabFixture.Run(80, 24, fixture =>
        {
            fixture.Open(fixture.Write(TabFixture.Document));
            View shown = fixture.Editor.Session!.View;

            fixture.Editor.Dispose();

            Assert.Null(fixture.Editor.Session);
            Assert.Empty(fixture.Closed);
            Assert.DoesNotContain(shown, fixture.Container.SubViews);
        });
    }

    [Fact]
    public void A_second_open_in_the_same_tab_is_refused()
    {
        TabFixture.Run(80, 24, fixture =>
        {
            string path = fixture.Write(TabFixture.Document);
            fixture.Open(path);

            Assert.Throws<InvalidOperationException>(() => fixture.Open(path));
        });
    }

    [Fact]
    public void Options_without_a_back_place_or_a_file_label_are_refused_before_anything_is_shown()
    {
        TabFixture.Run(80, 24, fixture =>
        {
            string path = fixture.Write(TabFixture.Document);

            Assert.Throws<ArgumentException>(() => fixture.Editor.Open(
                path, new TabConfigEditorOptions("app", fixture.Schema, [], " ", "config.json"), fixture.Covered, _ => { }));
            Assert.Throws<ArgumentException>(() => fixture.Editor.Open(
                path, new TabConfigEditorOptions("app", fixture.Schema, [], "commands", ""), fixture.Covered, _ => { }));
            Assert.True(fixture.Covered.Visible);
            Assert.Null(fixture.Editor.Session);
        });
    }

    [Fact]
    public void Leave_with_unsaved_changes_asks_in_the_tab_and_Discard_goes_back_to_the_covered_view()
    {
        TabFixture.RunScoped(fixture => Steps(fixture));

        static IEnumerable<bool> Steps(TabFixture fixture)
        {
            string path = fixture.Write(TabFixture.Document);
            fixture.Open(path);
            TabFixture.EditFirstValue(fixture.Window);
            fixture.Editor.Leave();

            // The question is hosted in the tab: the window is still the editor, and the host's view is still covered.
            DialogScope scope = DialogScope.Of(fixture.Container)!;
            Dialog question = Assert.IsAssignableFrom<Dialog>(scope.TopDialog);
            Assert.Equal("Config", question.Title);
            Assert.Same(fixture.Root, fixture.App.TopRunnableView);
            Assert.NotNull(fixture.Editor.Session);
            Press(question, "Discard");

            foreach (bool tick in ScopedDialogTests.Until(() => !scope.HasOpenDialog, "the question closed")) yield return tick;
            Assert.Null(fixture.Editor.Session);
            Assert.True(fixture.Covered.Visible);
            Assert.Equal([false], fixture.Closed);
            Assert.Equal(TabFixture.Document, File.ReadAllText(path));
        }
    }

    [Fact]
    public void Leave_with_unsaved_changes_asks_in_the_tab_and_Cancel_keeps_the_editor_open()
    {
        TabFixture.RunScoped(fixture => Steps(fixture));

        static IEnumerable<bool> Steps(TabFixture fixture)
        {
            fixture.Open(fixture.Write(TabFixture.Document));
            TabFixture.EditFirstValue(fixture.Window);
            fixture.Editor.Leave();

            DialogScope scope = DialogScope.Of(fixture.Container)!;
            Dialog question = Assert.IsAssignableFrom<Dialog>(scope.TopDialog);
            Assert.Equal("Config", question.Title);
            Press(question, "Cancel");

            foreach (bool tick in ScopedDialogTests.Until(() => !scope.HasOpenDialog, "the question closed")) yield return tick;
            Assert.NotNull(fixture.Editor.Session);
            Assert.False(fixture.Covered.Visible);
            Assert.Empty(fixture.Closed);
        }
    }

    private static void Press(Dialog dialog, string label) =>
        dialog.Buttons.Single(button => button.Text.TrimStart('_') == label).InvokeCommand(Command.Accept);

    [Fact]
    public void Leave_with_no_editor_open_does_nothing()
    {
        TabFixture.Run(80, 24, fixture =>
        {
            fixture.Editor.Leave();

            Assert.Null(fixture.Editor.Session);
            Assert.Empty(fixture.Closed);
            Assert.True(fixture.Covered.Visible);
        });
    }
}

/// <summary>
/// Answers the next question dialog with the button labelled <paramref name="button"/>. The watch runs in the dialog's own loop, so it is started
/// before the question is asked. <see cref="Answered"/> tells whether a dialog with that title was shown.
/// </summary>
internal sealed class ConfirmAnswer : IDisposable
{
    private readonly IApplication _app;
    private readonly object? _timer;

    public ConfirmAnswer(IApplication app, string button, string title = "Config")
    {
        _app = app;
        _timer = app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (Answered || app.TopRunnableView is not Dialog<int> dialog || dialog.Title != title)
            {
                return true;
            }

            Answered = true;
            dialog.Buttons.Single(b => b.Text.TrimStart('_') == button).InvokeCommand(Command.Accept);
            return false;
        });
    }

    public bool Answered { get; private set; }

    public void Dispose()
    {
        if (_timer is not null)
        {
            _app.RemoveTimeout(_timer);
        }
    }
}

/// <summary>
/// A plain host window with a tab's container and the host's covered view, and a fake host, for the tests of <see cref="TabConfigEditor"/> and of
/// the embedded window. The fixture's temporary folder is removed when it is disposed.
/// </summary>
internal sealed class TabFixture : IDisposable
{
    /// <summary>A configuration with a string value, which the host's schema accepts.</summary>
    public const string Document = "{\n  \"a\": \"x\"\n}";

    private const string SchemaText = """{ "type": "object", "properties": { "a": { "type": "string" } } }""";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"tab-config-{Guid.NewGuid():N}"[..20]);

    private TabFixture(IApplication app)
    {
        App = app;
        Root = new Window { BorderStyle = LineStyle.None };
        Container = new View { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
        Covered = new View { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
        Container.Add(Covered);
        Root.Add(Container);
        Host = new FakeEditorHost(app);
        Editor = new TabConfigEditor(Host, Container);
        Directory.CreateDirectory(_dir);
        Schema = new Uri(Path.Combine(_dir, "app.schema.json"));
        File.WriteAllText(Schema.LocalPath, SchemaText, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public IApplication App { get; }
    public Window Root { get; }
    public View Container { get; }
    public View Covered { get; }
    public FakeEditorHost Host { get; }
    public TabConfigEditor Editor { get; }
    public Uri Schema { get; }
    public List<bool> Closed { get; } = [];

    /// <summary>The embedded window of the editor that is shown. Valid only while one is open.</summary>
    public MainWindow Window => (MainWindow)Editor.Session!.View;

    /// <summary>
    /// Runs the steps in a host window of the given size, with a fixture and a fresh application, and returns the screens. The fixture is disposed
    /// when the run ends.
    /// </summary>
    public static List<TerminalScreen> Run(int width, int height, params Action<TabFixture>[] steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        using TabFixture fixture = new(app);
        return TerminalHarness.RunWindow(app, fixture.Root, width, height, steps.Select(step => (Action)(() => step(fixture))).ToArray());
    }

    /// <summary>
    /// Runs the steps on the application's loop, with the tab's container marked as the scope of its dialogs (see <see cref="DialogScope"/>), so the
    /// unsaved-changes question of the editor's way back is hosted in the tab. The steps yield between their waits (see <see cref="ScopedDialogTests"/>).
    /// </summary>
    public static void RunScoped(Func<TabFixture, IEnumerable<bool>> steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        using TabFixture fixture = new(app);
        fixture.Root.X = 0;
        fixture.Root.Y = 0;
        fixture.Root.Width = 80;
        fixture.Root.Height = 24;
        DialogScope.Mark(fixture.Container);
        ScopedDialogTests.RunScenario(app, fixture.Root, () => steps(fixture));
    }

    /// <summary>Writes a configuration with the given text beside the host's schema, and returns its path.</summary>
    public string Write(string text)
    {
        string path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    /// <summary>Opens the file in the tab, as the host's editor does, with the test's options.</summary>
    public void Open(string path, params IConfigCheck[] checks) =>
        Editor.Open(path, new TabConfigEditorOptions("app", Schema, checks, "commands", "config.json"), Covered, Closed.Add);

    /// <summary>Makes the first value of the document dirty: down to the first field, edit it, and type <c>y</c>.</summary>
    public static void EditFirstValue(MainWindow window)
    {
        Keys(window, Key.CursorDown, Key.Enter);
        foreach (char c in "y")
        {
            window.NewKeyDownEvent(new Key(c));
        }

        Keys(window, Key.Enter);
    }

    /// <summary>Sends the keys to the window, one after another.</summary>
    public static void Keys(MainWindow window, params Key[] keys)
    {
        foreach (Key key in keys)
        {
            window.NewKeyDownEvent(key);
        }
    }

    public void Dispose()
    {
        Editor.Dispose();
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }
}
