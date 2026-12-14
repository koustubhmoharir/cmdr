using Cfgedit.Core;
using Cfgedit.Core.Schema;
using Cfgedit.Tui;
using Shared.Core;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cfgedit.Tests;

/// <summary>
/// The hosted window, as drawn and driven: the hints of each mode (Ctrl+Q says Back to the host; no Ctrl+O, no Ctrl+K), the title's host name,
/// Ctrl+O and Ctrl+K opening nothing, Ctrl+Q stopping the window, <see cref="MainWindow.Saved"/>, the host's checks and the forced schema's
/// mismatch warning. The end-to-end test drives <see cref="HostedEditor.Edit"/> itself in a nested run of the harness's application.
/// </summary>
public sealed partial class EditingWindowTests
{
    private const string HostName = "cmdr";
    private const string HostedQuitHint = "^Q Back to cmdr";
    // At 80 columns the hosted left part is cut after its first characters: the palette's key and Back to the host take the right part, and
    // the gap of two columns comes before it.
    private const string HostedTreeLeft = "a/i Add  d Dup  t Type  / Find  c Copy  ^E Text …";
    private const string HostedSchemaText = """{ "type": "object", "properties": { "a": { "type": "string" } } }""";
    private const string OtherSchemaUri = "https://example.test/other.schema.json";

    // The document of the hosted tests: "a" is a string, so the schema accepts it.
    private const string HostedDoc = "{\n  \"a\": \"x\"\n}";

    private static Uri HostSchemaOf(OpenedFile file) => new(Path.Combine(Path.GetDirectoryName(file.Path)!, "app.schema.json"));

    // The hosted file: the document, with its schema beside it as app.schema.json (the host's schema, so the title says "app").
    private OpenedFile OpenHosted(string text) => OpenSchema(text, ("app.schema.json", HostedSchemaText));

    private static SchemaSession HostedSession(OpenedFile file, params IConfigCheck[] checks) =>
        new(
            new SchemaOptions(HostSchema: HostSchemaOf(file), HostName: HostName),
            CfgeditSettings.Defaults(),
            SchemaSession.DefaultSources(null),
            checks);

    /// <summary>Runs the hosted window with its session, as the host does: no fetcher and no cache. The steps and the screens are as for <see cref="Run"/>.</summary>
    private static Session RunHosted(
        OpenedFile file,
        int width,
        int height,
        Func<(PickOutcome Outcome, OpenedFile? File)>? pick,
        IConfigCheck[]? checks,
        params Action<IApplication, MainWindow>[] steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        using var window = new MainWindow(file, pick ?? (() => (PickOutcome.Back, null)), schema: HostedSession(file, checks ?? []), hostName: HostName);
        List<TerminalScreen> screens = TerminalHarness.RunWindow(
            app,
            window,
            width,
            height,
            steps.Select(step => (Action)(() => step(app, window))).ToArray());
        return new Session(screens, window);
    }

    // The hosted hints: the quit key on the right, and no key that opens a file or a picker.
    private static void AssertHostedHints(TerminalScreen screen)
    {
        string row = screen.Text(23);
        Assert.EndsWith(HostedQuitHint, row, StringComparison.Ordinal);
        Assert.DoesNotContain("^O", row, StringComparison.Ordinal);
        Assert.DoesNotContain("^K", row, StringComparison.Ordinal);
        Assert.DoesNotContain("Schema", row, StringComparison.Ordinal);
    }

    [Fact]
    public void Hosted_tree_hints_say_back_to_the_host_and_offer_no_open_or_schema_key()
    {
        OpenedFile file = OpenHosted(HostedDoc);

        Session session = RunHosted(file, 80, 24, null, null, (_, w) => { });

        TerminalScreen screen = session.Screens[0];
        Assert.StartsWith(HostedTreeLeft, screen.Text(23), StringComparison.Ordinal);
        AssertHostedHints(screen);
    }

    [Fact]
    public void Hosted_table_hints_offer_no_open_or_schema_key()
    {
        OpenedFile file = OpenHosted(HostedDoc);

        Session session = RunHosted(file, 80, 24, null, null, (_, w) => Keys(w, new Key('T')));

        AssertHostedHints(session.Screens[^1]);
    }

    [Fact]
    public void Hosted_text_hints_offer_no_open_or_schema_key()
    {
        OpenedFile file = OpenHosted(HostedDoc);

        Session session = RunHosted(file, 80, 24, null, null, (_, w) => Keys(w, Key.E.WithCtrl));

        AssertHostedHints(session.Screens[^1]);
    }

