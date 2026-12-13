using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests;

/// <summary>
/// The shared Open file dialog (<see cref="OpenFileDialog.Ask"/>): it starts in the folder it is given, or in the current directory when none is
/// given (and when the folder does not exist), and returns the file chosen or null when cancelled. The dialog is driven from a timer that runs in its
/// modal loop, as the picker tests drive their dialogs.
/// </summary>
public sealed class OpenFileDialogTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"shared-open-file-{Guid.NewGuid():N}");

    public OpenFileDialogTests()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "chosen.json"), "{}");
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    // Runs the dialog from a folder (or none). The first time the open dialog is the top runnable, the timer records its folder and either chooses
    // the file or cancels with Esc. A dialog that never appears is stopped after a while, so that the test fails instead of hanging.
    private (string? Chosen, string? ShownFolder, bool Appeared) Run(string? startFolder, string? chooseFile, Action<IApplication>? inspect = null)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        string? shown = null;
        bool appeared = false;
        int ticks = 0;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (appeared)
            {
                return false;
            }

            if (app.TopRunnable is OpenDialog dialog)
            {
                appeared = true;
                shown = dialog.Path;
                inspect?.Invoke(app);
                if (chooseFile is null)
                {
                    // Cancelled: the dialog is stopped with no file chosen.
                    app.RequestStop(dialog);
                }
                else
                {
                    dialog.Path = chooseFile;
                    dialog.NewKeyDownEvent(Key.Enter);
                }

                return false;
            }

            if (++ticks > 200)
            {
                app.RequestStop();
                return false;
            }

            return true;
        });

        string? chosen = OpenFileDialog.Ask(app, [new AllowedType("Config files", ".json")], startFolder);
        return (chosen, shown, appeared);
    }

    private static string Folder(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    [Fact]
    public void File_column_names_are_gold_on_the_header_background()
    {
        var colors = new List<Color>();
        Run(_folder, null, app =>
        {
            app.LayoutAndDraw();
            foreach (var cell in app.Driver!.Contents!)
            {
                if (cell.Attribute is { } attr && attr.Background == AppLook.HeaderBackground && !string.IsNullOrWhiteSpace(cell.Grapheme))
                    colors.Add(attr.Foreground);
            }
        });
        Assert.Contains(new Color(0xEB, 0xCB, 0x8B), colors);
    }

    [Fact]
    public void The_dialog_starts_in_the_folder_given_and_returns_the_file_chosen()
    {
        string file = Path.Combine(_folder, "chosen.json");

        var result = Run(_folder, file);

        Assert.True(result.Appeared, "The open dialog did not appear.");
        Assert.Equal(Folder(_folder), Folder(result.ShownFolder!));
        Assert.Equal(Path.GetFullPath(file), Path.GetFullPath(result.Chosen!));
    }

    [Fact]
    public void Without_a_folder_the_dialog_starts_in_the_current_directory_as_before()
    {
        var result = Run(null, null);

        Assert.True(result.Appeared, "The open dialog did not appear.");
        Assert.Equal(Folder(Directory.GetCurrentDirectory()), Folder(result.ShownFolder!));
        Assert.Null(result.Chosen);
    }

    [Fact]
    public void A_folder_that_does_not_exist_is_ignored_and_the_dialog_starts_in_the_current_directory()
    {
        string missing = Path.Combine(_folder, "missing-" + Guid.NewGuid().ToString("N"));

        var result = Run(missing, null);

        Assert.True(result.Appeared, "The open dialog did not appear.");
        Assert.Equal(Folder(Directory.GetCurrentDirectory()), Folder(result.ShownFolder!));
    }

    [Fact]
    public void Setup_colours_the_type_column_only_and_every_name_in_the_name_colour_with_a_block_on_the_selected_one()
    {
        using var dialog = new OpenDialog();
        Color name = PickerColors.Name(AppLook.DialogScheme.Normal.Background);

        OpenFileDialog.Setup(dialog);

        Assert.True(dialog.Style.ColorTypeOnly);
        Assert.Equal(name, dialog.Style.FilenameForeground);
        Assert.Equal(SelectionColors.OnOwnColor(name, TextStyle.Bold, dimmed: false), dialog.Style.SelectedFilenameAttribute);
    }
}
