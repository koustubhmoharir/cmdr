using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;

namespace Mdedit.Tui;

/// <summary>
/// Loads the Markdown files that the viewer opens, and asks the questions of a new file and of a missing path. The viewer of a document
/// is the editor's own window.
/// </summary>
internal static class MdeditHost
{
    /// <summary>
    /// Loads a file: the file, or the message to show when it does not load.
    /// </summary>
    /// <param name="path">The file to load.</param>
    public static (OpenedFile? Value, string? Error) TryLoad(string path)
    {
        try
        {
            return (Load(path), null);
        }
        catch (TextFileException ex)
        {
            return (null, Describe(ex));
        }
    }

    /// <summary>The question for a path that does not exist: "Create &lt;name&gt;?" with Create as the default. True for Create.</summary>
    /// <param name="app">The running application.</param>
    /// <param name="path">The path of the file to create.</param>
    internal static bool AskNewFile(IApplication app, string path) =>
        Confirm.Choose(app, "New file", $"Create {System.IO.Path.GetFileName(path)}?", "Create", "Cancel") == 0;

    /// <summary>
    /// True when the path names neither a file nor a folder. The editor factory asks the new-file question for it instead of opening the viewer.
    /// </summary>
    /// <param name="path">The path of the document.</param>
    internal static bool Missing(string path)
    {
        string full = System.IO.Path.GetFullPath(path);
        return !File.Exists(full) && !Directory.Exists(full);
    }

    /// <summary>
    /// The display choices of a run that starts in <paramref name="mode"/>: read mode is on for no flag, and off for <c>-e</c> and <c>-s</c>
    /// (so the next window of the run opens in the editable view, as it does after the user leaves read mode).
    /// </summary>
    /// <param name="mode">The mode the run starts in.</param>
    internal static DisplayOptions StartDisplay(StartMode mode) => new() { ReadMode = mode == StartMode.Read };

    /// <summary>
    /// Reads and decodes a file. A missing file, a folder and a file that is not valid UTF-8 (or cannot be read) are reported with a
    /// message that names the problem and the path.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <exception cref="TextFileException">The file does not exist, is a folder, cannot be read, or does not decode.</exception>
    internal static OpenedFile Load(string path)
    {
        string full = System.IO.Path.GetFullPath(path);
        if (Directory.Exists(full))
        {
            throw new TextFileException("is a directory") { Path = full };
        }

        if (!File.Exists(full))
        {
            throw new TextFileException("the file does not exist") { Path = full };
        }

        return new OpenedFile(path, TextFile.Open(path, (bytes, fullPath) => SourceText.Decode(bytes, fullPath)));
    }

    /// <summary>
    /// The message for a load error, without a program name: <c>path:line:col: message</c> when the error has a position,
    /// <c>path: message</c> when it has a file only, and the message alone otherwise.
    /// </summary>
    /// <param name="ex">The error.</param>
    internal static string Describe(TextFileException ex)
    {
        if (ex.Path is null)
        {
            return ex.Message;
        }

        if (ex.Line is int line)
        {
            string position = ex.Column is int column ? $"{line}:{column}" : $"{line}";
            return $"{ex.Path}:{position}: {ex.Message}";
        }

        return $"{ex.Path}: {ex.Message}";
    }
}
