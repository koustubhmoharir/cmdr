using Csvedit.Core.Document;

namespace Csvedit.Tui;

/// <summary>A CSV file opened for the grid: its full path, and the guess of its layout (see <see cref="LayoutGuess"/>).</summary>
/// <param name="Path">The file's full path.</param>
/// <param name="Guess">The guessed layout. Its <see cref="LayoutGuessResult.Layout"/> is set, since a file that cannot be read as CSV is not opened.</param>
public sealed record OpenedCsv(string Path, LayoutGuessResult Guess);
