namespace Mdedit.Tui;

/// <summary>Opens Markdown documents in a workspace (see <see cref="DocumentEditorFactory"/>).</summary>
public sealed class MarkdownEditorFactory : DocumentEditorFactory
{
    public override string Id => "md";
    public override string Name => "Markdown";
    public override bool Matches(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() is ".md" or ".markdown" or ".mdown" or ".mkd";

    private protected override DocumentLanguage Language => DocumentLanguage.Markdown;
}
