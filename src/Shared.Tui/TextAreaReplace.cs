using System.Text;
using Shared.Core;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;

namespace Shared.Tui;

/// <summary>Replace the next or all matches of a search in a text area.</summary>
public static class TextAreaReplace
{
    /// <summary>Prompts for a replacement using the query currently shown in the search bar.</summary>
    public static void Run(IApplication app, View from, TextArea area, SearchBar bar,
        SearchPattern? pattern, IReadOnlyList<SearchMatch> matches)
    {
        if (pattern is null)
        {
            bar.SetStatus(bar.Query.Text.Length == 0 ? "Enter a search term first" : TextAreaSearch.InvalidPattern);
            bar.FocusField(true);
            return;
        }
        if (pattern.TimedOut || matches.Count == 0)
        {
            bar.SetStatus(pattern.TimedOut ? TextAreaSearch.TimedOut : TextAreaSearch.NoMatches);
            return;
        }
        Confirm.Choose(app, from, "Replace", matches.Count == 1 ? "Replace 1 match?" : $"Replace in {matches.Count} matches?", ["Replace next", "Replace all", "Cancel"], choice =>
        {
            if (choice is not (0 or 1)) return;
            TextInputDialog.Ask(app, from, "Replace with", string.Empty, replacement =>
            {
                if (replacement is null) return;
                Apply(area, matches, choice.Value, replacement.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", area.LineBreak));
            });
        });
    }

    private static void Apply(TextArea area, IReadOnlyList<SearchMatch> matches, int choice, string replacement)
    {
        if (choice == 0)
        {
            int origin = area.HasSelection ? area.SelectionStart : area.CaretOffset;
            SearchMatch match = matches.FirstOrDefault(m => m.Start >= origin, matches[0]);
            area.Document!.Replace(match.Start, match.Length, replacement);
            area.CaretOffset = match.Start + replacement.Length;
        }
        else
        {
            string text = area.Text;
            var result = new StringBuilder(text.Length);
            int offset = 0;
            foreach (SearchMatch match in matches)
            {
                result.Append(text, offset, match.Start - offset);
                result.Append(replacement);
                offset = match.End;
            }
            result.Append(text, offset, text.Length - offset);
            area.Document!.Replace(0, text.Length, result.ToString());
        }
        area.SetFocus();
    }
}
