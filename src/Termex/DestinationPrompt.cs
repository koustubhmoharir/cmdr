using Shared.Tui.Files;

namespace Termex;

/// <summary>The path question of the browser: its title, folder, buttons, the answer it starts with, and the answer that the user gives, or null when cancelled.</summary>
internal delegate void PathQuestion(string title, string folder, string[] buttons, BrowserPathDialog.Answer initial, Action<BrowserPathDialog.Answer?> done);

/// <summary>
/// The question that a copy or a move asks for its destination folder. The browser above a folder and the archive tab ask it the same way: a refused
/// answer is shown, and the question comes back with the answer it had.
/// </summary>
internal static class DestinationPrompt
{
    /// <summary>
    /// Asks for the folder that the entries go to, until the answer is an existing folder, or a folder that the create option makes. The answer is
    /// resolved against the folder asked from, as the browser's paths are.
    /// </summary>
    /// <param name="ask">Shows the path question.</param>
    /// <param name="showError">Shows a refusal, and calls the continuation once it is dismissed.</param>
    /// <param name="title">The title of the question, such as "Copy to".</param>
    /// <param name="folder">The folder the question starts in, which relative answers are resolved against.</param>
    /// <param name="chosen">Gets the folder that was chosen, and whether to create its missing parents.</param>
    internal static void Ask(PathQuestion ask, Action<string, Action> showError, string title, string folder, Action<string, bool> chosen) =>
        AskUntil(ask, showError, title, folder, ["_OK"], new BrowserPathDialog.Answer(folder, 0), given =>
        {
            string? resolved = string.IsNullOrWhiteSpace(given.Text) ? null : TypedPath.Resolve(given.Text, folder);
            if (resolved is null || File.Exists(resolved) || (!given.CreateParents && !Directory.Exists(resolved)))
                return $"'{given.Text}' is not an existing folder.";
            chosen(resolved, given.CreateParents);
            return null;
        });

    /// <summary>
    /// Asks a path question until the attempt accepts the answer. A refused answer is shown, and the question is asked again with it, so that the
    /// user can correct it. Cancelling the question ends it.
    /// </summary>
    /// <param name="ask">Shows the path question.</param>
    /// <param name="showError">Shows a refusal, and calls the continuation once it is dismissed.</param>
    /// <param name="title">The title of the question.</param>
    /// <param name="folder">The folder the question starts in.</param>
    /// <param name="buttons">The buttons of the question.</param>
    /// <param name="initial">The answer the question starts with.</param>
    /// <param name="attempt">Checks an answer: null accepts it, else the reason it is refused.</param>
    internal static void AskUntil(
        PathQuestion ask,
        Action<string, Action> showError,
        string title,
        string folder,
        string[] buttons,
        BrowserPathDialog.Answer initial,
        Func<BrowserPathDialog.Answer, string?> attempt)
    {
        ask(title, folder, buttons, initial, answer =>
        {
            if (answer is not { } given) return;
            string? refusal = attempt(given);
            if (refusal is not null)
                showError(refusal, () => AskUntil(ask, showError, title, folder, buttons, given, attempt));
        });
    }
}
