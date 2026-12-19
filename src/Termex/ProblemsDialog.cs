using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;

namespace Termex;

/// <summary>Group repeated failures while retaining the affected paths in each group.</summary>
internal static class ProblemsDialog
{
    private const int MaxListed = 8;

    internal static void Show(IApplication app, View? from, string title, IReadOnlyList<FileJobError> errors, Action closed)
    {
        if (errors.Count == 0) { closed(); return; }
        Confirm.Choose(app, from, title, Fields(errors), ["_OK"], _ => closed());
    }

    internal static IReadOnlyList<DialogField> Fields(IReadOnlyList<FileJobError> errors)
    {
        var fields = new List<DialogField>();
        foreach (var group in errors.Take(MaxListed).GroupBy(Reason))
        {
            fields.Add(new("Problem", group.Key, FieldKind.Warning));
            foreach (var error in group)
                fields.Add(new("Path", error.Path, FieldKind.File));
        }
        if (errors.Count > MaxListed)
            fields.Add(new("", $"and {errors.Count - MaxListed:N0} more", FieldKind.Heading));
        return fields;
    }

    // Job messages also appear on their own, so they can include the path.
    // Replace only a complete quoted occurrence, leaving other paths intact.
    private static string Reason(FileJobError error) =>
        error.Path.Length == 0 ? error.Message : error.Message.Replace($"'{error.Path}'", "this item", StringComparison.Ordinal);
}
