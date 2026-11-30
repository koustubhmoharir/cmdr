using Shared.Tui;
using Terminal.Gui.Input;

namespace Cmdr.Tui;

/// <summary>The kind of the focused list row, as the hints and the command palette tell rows apart.</summary>
internal enum RowKind
{
    /// <summary>No row is focused.</summary>
    None,

    /// <summary>A command row.</summary>
    Command,

    /// <summary>A group row.</summary>
    Group,

    /// <summary>A file row: the opened file or a base file.</summary>
    File,
}

/// <summary>
/// What the hint bar and the command palette depend on, for the focused pane and row. <see cref="MainController"/> computes it once, so
/// that the bar and the palette list the same keys.
/// </summary>
/// <param name="EditMode">The session is in edit mode.</param>
/// <param name="Pane">The pane that has the focus, which is what c acts on.</param>
/// <param name="Row">The kind of the focused list row.</param>
/// <param name="EnterLabel">What Enter does in run mode, "Start" or "Kill" (see <see cref="EnterHint"/>), or null when it does nothing.</param>
/// <param name="EnvScripts">Whether an environment script applies to the focused row (the list) or the shown command (the info and output panes).</param>
/// <param name="CopyLabel">What c copies, as <see cref="CopyHint"/> describes it, such as <c>c Copy command</c>; null when c copies nothing.</param>
/// <param name="Dirty">The session has unsaved changes.</param>
/// <param name="EditsFile">The focused row is a row of the opened file, whose settings Enter edits in edit mode.</param>
internal sealed record ActionState(
    bool EditMode,
    CopyPane Pane,
    RowKind Row,
    string? EnterLabel,
    bool EnvScripts,
    string? CopyLabel,
    bool Dirty,
    bool EditsFile)
{
    /// <summary>The list has the focus.</summary>
    public bool OnList => Pane == CopyPane.List;

    /// <summary>
    /// Edit mode can change the focused row: a group or command row in the list, or the shown command in the info or output pane
    /// (a group header shows no command there).
    /// </summary>
    public bool CanEdit => Pane switch
    {
        CopyPane.List => Row is RowKind.Group or RowKind.Command,
        CopyPane.Details or CopyPane.Output => Row == RowKind.Command,
        _ => false,
    };
}

/// <summary>
/// The hint bar's left and right parts, and the command palette's commands, built from one <see cref="ActionState"/>. Each part of the bar
/// is paired with the palette command it stands for, so a key shows in the bar exactly when the palette lists it. Pure.
/// </summary>
internal static class PaletteCommands
{
    /// <summary>The right part of the hint bar: the palette's key and the quit key, which stay at the right edge.</summary>
    public static Hint HintRight { get; } = KeyHints.Concat(
        KeyHints.Plain(KeyHints.Separator),
        KeyHints.Join(CommandPalette.Hint, KeyHints.Bound(Key.Q.WithCtrl, "^Q Quit")));

    private static readonly Hint SaveHint = KeyHints.Bound(Key.S.WithCtrl, "^S Save");
    private static readonly Hint MaxHint = KeyHints.Bound((Key)'+', "+ Max");
    private static readonly Hint ToEditHint = KeyHints.Bound(Key.E.WithCtrl, "^E Edit");
    private static readonly Hint ToRunHint = KeyHints.Bound(Key.E.WithCtrl, "^E Run");
    private static readonly Hint EditFileHint = KeyHints.Bound(Key.F4, "F4 Edit config");
    private static readonly Hint NewCommandHint = KeyHints.Bound(Key.N.WithCtrl, "^N Command");
    private static readonly Hint NewGroupHint = KeyHints.Bound(Key.G.WithCtrl, "^G Group");
    private static readonly Hint MoveHint = KeyHints.Concat(
        KeyHints.Bound(Key.CursorUp.WithAlt, "Alt+↑"),
        KeyHints.Bound(Key.CursorDown.WithAlt, "↓"),
        KeyHints.Plain(" Move"));
    private static readonly Hint FoldHint = KeyHints.Bound(Key.Z, "z Fold");
    private static readonly Hint LogHint = KeyHints.Bound(Key.L.WithCtrl, "^L Log");

    // A part of the bar: its hint and the palette commands it stands for (more than one for Move).
    private sealed record Part(Hint Hint, IReadOnlyList<PaletteCommand> Commands);

