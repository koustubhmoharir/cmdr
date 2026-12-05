namespace Dbx.Core.Execution;

/// <summary>Runs an action once when disposed. Used to remove event subscriptions.</summary>
internal sealed class ActionDisposable : IDisposable
{
    /// <summary>A subscription that does nothing when disposed.</summary>
    public static readonly IDisposable Nothing = new ActionDisposable(() => { });

    private Action? _action;

    /// <summary>Creates the disposable.</summary>
    /// <param name="action">The action to run on disposal.</param>
    public ActionDisposable(Action action)
    {
        _action = action;
    }

    /// <summary>Runs the action, at most once.</summary>
    public void Dispose()
    {
        Action? action = Interlocked.Exchange(ref _action, null);
        action?.Invoke();
    }
}
