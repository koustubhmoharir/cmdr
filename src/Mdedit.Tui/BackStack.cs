namespace Mdedit.Tui;

/// <summary>
/// The places of the run's history of followed file links: a back list, most recent last, and a forward list of the places that Back left, most
/// recent last. The host owns one history for a run of documents. A followed link pushes the place it leaves on the back list and clears the
/// forward list; Back moves the top of the back list to the forward list, and Forward moves the top of the forward list to the back list. Ctrl+O and
/// the picker clear both, since they start a new run of links. Not thread-safe; it is used on the application's thread only.
/// </summary>
internal sealed class BackStack
{
    private readonly List<BackEntry> _back = [];
    private readonly List<BackEntry> _forward = [];

    /// <summary>The number of places on the back list.</summary>
    public int Count => _back.Count;

    /// <summary>The number of places on the forward list.</summary>
    public int ForwardCount => _forward.Count;

    /// <summary>
    /// Puts the place that a followed link leaves on top of the back list, and clears the forward list: a new link ends the forward history.
    /// </summary>
    /// <param name="entry">The place.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <c>null</c>.</exception>
    public void Push(BackEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _back.Add(entry);
        _forward.Clear();
    }

    /// <summary>
    /// Puts the place that Forward leaves on top of the back list, without clearing the forward list: Forward has just taken the forward list's top.
    /// </summary>
    /// <param name="entry">The place.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <c>null</c>.</exception>
    public void PushBack(BackEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _back.Add(entry);
    }

    /// <summary>
    /// Puts the place that Back leaves on top of the forward list. Back has just taken the back list's top, so the forward list is not cleared.
    /// </summary>
    /// <param name="entry">The place.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <c>null</c>.</exception>
    public void PushForward(BackEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _forward.Add(entry);
    }

    /// <summary>The place on top of the back list, without removing it, or null when the list is empty.</summary>
    public BackEntry? Peek() => Top(_back);

    /// <summary>The place on top of the forward list, without removing it, or null when the list is empty.</summary>
    public BackEntry? PeekForward() => Top(_forward);

    /// <summary>Removes the place on top of the back list and returns it, or null when the list is empty.</summary>
    public BackEntry? Pop() => RemoveTop(_back);

    /// <summary>Removes the place on top of the forward list and returns it, or null when the list is empty.</summary>
    public BackEntry? PopForward() => RemoveTop(_forward);

    /// <summary>Removes every place from both lists.</summary>
    public void Clear()
    {
        _back.Clear();
        _forward.Clear();
    }

    private static BackEntry? Top(List<BackEntry> list) => list.Count > 0 ? list[^1] : null;

    private static BackEntry? RemoveTop(List<BackEntry> list)
    {
        BackEntry? top = Top(list);
        if (top is not null)
        {
            list.RemoveAt(list.Count - 1);
        }

        return top;
    }
}
