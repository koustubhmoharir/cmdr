using Shared.Core;

namespace Shared.Tui.Files;

/// <summary>
/// The folders a file list has shown, as two stacks: the folders Back goes to, and the folders Forward goes to. Paths are compared with
/// <see cref="PathComparison.Comparer"/>, ignoring a trailing separator. The class does nothing on its own: the list calls
/// <see cref="Visit"/> when it leaves a folder by navigating, and <see cref="MoveBack"/> or <see cref="MoveForward"/> when it goes back or
/// forward, so a request that never shows a folder leaves the stacks as they were.
/// </summary>
public sealed class FolderHistory
{
    // The top of each stack is the last element.
    private readonly List<string> _back = [];
    private readonly List<string> _forward = [];

    /// <summary>The folder Back goes to, or null when there is none.</summary>
    public string? PeekBack => _back.Count > 0 ? _back[^1] : null;

    /// <summary>The folder Forward goes to, or null when there is none.</summary>
    public string? PeekForward => _forward.Count > 0 ? _forward[^1] : null;

    /// <summary>
    /// Records that a navigation left <paramref name="from"/>: it is pushed on the Back stack unless it is the folder on top already, and the
    /// Forward stack is cleared.
    /// </summary>
    /// <param name="from">The folder that was left.</param>
    public void Visit(string from)
    {
        ArgumentNullException.ThrowIfNull(from);

        _forward.Clear();
        Push(_back, from);
    }

    /// <summary>
    /// Goes back: pops the folder Back goes to, and pushes <paramref name="current"/> on the Forward stack. Returns the folder that was popped,
    /// or null, with no change, when the Back stack is empty.
    /// </summary>
    /// <param name="current">The folder being left.</param>
    public string? MoveBack(string current)
    {
        ArgumentNullException.ThrowIfNull(current);

        if (_back.Count == 0)
        {
            return null;
        }

        string target = _back[^1];
        _back.RemoveAt(_back.Count - 1);
        Push(_forward, current);
        return target;
    }

    /// <summary>
    /// Goes forward: pops the folder Forward goes to, and pushes <paramref name="current"/> on the Back stack. Returns the folder that was
    /// popped, or null, with no change, when the Forward stack is empty.
    /// </summary>
    /// <param name="current">The folder being left.</param>
    public string? MoveForward(string current)
    {
        ArgumentNullException.ThrowIfNull(current);

        if (_forward.Count == 0)
        {
            return null;
        }

        string target = _forward[^1];
        _forward.RemoveAt(_forward.Count - 1);
        Push(_back, current);
        return target;
    }

    /// <summary>Forgets the folder Back goes to, because it can no longer be shown.</summary>
    public void DropBack() => Drop(_back);

    /// <summary>Forgets the folder Forward goes to, because it can no longer be shown.</summary>
    public void DropForward() => Drop(_forward);

    private static void Drop(List<string> stack)
    {
        if (stack.Count > 0)
        {
            stack.RemoveAt(stack.Count - 1);
        }
    }

    private static void Push(List<string> stack, string folder)
    {
        if (stack.Count > 0 && Same(stack[^1], folder))
        {
            return;
        }

        stack.Add(folder);
    }

    private static bool Same(string a, string b) =>
        PathComparison.Comparer.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b));
}