    private static Part Single(Hint hint, PaletteCommand command) => new(hint, [command]);

    private static readonly Part SavePart = Single(SaveHint, new PaletteCommand("Save", Key.S.WithCtrl, "^S"));
    private static readonly Part MaxPart = Single(MaxHint, new PaletteCommand("Maximize output", (Key)'+', "+"));
    private static readonly Part ToEditPart = Single(ToEditHint, new PaletteCommand("Edit mode", Key.E.WithCtrl, "^E"));
    private static readonly Part ToRunPart = Single(ToRunHint, new PaletteCommand("Run mode", Key.E.WithCtrl, "^E"));
    private static readonly Part EditFilePart = Single(EditFileHint, new PaletteCommand("Edit config", Key.F4, "F4"));

    // The commands with no hint: the search and the focus keys, and Quit (its key is in the right part too).
    private static readonly PaletteCommand FindCommand = new("Find", (Key)'/', "/");
    private static readonly PaletteCommand FindNextCommand = new("Find next", Key.F3, "F3");
    private static readonly PaletteCommand FindPreviousCommand = new("Find previous", Key.F3.WithShift, "⇧F3");
    private static readonly PaletteCommand NextPaneCommand = new("Next pane", Key.Tab, "Tab");
    private static readonly PaletteCommand PreviousPaneCommand = new("Previous pane", Key.Tab.WithShift, "⇧Tab");
    private static readonly PaletteCommand QuitCommand = new("Quit", Key.Q.WithCtrl, "^Q");
    private static readonly IReadOnlyList<PaletteCommand> Tail =
    [
        FindCommand,
        FindNextCommand,
        FindPreviousCommand,
        NextPaneCommand,
        PreviousPaneCommand,
        QuitCommand,
    ];

    /// <summary>
    /// The left part of the hint bar for the state: the run or the edit parts, joined by the separator. The text is the one the bar
    /// has always shown; the search field's keys replace it while the field has the focus (see <see cref="SearchHint"/>).
    /// </summary>
    public static Hint HintLeft(ActionState state) =>
        KeyHints.Join(Parts(state).Select(part => part.Hint).ToArray());

    /// <summary>The commands of the palette for the state, in the order the bar shows them, then the commands with no hint.</summary>
    public static IReadOnlyList<PaletteCommand> Build(ActionState state)
    {
        var commands = new List<PaletteCommand>();
        foreach (Part part in Parts(state))
        {
            commands.AddRange(part.Commands);
        }

        commands.AddRange(Tail);
        return commands;
    }

    /// <summary>
    /// The palette while the search field has the focus: only the mode-wide commands. The keys of the panes would type into the field, so
    /// they are not listed.
    /// </summary>
    /// <param name="editMode">The session is in edit mode.</param>
    /// <param name="dirty">The session has unsaved changes.</param>
    public static IReadOnlyList<PaletteCommand> ForSearchField(bool editMode, bool dirty)
    {
        var commands = new List<PaletteCommand>();
        if (dirty)
        {
            commands.Add(SavePart.Commands[0]);
        }

        commands.Add((editMode ? ToRunPart : ToEditPart).Commands[0]);
        commands.Add(EditFilePart.Commands[0]);
        commands.Add(FindNextCommand);
        commands.Add(FindPreviousCommand);
        commands.Add(QuitCommand);
        return commands;
    }

    private static IReadOnlyList<Part> Parts(ActionState state) => state.EditMode ? EditParts(state) : RunParts(state);

    private static List<Part> RunParts(ActionState state)
    {
        var parts = new List<Part>();
        if (state.EnterLabel is { } label)
        {
            parts.Add(Single(KeyHints.Bound(Key.Enter, "Enter " + label), new PaletteCommand(label, Key.Enter, "Enter")));
        }

        parts.AddRange(CommandKeyParts(state));

        // The copy label is CopyHint's text, which starts with its key ("c ").
        if (state.CopyLabel is { } copy)
        {
            parts.Add(Single(KeyHints.Bound(Key.C, copy), new PaletteCommand(copy[2..], Key.C, "c")));
        }

        if (state.Dirty)
        {
            parts.Add(SavePart);
        }

        parts.Add(MaxPart);
        parts.Add(ToEditPart);
        parts.Add(EditFilePart);
        return parts;
    }

