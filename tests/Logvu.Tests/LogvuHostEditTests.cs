using Cfgedit.Core;
using Cfgedit.Tui;
using Logvu.Core.Config;
using Logvu.Tui;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Logvu.Tests;

/// <summary>
/// The host's edit wiring without a user: the pickers' F4 through their creation seam (an existing file goes to the editor, a missing one
/// is an error), the bars of the pickers at 80 columns, the hint a config that does not load gets, and the filter a switch carries from
/// one set to the next.
/// </summary>
[Collection("Terminal GUI")]
public sealed class LogvuHostEditTests : IDisposable
{
    private readonly LogSet _first = new(1);
    private readonly LogSet _second = new(1);
    private readonly LogSet _third = new(1);
    private readonly string _dir = Directory.CreateTempSubdirectory("logvu-host-edit-").FullName;
    private bool _disposed;

    /// <summary>The trust these configs are loaded with: the store is in the test's folder, and no script is trusted or asked about.</summary>
    private EnvScriptTrust Trust => new(new TrustedFolders(Path.Combine(_dir, "trusted.json")), _ => false);

    [Fact]
    public void The_picker_F4_gives_an_existing_file_to_the_editor_with_logvu_options_and_a_missing_one_an_error()
    {
        string existing = Path.GetFullPath(Path.Combine(_dir, "exists.json"));
        string missing = Path.GetFullPath(Path.Combine(_dir, "missing.json"));
        File.WriteAllText(existing, "{}");
        string store = Path.Combine(_dir, "recent.json");
        RecentFiles seed = RecentFiles.Load(store);
        seed.Add(missing);
        seed.Add(existing);
        seed.TrySave();

        using IApplication app = Application.Create();
        app.Init("ansi");
        var paths = new List<string>();
        var options = new List<HostedEditorOptions>();
        var errors = new List<string>();
        using RecentPicker<LogvuConfig> picker = LogvuHost.CreatePicker(
            app,
            RecentFiles.Load(store),
            "Recent configs",
            LogvuHost.PickerHints,
            Trust,
            editFile: (_, path, editorOptions) =>
            {
                paths.Add(path);
                options.Add(editorOptions);
                return new HostedEditResult(false);
            },
            showError: (title, message) => errors.Add(title + ": " + message));

        // The existing file is the first row (most recent): F4 gives it to the editor, and the picker stays.
        Assert.True(picker.NewKeyDownEvent(Key.F4));
        Assert.Equal([existing], paths);
        HostedEditorOptions edited = Assert.Single(options);
        Assert.Equal("logvu", edited.HostName);
        Assert.Equal(new Uri(LogvuConfig.SchemaUri), edited.Schema);
        Assert.IsType<LogvuConfigCheck>(Assert.Single(edited.Checks));
        Assert.Null(picker.Opened);
        Assert.Empty(errors);

        // The second row is missing: F4 shows the error and does not call the editor.
        Assert.True(picker.NewKeyDownEvent('2'));
        Assert.True(picker.NewKeyDownEvent(Key.F4));
        Assert.Equal([$"Configuration: {missing} does not exist."], errors);
        Assert.Single(paths);
    }

    [Fact]
    public void The_picker_F4_turns_an_editor_failure_into_an_error()
    {
        string existing = Path.GetFullPath(Path.Combine(_dir, "exists.json"));
        File.WriteAllText(existing, "{}");
        string store = Path.Combine(_dir, "recent.json");
        RecentFiles seed = RecentFiles.Load(store);
        seed.Add(existing);
        seed.TrySave();

        using IApplication app = Application.Create();
        app.Init("ansi");
        var errors = new List<string>();
        using RecentPicker<LogvuConfig> picker = LogvuHost.CreatePicker(
            app,
            RecentFiles.Load(store),
            "Open log set",
            LogvuHost.SetPickerHints,
            Trust,
            editFile: (_, _, _) => throw new CfgeditException("the file is locked"),
            showError: (title, message) => errors.Add(title + ": " + message));

        Assert.True(picker.NewKeyDownEvent(Key.F4));

        Assert.Equal(["Configuration: the file is locked"], errors);
        Assert.Null(picker.Opened);
    }

    [Fact]
    public void The_start_picker_bar_has_F4_Config_and_its_quit_hint_is_visible_at_80_columns()
    {
        string store = Path.Combine(_dir, "recent.json");
        using IApplication app = Application.Create();
        app.Init("ansi");
        using RecentPicker<LogvuConfig> picker = LogvuHost.CreatePicker(app, RecentFiles.Load(store), "Recent configs", LogvuHost.PickerHints, Trust);

        string bar = TerminalHarness.RunWindow(app, picker, 80, 24)[^1].Text(23);

        Assert.Contains("F4 Config", bar, StringComparison.Ordinal);
        Assert.EndsWith("Esc/^Q Quit", bar.TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_set_picker_bar_has_F4_Config_and_its_quit_hint_is_visible_at_80_columns()
    {
        string store = Path.Combine(_dir, "recent.json");
        using IApplication app = Application.Create();
        app.Init("ansi");
        using RecentPicker<LogvuConfig> picker = LogvuHost.CreatePicker(app, RecentFiles.Load(store), "Open log set", LogvuHost.SetPickerHints, Trust);

        string bar = TerminalHarness.RunWindow(app, picker, 80, 24)[^1].Text(23);

        Assert.Contains("F4 Config", bar, StringComparison.Ordinal);
        Assert.EndsWith("^Q Quit", bar.TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_config_that_does_not_load_and_exists_has_its_message_end_with_the_F4_hint()
    {
        string path = Path.Combine(_dir, "broken.json");
        File.WriteAllText(path, "{ not json");
        using IApplication app = Application.Create();
        app.Init("ansi");

        (LogvuConfig? value, string? error) = LogvuHost.LoadConfig(app, path, Trust);

        Assert.Null(value);
        Assert.StartsWith("Malformed JSON in '", error, StringComparison.Ordinal);
        Assert.EndsWith(" Press F4 to edit it.", error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_config_that_does_not_exist_has_no_F4_hint_and_a_config_that_loads_has_no_error()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");

        (LogvuConfig? missingValue, string? missingError) = LogvuHost.LoadConfig(app, Path.Combine(_dir, "nothing.json"), Trust);
        (LogvuConfig? value, string? error) = LogvuHost.LoadConfig(app, _first.Config.ConfigPath, Trust);

        Assert.Null(missingValue);
        Assert.NotNull(missingError);
        Assert.DoesNotContain("Press F4", missingError, StringComparison.Ordinal);
        Assert.NotNull(value);
        Assert.Null(error);
    }

    [Fact]
    public void A_filter_carried_by_a_switch_reaches_the_next_set_and_a_switch_without_one_carries_none()
    {
        var carried = new TimelineController.CarriedFilter(null);
        var seen = new List<TimelineController.CarriedFilter?>();

        LogvuHost.RunSets(_first.Config, (config, filter) =>
        {
            seen.Add(filter);
            if (config == _first.Config)
            {
                return new LogvuHost.SetSwitch(_second.Config, carried);
            }

            return config == _second.Config ? new LogvuHost.SetSwitch(_third.Config, null) : null;
        });

        Assert.Equal(new TimelineController.CarriedFilter?[] { null, carried, null }, seen);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _first.Dispose();
        _second.Dispose();
        _third.Dispose();
        Directory.Delete(_dir, recursive: true);
    }
}
