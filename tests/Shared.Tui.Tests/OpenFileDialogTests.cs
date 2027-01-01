using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests;

/// <summary>
/// The shared Open file dialog (<see cref="OpenFileDialog.Ask(IApplication, IReadOnlyList{IAllowedType}, string?)"/>), driven by key events through
/// the application from a timer that runs in its loop: where it starts, what it lists, how a file is chosen or the dialog cancelled, and how it fits
/// a small screen and a tab.
/// </summary>
public sealed class OpenFileDialogTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"shared-open-file-{Guid.NewGuid():N}");

    public OpenFileDialogTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "sub"));
        File.WriteAllText(Path.Combine(_folder, "chosen.json"), "{}");
        File.WriteAllText(Path.Combine(_folder, "notes.txt"), "text");
        File.WriteAllText(Path.Combine(_folder, "sub", "deeper.json"), "{}");
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private string At(params string[] parts) => Path.Combine([_folder, .. parts]);

    private static string Folder(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static string[] Names(OpenFileView view) => view.List.Entries.Select(entry => entry!.Name).ToArray();

    // What a scenario is given: the application, and a way to press keys.
    private sealed record Ui(IApplication App)
    {
        public void Press(params Key[] keys)
        {
            foreach (Key key in keys)
            {
                App.Keyboard.RaiseKeyDownEvent(key);
            }

            App.LayoutAndDraw();
        }

        public void Type(string text) => Press(text.Select(c => new Key(c)).ToArray());
    }

    // Runs the steps of a scenario, one a tick, once the dialog is ready and each time its list has settled. A step that waits for something else
    // yields false until it is there. A scenario that does not end in time stops the application, so that the test fails instead of hanging.
    private static void Drive(IApplication app, Func<OpenFileView?> find, Func<OpenFileView, IEnumerable<bool>> scenario, Action stop, Action<Exception> failed)
    {
        IEnumerator<bool>? steps = null;
        OpenFileView? view = null;
        int ticks = 0;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            try
            {
                if (++ticks > 500)
                {
                    throw new TimeoutException("The scenario did not end.");
                }

                view ??= find();
                if (view is null || view.List.Folder.Length == 0 || view.List.IsLoading || view.List.IsSearchRunning)
                {
                    return true;
                }

                steps ??= scenario(view).GetEnumerator();
                if (steps.MoveNext())
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                failed(ex);
            }

            stop();
            return false;
        });
    }

    // Runs the dialog from a folder (or none) on an 80 by 24 screen, and returns what it answered.
    private string? Run(string? startFolder, Func<OpenFileView, Ui, IEnumerable<bool>> scenario, int width = 80, int height = 24)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        var ui = new Ui(app);
        Exception? failure = null;
        OpenFileView? shown = null;
        bool ended = false;
        Drive(app, () => shown = app.TopRunnable as OpenFileView, view => scenario(view, ui), () =>
        {
            ended = true;
            if (shown is not null)
            {
                // A menu that a failed scenario left open is closed with the dialog.
                while (app.TopRunnable is { } top && top != shown)
                {
                    app.RequestStop(top);
                    break;
                }

                app.RequestStop(shown);
            }
        }, ex => failure = ex);

        string? chosen = OpenFileDialog.Ask(app, [new AllowedType("Config files", ".json")], startFolder);
        Assert.Null(failure);
        Assert.True(shown is not null || ended, "The dialog did not appear.");
        return chosen;
    }

    // Runs the dialog hosted in a tab of the size given, on an 80 by 24 screen.
    private (string? Chosen, bool Answered) RunHosted(int width, int height, Func<OpenFileView, Ui, View, IEnumerable<bool>> scenario)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        var tab = new Window { X = 0, Y = 0, Width = width, Height = height, BorderStyle = Terminal.Gui.Drawing.LineStyle.None };
        DialogScope scope = DialogScope.Mark(tab);
        var ui = new Ui(app);
        Exception? failure = null;
        string? chosen = null;
        bool answered = false;
        app.AddTimeout(TimeSpan.Zero, () =>
        {
            OpenFileDialog.Ask(app, tab, [new AllowedType("Config files", ".json")], _folder, path =>
            {
                chosen = path;
                answered = true;
                app.RequestStop(tab);
            });
            return false;
        });
        Drive(app, () => scope.TopDialog as OpenFileView, view => scenario(view, ui, tab), () =>
        {
            if (!answered) app.RequestStop(tab);
        }, ex => failure = ex);

        app.Run(tab);
        Assert.Null(failure);
        return (chosen, answered);
    }

    // Ctrl+L and a path, then Enter.
    private static void Go(Ui ui, string path)
    {
        ui.Press(Key.L.WithCtrl);
        ui.Type(path);
        ui.Press(Key.Enter);
    }

    [Fact]
    public void The_dialog_starts_in_the_folder_given_with_the_list_focused_and_returns_the_file_chosen()
    {
        string? chosen = Run(_folder, Steps);

        Assert.Equal(At("chosen.json"), chosen);

        IEnumerable<bool> Steps(OpenFileView view, Ui ui)
        {
            Assert.Equal(Folder(_folder), view.List.Folder);
            Assert.True(view.List.HasFocus);
            ui.Press(Key.CursorDown, Key.Enter);
            yield return true;
        }
    }

    [Fact]
    public void Without_a_folder_the_dialog_starts_in_the_current_directory_and_Esc_answers_null()
    {
        string? shown = null;

        string? chosen = Run(null, Steps);

        Assert.Equal(Folder(Directory.GetCurrentDirectory()), shown);
        Assert.Null(chosen);

        IEnumerable<bool> Steps(OpenFileView view, Ui ui)
        {
            shown = view.List.Folder;
            ui.Press(Key.Esc);
            yield return true;
        }
    }

    [Fact]
    public void A_folder_that_does_not_exist_is_ignored_and_the_dialog_starts_in_the_current_directory()
    {
        string? shown = null;

        Run(At("missing"), Steps);

        Assert.Equal(Folder(Directory.GetCurrentDirectory()), shown);

        IEnumerable<bool> Steps(OpenFileView view, Ui ui)
        {
            shown = view.List.Folder;
            ui.Press(Key.Esc);
            yield return true;
        }
    }

    [Fact]
    public void The_type_hides_other_files_but_no_folder()
    {
        Run(_folder, Steps);

        static IEnumerable<bool> Steps(OpenFileView view, Ui ui)
        {
            Assert.Equal(["sub", "chosen.json"], Names(view));
            Assert.Equal("Type: Config files ▾", view.TypeButton.Text);
            Assert.Equal("2 items", view.StatusLabel.Text);
            ui.Press(Key.Esc);
            yield return true;
        }
    }

    [Fact]
    public void All_files_is_chosen_from_the_menu_of_the_type_button_and_the_folder_stays()
    {
        Run(_folder, Steps);

        IEnumerable<bool> Steps(OpenFileView view, Ui ui)
        {
            view.TypeButton.SetFocus();
            bool opened = false;

            // The menu runs inside the key press, so it is answered from its own loop.
            ui.App.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (ui.App.TopRunnable is not CommandPaletteDialog) return true;
                opened = true;
                ui.Press(Key.CursorDown, Key.Enter);
                return false;
            });
            ui.Press(Key.Enter);
            yield return true;
            Assert.True(opened, "The menu did not open.");
            Assert.Equal(["sub", "chosen.json", "notes.txt"], Names(view));
            Assert.Equal("Type: All files ▾", view.TypeButton.Text);
            Assert.Equal(Folder(_folder), view.List.Folder);
            Assert.True(view.List.HasFocus);
            ui.Press(Key.Esc);
            yield return true;
        }
    }

    [Fact]
    public void Enter_on_a_folder_opens_it_and_Left_goes_back_up()
    {
        string? chosen = Run(_folder, Steps);

        Assert.Equal(At("sub", "deeper.json"), chosen);

        IEnumerable<bool> Steps(OpenFileView view, Ui ui)
        {
            ui.Press(Key.Enter);
            yield return true;
            Assert.Equal(At("sub"), view.List.Folder);
            ui.Press(Key.CursorLeft);
            yield return true;
            Assert.Equal(Folder(_folder), view.List.Folder);
            ui.Press(Key.Enter);
            yield return true;
            ui.Press(Key.Enter);
            yield return true;
        }
    }

    [Fact]
    public void A_file_found_below_the_folder_is_chosen()
    {
        string? chosen = Run(_folder, Steps);

        Assert.Equal(At("sub", "deeper.json"), chosen);

        IEnumerable<bool> Steps(OpenFileView view, Ui ui)
        {
            ui.Press(Key.F.WithCtrl);
            Assert.True(view.FindRow.Visible);
            Assert.True(view.FindRow.Field.HasFocus);
            ui.Type("deep");
            while (!view.List.Entries.Any(entry => entry?.Name == "deeper.json") || view.List.IsSearchRunning) yield return true;
            ui.Press(Key.CursorDown);
            Assert.True(view.List.HasFocus);
            while (view.List.Current?.Name != "deeper.json") ui.Press(Key.CursorDown);
            ui.Press(Key.Enter);
            yield return true;
        }
    }

    [Fact]
    public void A_typed_folder_is_shown_and_the_list_gets_the_focus()
    {
        Run(_folder, Steps);

        IEnumerable<bool> Steps(OpenFileView view, Ui ui)
        {
            Go(ui, "sub");
            yield return true;
            Assert.Equal(At("sub"), view.List.Folder);
            Assert.True(view.List.HasFocus);
            ui.Press(Key.Esc);
            yield return true;
        }
    }

    [Theory]
    [InlineData("chosen.json")]
    [InlineData("notes.txt")]
    public void A_typed_file_is_chosen_also_when_the_type_hides_it(string name)
    {
        string? chosen = Run(_folder, Steps);

        Assert.Equal(At(name), chosen);

        IEnumerable<bool> Steps(OpenFileView view, Ui ui)
        {
            Go(ui, At(name));
            yield return true;
        }
    }

    [Fact]
    public void A_typed_path_that_does_not_exist_is_reported_and_kept()
    {
        string? chosen = Run(_folder, Steps);

        Assert.Null(chosen);

        static IEnumerable<bool> Steps(OpenFileView view, Ui ui)
        {
            Go(ui, "nothing.json");
            yield return true;
            Assert.Equal("nothing.json does not exist.", view.Hints.Shown.Text);
            Assert.Equal("nothing.json", view.PathBox.Text);
            Assert.True(view.PathBox.HasFocus);
            ui.Press(Key.Esc, Key.Esc);
            yield return true;
        }
    }

    [Fact]
    public void Esc_undoes_one_step_at_a_time_and_then_cancels()
    {
        bool stillOpen = false;

        string? chosen = Run(_folder, Steps);

        Assert.Null(chosen);
        Assert.True(stillOpen);

        IEnumerable<bool> Steps(OpenFileView view, Ui ui)
        {
            // The completion popup, then the typed path.
            ui.Press(Key.L.WithCtrl);
            ui.Type("su");
            Assert.True(view.PathPopup.Visible);
            ui.Press(Key.Esc);
            Assert.False(view.PathPopup.Visible);
            Assert.True(view.PathBox.HasFocus);
            ui.Press(Key.Esc);
            Assert.True(view.List.HasFocus);
            Assert.Equal(Folder(_folder), view.PathBox.Text);

            // The find's text, then the find.
            ui.Press(Key.F.WithCtrl);
            ui.Type("cho");
            yield return true;
            ui.Press(Key.Esc);
            yield return true;
            Assert.True(view.FindRow.Visible);
            Assert.Equal(string.Empty, view.FindRow.Field.Text);
            Assert.False(view.List.IsSearching);
            ui.Press(Key.Esc);
            yield return true;
            Assert.False(view.FindRow.Visible);
            Assert.True(view.List.HasFocus);
            stillOpen = ui.App.TopRunnable == view;
            ui.Press(Key.Esc);
            yield return true;
        }
    }

    [Fact]
    public void Down_reopens_the_completion_list_and_leaves_the_focus_in_the_path()
    {
        Run(_folder, Steps);

        static IEnumerable<bool> Steps(OpenFileView view, Ui ui)
        {
            ui.Press(Key.L.WithCtrl);
            ui.Type("su");
            ui.Press(Key.Esc);
            Assert.False(view.PathPopup.Visible);
            ui.Press(Key.CursorDown);
            Assert.True(view.PathPopup.Visible);
            Assert.Equal(-1, view.PathPopup.Selected);
            Assert.True(view.PathBox.HasFocus);
            Assert.False(view.List.HasFocus);
            ui.Press(Key.Esc, Key.Esc, Key.Esc);
            yield return true;
        }
    }

    [Fact]
    public void Nothing_can_be_marked()
    {
        Run(_folder, Steps);

        static IEnumerable<bool> Steps(OpenFileView view, Ui ui)
        {
            ui.Press(Key.Space);
            Assert.Equal(0, view.List.MarkedCount);
            ui.Press(Key.CursorDown.WithShift);
            Assert.Equal("chosen.json", view.List.Current!.Name);
            ui.Press(Key.InsertChar, Key.A.WithCtrl, Key.CursorUp.WithShift);
            Assert.Equal(0, view.List.MarkedCount);
            ui.Press(Key.Esc);
            yield return true;
        }
    }

    [Fact]
    public void Esc_with_a_typed_prefix_clears_it_and_leaves_the_dialog_open()
    {
        bool stillOpen = false;

        string? chosen = Run(_folder, Steps);

        Assert.Null(chosen);
        Assert.True(stillOpen);

        IEnumerable<bool> Steps(OpenFileView view, Ui ui)
        {
            ui.Type("c");
            Assert.Equal("c", view.List.TypedPrefix);
            ui.Press(Key.Esc);
            yield return true;
            Assert.Equal(string.Empty, view.List.TypedPrefix);
            stillOpen = ui.App.TopRunnable == view;
            ui.Press(Key.Esc);
            yield return true;
        }
    }

    [Fact]
    public void The_Open_button_chooses_the_file_of_the_current_row()
    {
        string? chosen = Run(_folder, Steps);

        Assert.Equal(At("chosen.json"), chosen);

        static IEnumerable<bool> Steps(OpenFileView view, Ui ui)
        {
            ui.Press(Key.CursorDown);
            view.OpenButton.SetFocus();
            ui.Press(Key.Enter);
            yield return true;
        }
    }

    [Fact]
    public void The_Open_button_on_an_empty_folder_says_that_there_is_nothing_to_open()
    {
        Directory.CreateDirectory(At("empty"));

        Run(At("empty"), Steps);

        static IEnumerable<bool> Steps(OpenFileView view, Ui ui)
        {
            view.OpenButton.SetFocus();
            ui.Press(Key.Enter);
            Assert.Equal("Nothing to open.", view.Hints.Shown.Text);
            yield return true;
            Assert.Equal(view, ui.App.TopRunnable);
            ui.Press(Key.Esc);
            yield return true;
        }
    }

    [Fact]
    public void Tab_goes_from_the_list_to_the_buttons_and_Cancel_answers_null()
    {
        string? chosen = Run(_folder, Steps);

        Assert.Null(chosen);

        static IEnumerable<bool> Steps(OpenFileView view, Ui ui)
        {
            ui.Press(Key.Tab);
            Assert.True(view.TypeButton.HasFocus);
            ui.Press(Key.CursorRight);
            Assert.True(view.OpenButton.HasFocus);
            ui.Press(Key.Tab);
            Assert.True(view.CancelButton.HasFocus);
            ui.Press(Key.Enter);
            yield return true;
        }
    }

    [Fact]
    public void Nothing_overlaps_on_80_by_24()
    {
        Run(_folder, Steps);

        static IEnumerable<bool> Steps(OpenFileView view, Ui ui)
        {
            Assert.Equal(76, view.Frame.Width);
            Assert.Equal(22, view.Frame.Height);
            AssertNoOverlap(view);
            ui.Press(Key.F.WithCtrl);
            ui.Type("o");
            yield return true;
            AssertNoOverlap(view);
            ui.Press(Key.Esc, Key.Esc, Key.Esc);
            yield return true;
        }
    }

    [Fact]
    public void Hosted_in_a_small_tab_it_fits_the_tab_without_overlap_and_Esc_answers_null()
    {
        var result = RunHosted(40, 12, Steps);

        Assert.True(result.Answered);
        Assert.Null(result.Chosen);

        static IEnumerable<bool> Steps(OpenFileView view, Ui ui, View tab)
        {
            ui.App.LayoutAndDraw();
            Assert.Equal(tab, ui.App.TopRunnableView);
            Assert.True(view.List.HasFocus);
            Assert.Equal(40, view.Frame.Width);
            Assert.Equal(12, view.Frame.Height);
            AssertNoOverlap(view);
            ui.Press(Key.F.WithCtrl);
            AssertNoOverlap(view);
            ui.Press(Key.Esc, Key.Esc);
            yield return true;
        }
    }

    [Fact]
    public void Hosted_in_a_tab_choosing_a_file_answers_its_path()
    {
        var result = RunHosted(60, 20, Steps);

        Assert.True(result.Answered);
        Assert.Equal(At("chosen.json"), result.Chosen);

        static IEnumerable<bool> Steps(OpenFileView view, Ui ui, View tab)
        {
            ui.Press(Key.CursorDown, Key.Enter);
            yield return true;
        }
    }

    // The parts that are shown lie inside the dialog and apart from each other. The crumbs lie over the path field on purpose.
    private static void AssertNoOverlap(OpenFileView view)
    {
        view.App!.LayoutAndDraw();
        View[] parts = view.SubViews
            .Where(part => part.Visible && part is not PathBreadcrumbs && part.Frame is { Width: > 0, Height: > 0 })
            .ToArray();
        Assert.Contains(view.TypeButton, parts);
        Assert.Contains(view.OpenButton, parts);
        Assert.Contains(view.CancelButton, parts);
        foreach (View part in parts)
        {
            Assert.True(
                part.Frame.X >= 0 && part.Frame.Y >= 0 && part.Frame.Right <= view.Viewport.Width && part.Frame.Bottom <= view.Viewport.Height,
                $"{part.GetType().Name} {part.Frame} is outside {view.Viewport.Size}.");
            foreach (View other in parts.Where(other => other != part))
            {
                Assert.False(part.Frame.IntersectsWith(other.Frame), $"{part.GetType().Name} {part.Frame} overlaps {other.GetType().Name} {other.Frame}.");
            }
        }
    }
}
