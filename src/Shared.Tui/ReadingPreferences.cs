using System.Runtime.CompilerServices;
using Terminal.Gui.App;

namespace Shared.Tui;

/// <summary>Display choices shared by tabs and previews for the lifetime of one application.</summary>
public sealed class ReadingPreferences
{
    private static readonly ConditionalWeakTable<IApplication, ReadingPreferences> Sessions = new();
    public static ReadingPreferences For(IApplication app) => Sessions.GetOrCreateValue(app);

    public bool Wrap { get; private set; } = true;
    public int? ReadingWidth { get; set; } = 100;
    public event Action? WrapChanged;

    public void ToggleWrap()
    {
        Wrap = !Wrap;
        WrapChanged?.Invoke();
    }
}
