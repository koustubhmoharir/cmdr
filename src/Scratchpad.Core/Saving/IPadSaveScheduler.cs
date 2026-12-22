namespace Scratchpad.Core.Saving;

/// <summary>Where a <see cref="PadSaver"/> runs its file work and its timers. A test replaces it to decide the order of events.</summary>
/// <remarks>All members but the work given to <see cref="Run"/> are used on the thread that owns the saver, the UI thread.</remarks>
public interface IPadSaveScheduler
{
    /// <summary>The time that has passed since any fixed moment.</summary>
    TimeSpan Now { get; }

    /// <summary>Runs work in the background. The work does not throw.</summary>
    void Run(Action work);

    /// <summary>Runs an action on the owner's thread; called from the background.</summary>
    void Post(Action action);

    /// <summary>Runs an action once after a delay on the owner's thread, and returns a function that cancels it.</summary>
    Action After(TimeSpan delay, Action action);
}
