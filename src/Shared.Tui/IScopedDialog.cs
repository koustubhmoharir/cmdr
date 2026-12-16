namespace Shared.Tui;

/// <summary>
/// Marks a dialog (any <see cref="Terminal.Gui.Views.Runnable"/> subclass: Dialog, Dialog&lt;T&gt;, Window…) that can be shown in a
/// <see cref="DialogScope"/>. The dialog must override <c>RequestStop</c> and route it through the scope:
/// <code>
/// public override void RequestStop() { if (!DialogScope.Stop(this)) base.RequestStop(); }
/// </code>
/// It never calls <c>app.RequestStop(this)</c> itself, and calls <c>RequestStop()</c> to finish (Enter, an accepting button, Esc).
/// A dialog that is not hosted in a scope falls through to the normal application-modal stop.
/// </summary>
public interface IScopedDialog
{
}
