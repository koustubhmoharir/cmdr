namespace Shared.Tui;

/// <summary>
/// The rows of the command palette, as pure data: the commands that match the text typed in the filter, each with its label laid out at the list's
/// width. No user interface is involved, so the rules are tested without one.
/// </summary>
internal static class CommandPaletteRows
{
    /// <summary>The columns of at least this width kept between a command's name and its key text.</summary>
    internal const int MinGap = 2;

    /// <summary>
    /// The rows whose command matches the filter, in the commands' order. The filter is split on whitespace, and a command matches when every word
    /// occurs in its name followed by a space and its key text, ignoring case. An empty or blank filter gives every command.
    /// </summary>
    /// <param name="commands">The commands, in the order they are shown.</param>
    /// <param name="filter">The text typed in the filter field.</param>
    /// <param name="width">The width of the list in columns, which the labels fill.</param>
    /// <remarks>
    /// A heading row (item -1) comes before the first matching command of each section (see <see cref="PaletteCommand.Section"/>), so a section
    /// with no match has none. The filter does not match the headings.
    /// </remarks>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    internal static IReadOnlyList<FilterRow> Rows(IReadOnlyList<PaletteCommand> commands, string filter, int width)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(filter);

        string[] words = filter.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var matches = commands
            .Select((command, index) => (command, index))
            .Where(pair => Matches(pair.command, words))
            .Select(pair =>
            {
                string label = Label(pair.command, width);
                return new FilterRow(pair.index, label)
                {
                    Preview = pair.command.Preview,
                    Foreground = pair.command.Faint ? PickerColors.Directory : null,
                    Shortcut = TextWidth.Columns(pair.command.KeyText) > width ? label : pair.command.KeyText,
                };
            });

        var rows = new List<FilterRow>();
        string? section = null;
        foreach (FilterRow row in matches)
        {
            if (commands[row.Item].Section is { } next && next != section)
            {
                section = next;
                rows.Add(new FilterRow(-1, next) { IsHeading = true });
            }

            rows.Add(row);
        }

        return rows;
    }

    internal static IReadOnlyList<FilterRow> GroupedRows(IReadOnlyList<PaletteCommand>[] groups, string filter, int width)
    {
        var result = new List<FilterRow>();
        int offset = 0;
        foreach (var group in groups)
        {
            var rows = Rows(group, filter, width);
            if (rows.Count > 0)
            {
                if (result.Count > 0) result.Add(new FilterRow(-1, new string('─', Math.Max(0, width))));
                result.AddRange(rows.Select(row => row with { Item = row.Item + offset }));
            }
            offset += group.Count;
        }
        return result;
    }

    /// <summary>
    /// The label of a command at a width: its name at the left, its key text right-aligned so that the label is exactly <paramref name="width"/>
    /// columns, with at least <see cref="MinGap"/> columns between them. When the width is too narrow the name is cut (see
    /// <see cref="TextWidth.Truncate"/>) to leave room for the gap and the key; when the key alone does not fit, the key is cut to the width and
    /// shown right-aligned, without the name. A width that is not positive gives the empty label.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="width">The width of the label in columns.</param>
    internal static string Label(PaletteCommand command, int width)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (width <= 0)
        {
            return string.Empty;
        }

        int keyColumns = TextWidth.Columns(command.KeyText);
        if (keyColumns > width)
        {
            return TextWidth.FitRight(command.KeyText, width);
        }

        // The name gets what the key and the gap leave. With no room for it the label is the key alone, right-aligned.
        int nameRoom = Math.Max(0, width - keyColumns - MinGap);
        string name = command.Cut is { } cut ? cut(command.Name, nameRoom) : TextWidth.Truncate(command.Name, nameRoom);
        int nameColumns = TextWidth.Columns(name);
        return name + new string(' ', width - nameColumns - keyColumns) + command.KeyText;
    }

    // Whether every word occurs in the command's name and key text, the two joined by a space.
    private static bool Matches(PaletteCommand command, IReadOnlyList<string> words)
    {
        string text = command.Name + " " + command.KeyText;
        return words.All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));
    }
}
