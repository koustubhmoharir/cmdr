using Csvedit.Core.Document;

namespace Csvedit.Tui;

/// <summary>
/// A CSV file opened for the grid: its full path, and the guess of its layout (see <see cref="LayoutGuess"/>). A file that does not exist yet
/// (<paramref name="IsNew"/>) opens as an unsaved document; <paramref name="OnFirstSave"/> runs once, after its first successful save.
/// </summary>
/// <param name="Path">The file's full path.</param>
/// <param name="Guess">The guessed layout. Its <see cref="LayoutGuessResult.Layout"/> is set, since a file that cannot be read as CSV is not opened.</param>
/// <param name="IsNew">Whether the file does not exist yet, and is written by the first save.</param>
/// <param name="OnFirstSave">What follows the first successful save of a new file (recording it in the recent list), or null.</param>
public sealed record OpenedCsv(string Path, LayoutGuessResult Guess, bool IsNew = false, Action? OnFirstSave = null);
