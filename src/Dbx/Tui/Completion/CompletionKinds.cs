using Dbx.Core.Language;
using Terminal.Gui.Drawing;

namespace Dbx.Tui;

/// <summary>
/// The symbol of each kind of completion item, and the theme's colour role its symbol is drawn in: the one place that maps a kind to what the
/// popup shows for it. Every symbol is one column wide in every locale (East Asian width "N").
/// </summary>
internal static class CompletionKinds
{
    /// <summary>The symbol of a kind and the colour role of the symbol.</summary>
    /// <param name="kind">The kind of the item.</param>
    /// <returns>The symbol, one column wide, and the role whose foreground it is drawn in.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a kind of item.</exception>
    public static (string Symbol, VisualRole Role) Of(CompletionItemKind kind) => kind switch
    {
        CompletionItemKind.Table => ("⊞", VisualRole.CodeType),
        CompletionItemKind.View => ("◫", VisualRole.CodeType),
        CompletionItemKind.Column => ("▪", VisualRole.CodeIdentifier),
        CompletionItemKind.Schema => ("⌂", VisualRole.CodeIdentifier),
        CompletionItemKind.Alias => ("◦", VisualRole.CodeIdentifier),
        CompletionItemKind.Keyword => ("⋄", VisualRole.CodeKeyword),
        CompletionItemKind.Function => ("ƒ", VisualRole.CodeFunctionName),
        CompletionItemKind.Routine => ("↦", VisualRole.CodeFunctionName),
        CompletionItemKind.Type => ("⊤", VisualRole.CodeType),
        CompletionItemKind.Variable => ("∗", VisualRole.CodePreprocessor),
        CompletionItemKind.Parameter => ("⊛", VisualRole.CodePreprocessor),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "The kind of completion item is not known."),
    };
}
