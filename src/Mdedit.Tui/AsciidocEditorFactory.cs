namespace Mdedit.Tui;

/// <summary>Opens AsciiDoc documents in a workspace (see <see cref="DocumentEditorFactory"/>). Their rendered view is read only.</summary>
public sealed class AsciidocEditorFactory : DocumentEditorFactory
{
    public override string Id => "adoc";
    public override string Name => "AsciiDoc";
    public override bool Matches(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() is ".adoc" or ".asciidoc" or ".asc";

    private protected override DocumentLanguage Language => DocumentLanguage.Asciidoc;
}