    [Fact]
    public void Ctrl_E_in_the_hosted_editor_switches_between_the_tree_and_the_text_and_the_editor_keeps_running()
    {
        OpenedFile file = OpenHosted(HostedDoc);

        Session session = RunHosted(
            file,
            80,
            24,
            null,
            null,
            (_, w) => Keys(w, Key.E.WithCtrl),
            (_, w) => Keys(w, Key.E.WithCtrl));

        Assert.Contains("[text]", session.Screens[1].Text(0), StringComparison.Ordinal);
        Assert.DoesNotContain("[text]", session.Screens[2].Text(0), StringComparison.Ordinal);
        AssertHostedHints(session.Screens[2]);
        Assert.False(session.Window.Stopped);
    }

    [Fact]
    public void Hosted_title_ends_with_the_host_name()
    {
        OpenedFile file = OpenHosted(HostedDoc);

        Session session = RunHosted(file, 80, 24, null, null, (_, w) => { });

        Assert.Contains("config.json ▾ [jsonc] schema: app — cmdr", session.Screens[0].Text(0), StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_O_opens_nothing_in_a_hosted_tree()
    {
        OpenedFile file = OpenHosted(HostedDoc);
        int picks = 0;

        Session session = RunHosted(
            file,
            80,
            24,
            () =>
            {
                picks++;
                return (PickOutcome.Back, null);
            },
            null,
            (app, w) =>
            {
                using var dialog = new DialogWatch(app, "a dialog", view => view is not MainWindow, null, null);
                Keys(w, Key.O.WithCtrl);
                dialog.Finish(expectOpened: false);
            });

        Assert.Equal(0, picks);
        Assert.Null(session.Window.SwitchTo);
        Assert.False(session.Window.Stopped);
    }

    [Fact]
    public void Ctrl_O_opens_nothing_in_a_hosted_table_or_text()
    {
        OpenedFile file = OpenHosted(HostedDoc);
        int picks = 0;

        Session session = RunHosted(
            file,
            80,
            24,
            () =>
            {
                picks++;
                return (PickOutcome.Back, null);
            },
            null,
            (app, w) =>
            {
                using var dialog = new DialogWatch(app, "a dialog", view => view is not MainWindow, null, null);
                Keys(w, new Key('T'), Key.O.WithCtrl);
                dialog.Finish(expectOpened: false);
            },
            (app, w) =>
            {
                using var dialog = new DialogWatch(app, "a dialog", view => view is not MainWindow, null, null);
                Keys(w, Key.Esc, Key.E.WithCtrl, Key.O.WithCtrl);
                dialog.Finish(expectOpened: false);
            });

        Assert.Equal(0, picks);
        Assert.Null(session.Window.SwitchTo);
        Assert.False(session.Window.Stopped);
    }

    [Fact]
    public void Ctrl_O_on_an_open_field_does_nothing_and_the_field_keeps_its_text()
    {
        OpenedFile file = OpenHosted(HostedDoc);
        int picks = 0;
        string? before = null;

        Session session = RunHosted(
            file,
            80,
            24,
            () =>
            {
                picks++;
                return (PickOutcome.Back, null);
            },
            null,
            (_, w) =>
            {
                Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter);
                Type(w, "yz");
                before = EditorOf(w).Text;
            },
            (_, w) =>
            {
                Keys(w, Key.O.WithCtrl);
                Assert.Equal(before, EditorOf(w).Text);
            });

        Assert.Equal(0, picks);
        Assert.Null(session.Window.SwitchTo);
        // Enter opens the field with the value selected, so the first typed character replaces it.
        Assert.Equal("yz", before);
    }

    [Fact]
    public void Ctrl_K_opens_no_schema_picker_in_a_hosted_tree()
    {
        OpenedFile file = OpenHosted(HostedDoc);

        Session session = RunHosted(
            file,
            80,
            24,
            null,
            null,
            (app, w) =>
            {
                using var dialog = new DialogWatch(app, "the schema picker", view => view is not MainWindow, null, null);
                Keys(w, Key.K.WithCtrl);
                dialog.Finish(expectOpened: false);
            });

        Assert.Contains("schema: app", session.Screens[^1].Text(0), StringComparison.Ordinal);
    }

    [Fact]
    public void Saved_is_false_until_a_save_succeeds_and_true_after_ctrl_S()
    {
        OpenedFile file = OpenHosted(HostedDoc);
        bool? before = null;

        Session session = RunHosted(
            file,
            80,
            24,
            null,
            null,
            (_, w) => before = w.Saved,
            (_, w) =>
            {
                Assert.False(w.Saved);
                Keys(w, Key.S.WithCtrl);
            },
            (_, w) => Assert.True(w.Saved));

        Assert.False(before);
        Assert.True(session.Window.Saved);
    }

    [Fact]
    public void Ctrl_Q_leaves_a_clean_hosted_window()
    {
        OpenedFile file = OpenHosted(HostedDoc);

        Session session = RunHosted(
            file,
            80,
            24,
            null,
            null,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "no prompt", IsDialogTitled("Quit"), null, "Cancel");
                Keys(w, Key.Q.WithCtrl);
                prompt.Finish(expectOpened: false);
                Assert.True(w.Stopped);
            });

