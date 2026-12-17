using System.Reflection;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>
/// Sends the copies and cuts of a <see cref="TextField"/> to the terminal as OSC 52, as <see cref="TextArea"/> does. Terminal.Gui copies only to the
/// application clipboard, and the system clipboard is reached only through the terminal's own sequence.
/// </summary>
public static class TextFieldCopy
{
    // The view base keeps the handler of each command in this private field. It is read by reflection, because no public API gives the handlers back.
    private const string CommandImplementationsFieldName = "_commandImplementations";

    /// <summary>
    /// Wraps the field's handlers for <see cref="Command.Copy"/> and <see cref="Command.Cut"/>, so that the selected text is also sent to the terminal
    /// when the handler ran. The text is read before the handler runs, because a cut removes it. A cut in a read-only field is not sent: the handler
    /// neither removes nor copies the text there, so sending it would put on the system clipboard what the application clipboard lacks. Text over
    /// <see cref="Osc52.MaxBytes"/> is not sent.
    /// </summary>
    /// <param name="field">The field whose copies and cuts are sent.</param>
    /// <param name="writeRaw">Writes a raw control sequence to the terminal. When null, the application driver's <c>WriteRaw</c> is used. A test sets it to read what would be written.</param>
    /// <exception cref="InvalidOperationException">The field has no handler for copy or cut, or the view base has changed.</exception>
    public static void SendToTerminal(TextField field, Action<string>? writeRaw = null)
    {
        ArgumentNullException.ThrowIfNull(field);
        Wrap(field, Command.Copy, writeRaw);
        Wrap(field, Command.Cut, writeRaw);
    }

    /// <summary>
    /// Reads the handler that a view has registered for a command. The field name is read by reflection, and a missing field or handler is a broken build,
    /// so it throws rather than losing the copy silently.
    /// </summary>
    /// <param name="view">The view whose handler is read.</param>
    /// <param name="command">The command.</param>
    /// <returns>The handler that the view has registered for the command.</returns>
    /// <exception cref="InvalidOperationException">The field or the handler cannot be found.</exception>
    internal static View.CommandImplementation GetRegisteredCommand(View view, Command command)
    {
        Dictionary<Command, View.CommandImplementation> implementations = CommandImplementations(view);
        return implementations.TryGetValue(command, out View.CommandImplementation? implementation)
            ? implementation
            : throw new InvalidOperationException($"{view.GetType().Name} has no handler for {command}, so its copies cannot be sent to the terminal.");
    }

    /// <summary>The command handlers of a view, which the view base keeps and which can be replaced like <c>AddCommand</c> does.</summary>
    /// <param name="view">The view.</param>
    /// <exception cref="InvalidOperationException">The field or the dictionary cannot be found.</exception>
    private static Dictionary<Command, View.CommandImplementation> CommandImplementations(View view)
    {
        FieldInfo field = typeof(View).GetField(CommandImplementationsFieldName, BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"Terminal.Gui no longer has the field '{CommandImplementationsFieldName}' of the view base.");
        return field.GetValue(view) as Dictionary<Command, View.CommandImplementation>
            ?? throw new InvalidOperationException($"The field '{CommandImplementationsFieldName}' of the view base is not a command dictionary.");
    }

    // Replaces the field's handler for the command with one that runs the original and then sends the text it read before, as TextArea does.
    private static void Wrap(TextField field, Command command, Action<string>? writeRaw)
    {
        View.CommandImplementation original = GetRegisteredCommand(field, command);
        CommandImplementations(field)[command] = ctx =>
        {
            string text = command == Command.Cut && field.ReadOnly ? string.Empty : field.SelectedText ?? string.Empty;
            bool? result = original(ctx);
            if (result == true && text.Length > 0)
            {
                WriteOsc52(field, text, writeRaw);
            }

            return result;
        };
    }

    // Sends the text as OSC 52 through the writer, or else the driver of the field. Text over the limit is not sent.
    private static void WriteOsc52(TextField field, string text, Action<string>? writeRaw)
    {
        if (!Osc52.Fits(text)) return;
        Action<string> write = writeRaw ?? (sequence => field.App?.Driver?.WriteRaw(sequence));
        write(Osc52.Build(text));
    }
}
