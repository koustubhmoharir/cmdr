using Mdedit.Tui;
using Scratchpad.Core.Canvas;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Scratchpad.Tui;

/// <summary>
/// Replace (see <see cref="ReplaceKey"/>, as in mdedit): the questions of <see cref="TextAreaReplace"/> over the matches of the search
/// of the canvas. The questions are in the tab's scope, and nothing is written when the pad changed while they were open.
/// </summary>
internal sealed partial class PadWindow
{
    /// <summary>Ctrl+R: replaces the next match, or all of them, as mdedit does.</summary>
    internal static readonly Key ReplaceKey = Key.R.WithCtrl;

    /// <summary>Asks what to replace and with what, for the matches of the search, and replaces them.</summary>
    private void Replace()
    {
        CommitCaption();

        // As mdedit: the bar opens with the last query, and the query of an open bar is kept.
        bool wasOpen = _search.IsOpen;
        SearchQuery query = _search.Bar.Query;
        _search.Open(focusBar: false);
        if (wasOpen)
        {
            _search.RestoreQuery(query);
        }

        SearchPattern? pattern = _search.Pattern;
        SearchMatch[] matches = [.. _search.Matches.Select(range => new SearchMatch(range.Start, range.End - range.Start))];
        var before = _editor.Pad;
        TextAreaReplace.Ask(Ui, this, _search.Bar, pattern, matches, (choice, replacement) =>
        {
            // The matches are those of the pad the questions were asked about.
            if (!ReferenceEquals(_editor.Pad, before))
            {
                ShowMessage(MainWindow.ChangedUnderDialog, error: true);
                return;
            }

            // The pattern is not null: Ask does nothing without one.
            ShowReplaced(choice == 0 ? _editor.ReplaceNext(pattern!, replacement) : _editor.ReplaceAll(pattern!, replacement));
        });
    }

    // The message of a replacement: what was replaced, and why a match was left.
    private void ShowReplaced(PadReplaceResult result)
    {
        if (result.TooLarge)
        {
            ShowMessage(TooLargeForPad, error: true);
            return;
        }

        if (result.Refusal is null)
        {
            ShowMessage(result.Replaced == 1 ? "Replaced 1 match" : $"Replaced {result.Replaced} matches", error: false);
            return;
        }

        ShowMessage(result.Replaced == 0
            ? result.Refusal
            : $"Replaced {result.Replaced} of {result.Matches} matches: {result.Refusal}", error: true);
    }
}
