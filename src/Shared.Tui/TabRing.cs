using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>
/// Tab and Shift+Tab through a dialog's controls: the content controls in order, then its buttons, wrapping from the last button to the
/// first control and back. A dialog attaches itself in its constructor with <see cref="Attach{TResult}"/>; every dialog that runs must be
/// attached, and the first run of an unattached dialog throws, so that no dialog silently has the broken Tab order.
/// </summary>
/// <remarks>
/// <para>
/// The default focus order of a dialog is not a ring. Its buttons live in a container in the padding that remembers the button focused
/// last there, so Tab into the button row restores that button, not the first (or, from Shift+Tab, the last), and some buttons can be
/// unreachable. A tab group wraps among its own views, so a field in a group never leaves it. The dialog therefore moves the focus
/// itself: <see cref="View.AdvancingFocus"/> is cancelled for <see cref="TabBehavior.TabStop"/> and the next stop of the ring is focused.
/// Other navigation (F6 and the tab groups) is left to Terminal.Gui.
/// </para>
/// <para>
/// The ring is computed at every press, so a control hidden, disabled, or shown again between presses is skipped or included. A stop is
/// a visible, enabled control that can take focus and is not <see cref="TabBehavior.NoStop"/>. A control that has such controls of its own
/// is a container, and the ring descends into it, except a <see cref="SelectorBase"/>: an option selector moves between its items with the
/// arrow keys, so it is one stop, and its own focus restores the item focused last. A control with no such controls is a stop.
/// </para>
/// <para>
/// Left and Right move the focus between the buttons while one of them has the focus, wrapping at either end. A content control that has
/// the focus handles its own Left and Right first, so a field keeps them. Dialogs that are not attached keep Terminal.Gui's behaviour.
/// </para>
/// </remarks>
public static class TabRing
{
    private static readonly ConditionalWeakTable<View, object> Attached = new ();
    private static readonly object Marker = new ();

    /// <summary>
    /// Attaches the dialog to the ring, so that its Tab and Shift+Tab move through its controls as described on <see cref="TabRing"/>.
    /// Attaching a dialog twice does nothing more.
    /// </summary>
    /// <typeparam name="TResult">The result type of the dialog.</typeparam>
    /// <param name="dialog">The dialog, usually <c>this</c> in its constructor. Its buttons may be added before or after this call.</param>
    /// <exception cref="ArgumentNullException"><paramref name="dialog"/> is <c>null</c>.</exception>
    public static void Attach<TResult>(Dialog<TResult> dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        if (IsAttached(dialog))
        {
            return;
        }

        Attached.Add(dialog, Marker);
        dialog.AdvancingFocus += (_, args) => Advance(dialog, args);
        dialog.KeyDown += (_, key) => MoveAlongButtons(dialog, key);
    }

    /// <summary>Gets whether the dialog was attached with <see cref="Attach{TResult}"/>.</summary>
    /// <param name="dialog">The dialog to check.</param>
    /// <returns><see langword="true"/> if the dialog is attached; otherwise <see langword="false"/>.</returns>
    internal static bool IsAttached(View dialog)
    {
        return Attached.TryGetValue(dialog, out _);
    }

    /// <summary>
    /// Installs the check of every dialog that is initialized (run) in this process. A dialog defined in Terminal.Gui itself, such as
    /// <c>MessageBox</c>'s, is not checked, nor one derived from a Terminal.Gui dialog other than <see cref="Dialog"/>, such as a subclass of
    /// <c>OpenDialog</c>: those keep the navigation Terminal.Gui gives them. Any other dialog that is not attached throws, naming its type.
    /// </summary>
    /// <remarks>
    /// The check is installed when this assembly loads, so it applies to the application and to its tests. It chains to a hook that was
    /// set before it, so that another hook keeps running.
    /// </remarks>
    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries", Justification = "Every dialog of the applications must be attached before its first run, and the check has to see each dialog the applications create, so the initializer is the intended mechanism.")]
    internal static void InstallInitializedCheck()
    {
        Action<View>? previous = Dialog.InitializedHook;
        Dialog.InitializedHook = dialog =>
        {
            previous?.Invoke(dialog);
            CheckInitialized(dialog);
        };
    }

    private static void CheckInitialized(View dialog)
    {
        if (IsAttached(dialog) || HasTerminalGuiNavigation(dialog.GetType()))
        {
            return;
        }

        throw new InvalidOperationException($"The dialog {dialog.GetType().FullName} is not attached to the Tab ring. Call TabRing.Attach(this) in its constructor so that Tab and Shift+Tab move through all of its controls.");
    }

    // A dialog defined in Terminal.Gui, or derived from a Terminal.Gui dialog other than Dialog itself (such as OpenDialog), has the
    // navigation Terminal.Gui gives it: FileDialog moves the focus itself before AdvancingFocus is raised, so attaching would do nothing.
    private static bool HasTerminalGuiNavigation(Type type)
    {
        for (Type? t = type; t is not null; t = t.BaseType)
        {
            if (t.Assembly != typeof(Dialog).Assembly)
            {
                continue;
            }

            return t == type || (t != typeof(Dialog) && !(t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Dialog<>)));
        }

        return false;
    }

    private static void Advance<TResult>(Dialog<TResult> dialog, AdvanceFocusEventArgs args)
    {
        if (args.Behavior != TabBehavior.TabStop)
        {
            return;
        }

        List<View> ring = Ring(dialog);
        if (ring.Count == 0)
        {
            return;
        }

        int current = ring.FindIndex(view => view.HasFocus);
        int target = current switch
        {
            < 0 when args.Direction == NavigationDirection.Forward => 0,
            < 0 => ring.Count - 1,
            _ when args.Direction == NavigationDirection.Forward => (current + 1) % ring.Count,
            _ => (current + ring.Count - 1) % ring.Count,
        };

        ring[target].SetFocus();
        args.Cancel = true;
    }

    // Left and Right step through the buttons while one of them has the focus. A content control gets the key first, so a key in a field
    // never gets here while the field has the focus.
    private static void MoveAlongButtons<TResult>(Dialog<TResult> dialog, Key key)
    {
        if ((key != Key.CursorLeft && key != Key.CursorRight) || !dialog.Buttons.Any(button => button.HasFocus))
        {
            return;
        }

        List<Button> buttons = dialog.Buttons.Where(IsCandidate).ToList();
        int current = buttons.FindIndex(button => button.HasFocus);
        if (current < 0)
        {
            return;
        }

        int step = key == Key.CursorRight ? 1 : -1;
        buttons[(current + step + buttons.Count) % buttons.Count].SetFocus();
        key.Handled = true;
    }

    private static List<View> Ring<TResult>(Dialog<TResult> dialog)
    {
        List<View> ring = [];
        AddContentStops(dialog, ring);

        foreach (Button button in dialog.Buttons)
        {
            if (IsCandidate(button))
            {
                ring.Add(button);
            }
        }

        return ring;
    }

    private static void AddContentStops(View container, List<View> ring)
    {
        foreach (View subView in container.SubViews)
        {
            if (!IsCandidate(subView))
            {
                continue;
            }

            if (subView is SelectorBase || !subView.SubViews.Any(IsCandidate))
            {
                ring.Add(subView);
            }
            else
            {
                AddContentStops(subView, ring);
            }
        }
    }

    private static bool IsCandidate(View view)
    {
        return view is { Visible: true, Enabled: true, CanFocus: true } && view.TabStop != TabBehavior.NoStop;
    }
}
