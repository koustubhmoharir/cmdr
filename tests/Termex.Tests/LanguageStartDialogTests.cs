using System.Text.Json;
using Termex.Lsp;

namespace Termex.Tests;

public sealed class LanguageStartDialogTests
{
    [Theory]
    [InlineData("gopls", "gopls")]
    [InlineData("roslyn-language-server", "Roslyn")]
    [InlineData("typescript-language-server", "TypeScript language server")]
    [InlineData("my-server", "Custom server (my-server)")]
    public void Names_server(string executable, string expected)
    {
        var profile = new ServerProfile("go", Path.GetTempPath(), executable, [], JsonSerializer.SerializeToElement(new { }), null);
        Assert.Equal(expected, LanguageStartDialog.ServerName(profile));
    }
}
