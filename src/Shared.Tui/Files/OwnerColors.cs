using Shared.Core;
using Terminal.Gui.Drawing;

namespace Shared.Tui.Files;

/// <summary>
/// The colours of the user and the group in the Owner column. Your own user and groups have the normal foreground, so that they stand back, and
/// another user or group is orange, and root is red, so that the ones that matter stand out.
/// </summary>
public static class OwnerColors
{
    private static readonly Color Other = new(0xE5, 0xA0, 0x50);
    private static readonly Color Root = new(0xE0, 0x6C, 0x6C);

    /// <summary>The colour of a user or group with the given standing, or null (the normal foreground) for your own or an unknown one.</summary>
    /// <param name="standing">The standing, or null when it is unknown.</param>
    public static Color? Of(OwnerStanding? standing) => standing switch
    {
        OwnerStanding.Other => Other,
        OwnerStanding.Root => Root,
        _ => null,
    };
}