    /// <summary>
    /// The command keys of the focused pane, in the order the bar shows them, with none when the pane acts on no command. The list on a
    /// command row has Ctrl+C, F5, Space, Ctrl+A, Ctrl+L and Del; on a group row Ctrl+C, F5, Ctrl+A, Del and z. The info and output
    /// panes on a shown command have Ctrl+C, F5, Ctrl+L and Del. Ctrl+R (run the environment scripts again) comes last, when
    /// <see cref="ActionState.EnvScripts"/> is set.
    /// </summary>
    private static List<Part> CommandKeyParts(ActionState state)
    {
        var parts = new List<Part>();
        bool listCommand = state.OnList && state.Row == RowKind.Command;
        bool listGroup = state.OnList && state.Row == RowKind.Group;
        bool shownCommand = state.Pane is CopyPane.Details or CopyPane.Output && state.Row == RowKind.Command;
        if (!listCommand && !listGroup && !shownCommand)
        {
            return parts;
        }

        parts.Add(Single(KeyHints.Bound(Key.C.WithCtrl, "^C Stop"), new PaletteCommand("Stop", Key.C.WithCtrl, "^C")));
        parts.Add(Single(KeyHints.Bound(Key.F5, "F5 Restart"), new PaletteCommand("Restart", Key.F5, "F5")));
        if (listCommand)
        {
            parts.Add(Single(KeyHints.Bound(Key.Space, "Space Mark"), new PaletteCommand("Mark", Key.Space, "Space")));
        }

        if (listCommand || listGroup)
        {
            parts.Add(Single(KeyHints.Bound(Key.A.WithCtrl, "^A All"), new PaletteCommand("Mark all", Key.A.WithCtrl, "^A")));
        }

        if (listCommand || shownCommand)
        {
            parts.Add(Single(LogHint, new PaletteCommand("Toggle log", Key.L.WithCtrl, "^L")));
        }

        parts.Add(Single(KeyHints.Bound(Key.Delete, "Del Clear"), new PaletteCommand("Clear output", Key.Delete, "Del")));
        if (listGroup)
        {
            parts.Add(Single(FoldHint, new PaletteCommand("Toggle fold", Key.Z, "z")));
        }

        if (state.EnvScripts)
        {
            parts.Add(Single(
                KeyHints.Bound(Key.R.WithCtrl, "^R Env"),
                new PaletteCommand("Run environment scripts again", Key.R.WithCtrl, "^R")));
        }

        return parts;
    }

    private static List<Part> EditParts(ActionState state)
    {
        bool onList = state.OnList;
        bool canEdit = state.CanEdit;
        bool editsFile = onList && state.EditsFile;
        var parts = new List<Part>();

        if (canEdit || editsFile)
        {
            parts.Add(Single(KeyHints.Bound(Key.Enter, "Enter Edit"), new PaletteCommand("Edit", Key.Enter, "Enter")));
        }

        if (onList)
        {
            parts.Add(Single(NewCommandHint, new PaletteCommand("New command", Key.N.WithCtrl, "^N")));
            parts.Add(Single(NewGroupHint, new PaletteCommand("New group", Key.G.WithCtrl, "^G")));
        }

        if (canEdit)
        {
            parts.Add(Single(KeyHints.Bound(Key.Delete, "Del Delete"), new PaletteCommand("Delete", Key.Delete, "Del")));
        }

        if (onList && canEdit)
        {
            parts.Add(new Part(
                MoveHint,
                [
                    new PaletteCommand("Move up", Key.CursorUp.WithAlt, "Alt+↑"),
                    new PaletteCommand("Move down", Key.CursorDown.WithAlt, "Alt+↓"),
                ]));
        }

        // Only on a group row, as the bar has always shown it.
        if (onList && state.Row == RowKind.Group)
        {
            parts.Add(Single(FoldHint, new PaletteCommand("Toggle fold", Key.Z, "z")));
        }

        if (state.CopyLabel is { } copy)
        {
            parts.Add(Single(KeyHints.Bound(Key.C, copy), new PaletteCommand(copy[2..], Key.C, "c")));
        }

        parts.Add(SavePart);
        parts.Add(ToRunPart);
        parts.Add(EditFilePart);
        return parts;
    }
}