        Assert.True(session.Window.Stopped);
        Assert.False(session.Window.ReturnToPicker);
    }

    [Fact]
    public void A_host_check_problem_is_in_the_title_the_gutter_and_the_detail_line()
    {
        OpenedFile file = OpenHosted(HostedDoc);
        var check = new FakeHostCheck(HostSchemaOf(file).AbsoluteUri, new ConfigCheckProblem(ConfigCheckSeverity.Error, "bad value", "/a"));

        Session session = RunHosted(file, 80, 24, null, [check], (_, w) => Keys(w, Key.CursorDown));

        TerminalScreen screen = session.Screens[^1];
        Assert.Contains("schema: app ✗ 1", screen.Text(0), StringComparison.Ordinal);
        Assert.StartsWith("✗", screen.Text(screen.RowOf("a: x")), StringComparison.Ordinal);
        Assert.Contains("fake: bad value", screen.Text(22), StringComparison.Ordinal);
    }

    [Fact]
    public void A_different_schema_named_by_the_file_is_a_warning_on_its_value()
    {
        OpenedFile file = OpenHosted($"{{\n  \"$schema\": \"{OtherSchemaUri}\",\n  \"a\": \"x\"\n}}");

        Session session = RunHosted(file, 80, 24, null, null, (_, w) => Keys(w, Key.CursorDown));

        TerminalScreen screen = session.Screens[^1];
        Assert.Contains("schema: app ! 1", screen.Text(0), StringComparison.Ordinal);
        Assert.StartsWith("!", screen.Text(screen.RowOf("$schema")), StringComparison.Ordinal);
        Assert.Contains($"this file names {OtherSchemaUri}; cmdr checks it with ", screen.Text(22), StringComparison.Ordinal);
    }

    [Fact]
    public void HostedEditor_edit_runs_the_hosted_window_and_reports_whether_it_saved()
    {
        OpenedFile file = OpenHosted(HostedDoc);
        var options = new HostedEditorOptions(HostName, HostSchemaOf(file), []);
        HostedEditResult? result = null;
        Exception? failure = null;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);

        // The host's window is a plain one; the editor runs nested in its step. A timer finds the editor on top, saves and quits it.
        TerminalHarness.RunWindow(app, new Window(), 80, 24, (Action)(() =>
        {
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (app.TopRunnableView is not MainWindow editor)
                {
                    return true;
                }

                try
                {
                    Keys(editor, Key.S.WithCtrl, Key.Q.WithCtrl);
                }
                catch (Exception ex)
                {
                    failure = ex;
                }

                return false;
            });
            result = HostedEditor.Edit(app, file.Path, options);
        }));

        if (failure is not null)
        {
            throw failure;
        }

        Assert.NotNull(result);
        Assert.True(result.Saved);
    }

    [Fact]
    public void HostedEditor_edit_of_a_missing_file_throws_before_any_window_is_shown()
    {
        string missing = Path.Combine(Path.GetTempPath(), $"cfg-missing-{Guid.NewGuid():N}", "config.json");
        var options = new HostedEditorOptions(HostName, new Uri("https://example.test/app.schema.json"), []);
        using IApplication app = Application.Create();
        app.Init("ansi");

        CfgeditException ex = Assert.Throws<CfgeditException>(() => HostedEditor.Edit(app, missing, options));

        Assert.Equal(missing, ex.Path);
    }

    [Fact]
    public void HostedEditor_edit_validates_its_arguments()
    {
        var options = new HostedEditorOptions(HostName, new Uri("https://example.test/app.schema.json"), []);
        using IApplication app = Application.Create();
        app.Init("ansi");

        Assert.Throws<ArgumentNullException>(() => HostedEditor.Edit(null!, "config.json", options));
        Assert.Throws<ArgumentNullException>(() => HostedEditor.Edit(app, null!, options));
        Assert.Throws<ArgumentNullException>(() => HostedEditor.Edit(app, "config.json", null!));
        Assert.Throws<ArgumentException>(() => HostedEditor.Edit(app, " ", options));
        Assert.Throws<ArgumentException>(() => HostedEditor.Edit(app, "config.json", options with { HostName = " " }));
        Assert.Throws<ArgumentException>(() => HostedEditor.Edit(app, "config.json", options with { Schema = new Uri("app.schema.json", UriKind.Relative) }));
    }

    // A check that always gives the same problems, for the schema the host forces.
    private sealed class FakeHostCheck(string schemaId, params ConfigCheckProblem[] problems) : IConfigCheck
    {
        public string SchemaId { get; } = schemaId;

        public string Name => "fake";

        public IReadOnlyList<ConfigCheckProblem> Check(string path, string text, CancellationToken cancellationToken) => problems;
    }
}
