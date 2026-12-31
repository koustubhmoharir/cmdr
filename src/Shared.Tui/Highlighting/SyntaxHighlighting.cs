using System.Reflection;
using System.Xml;
using Terminal.Gui.Editor.Highlighting;
using Terminal.Gui.Editor.Highlighting.Xshd;

namespace Shared.Tui;

/// <summary>A language that can be chosen for the highlighting of a text.</summary>
/// <param name="Id">The stable lower-case id, which is saved in files.</param>
/// <param name="Name">The display name.</param>
public sealed record SyntaxLanguage(string Id, string Name);

/// <summary>
/// The syntax highlighting definitions of the viewers of the applications: the files and the languages that they show, by their
/// names and their first line. The own grammars (JSON, YAML, TOML, Markdown, AsciiDoc, .env and shell) are embedded from
/// <c>Highlighting/*.xshd</c>; the other languages are the built-in definitions of the Terminal.Gui editor. Some of the built-in
/// definitions name colours that the theme has no role for, so their grammar is loaded again with those colours given a role (see
/// <see cref="LoadBuiltIn"/>).
/// </summary>
/// <remarks>
/// The definitions are built once per process, on first use, and are not registered in the global <see cref="HighlightingManager"/>.
/// </remarks>
public static class SyntaxHighlighting
{
    /// <summary>
    /// The longest text that is highlighted, in characters. A longer text gets no highlighting.
    /// </summary>
    /// <remarks>
    /// Measured: on a jump to the end the engine scans every line from the top, which takes up to about a second for a text of this length.
    /// AsciiDoc is the slowest: about 1.7 times as long as TOML.
    /// </remarks>
    public const int MaxLength = 2 * 1024 * 1024;

    /// <summary>
    /// The longest line that is highlighted, in characters. A text with a longer line gets no highlighting.
    /// </summary>
    /// <remarks>
    /// Measured: the engine rescans a whole line on each edit of it, at about 1 ms per 1,000 characters for C# and worse than linear for
    /// XML, so typing in a much longer line would lag.
    /// </remarks>
    public const int MaxLineLength = 20_000;

    /// <summary>The characters of a version number at the end of an interpreter's name, such as the 3 of python3.</summary>
    private static readonly char[] VersionCharacters = "0123456789.".ToCharArray();

    /// <summary>The file names of the shell scripts that are not named by an extension (case-insensitive).</summary>
    private static readonly HashSet<string> ShellFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".bashrc", ".bash_profile", ".bash_login", ".bash_logout", ".bash_aliases", ".profile", ".zshrc", ".zprofile", ".zshenv", ".zlogin",
        ".zlogout", ".kshrc", ".envrc",
    };

    /// <summary>The JSON grammar, which also serves JSON with comments and JSON5 (built on first use).</summary>
    private static readonly Lazy<IHighlightingDefinition> JsonGrammar = new(() => LoadOwn("Json.xshd"));

    /// <summary>The YAML grammar (built on first use).</summary>
    private static readonly Lazy<IHighlightingDefinition> YamlGrammar = new(() => LoadOwn("Yaml.xshd"));

    /// <summary>The TOML grammar (built on first use).</summary>
    private static readonly Lazy<IHighlightingDefinition> TomlGrammar = new(() => LoadOwn("Toml.xshd"));

    /// <summary>The AsciiDoc grammar (built on first use).</summary>
    private static readonly Lazy<IHighlightingDefinition> AsciidocGrammar = new(() => LoadOwn("Asciidoc.xshd"));

    /// <summary>The Markdown grammar (built on first use).</summary>
    private static readonly Lazy<IHighlightingDefinition> MarkdownGrammar = new(() => LoadOwn("Markdown.xshd"));

    /// <summary>The .env grammar (built on first use).</summary>
    private static readonly Lazy<IHighlightingDefinition> EnvGrammar = new(() => LoadOwn("Env.xshd"));

    /// <summary>The shell grammar, for POSIX sh, bash and zsh (built on first use).</summary>
    private static readonly Lazy<IHighlightingDefinition> ShellGrammar = new(() => LoadOwn("Shell.xshd"));

    /// <summary>The built-in XML definition, with the colours of its tags and attributes given roles (built on first use).</summary>
    private static readonly Lazy<IHighlightingDefinition> XmlGrammar = new(() => LoadBuiltIn(
        "XML-Mode.xshd",
        ("XmlTag", "CodeKeyword"),
        ("AttributeName", "CodeAttribute"),
        ("AttributeValue", "CodeString"),
        ("CData", "CodeString"),
        ("DocType", "CodePreprocessor"),
        ("XmlDeclaration", "CodePreprocessor"),
        ("Entity", "CodeConstant"),
        ("BrokenEntity", "CodeConstant")));

    /// <summary>The built-in JavaScript definition, with its literals and global functions given roles (built on first use).</summary>
    private static readonly Lazy<IHighlightingDefinition> JavaScriptGrammar = new(() => LoadBuiltIn(
        "JavaScript-Mode.xshd",
        ("JavaScriptLiterals", "CodeConstant"),
        ("JavaScriptGlobalFunctions", "CodeFunctionName")));

    /// <summary>The built-in Go definition, with its built-in functions given a role (built on first use).</summary>
    private static readonly Lazy<IHighlightingDefinition> GoGrammar = new(() => LoadBuiltIn(
        "Go-Mode.xshd",
        ("Builtins", "CodeFunctionName")));

    /// <summary>The built-in C# definition, with its get, set, add and remove keywords given a role (built on first use).</summary>
    private static readonly Lazy<IHighlightingDefinition> CSharpGrammar = new(() => LoadBuiltIn(
        "CSharp-Mode.xshd",
        ("GetSetAddRemove", "CodeKeyword")));

    /// <summary>The id of <c>Plain text</c>, the choice of no highlighting.</summary>
    public const string PlainTextId = "text";

    // The languages that can be chosen: Plain text first, then by their names. Each has the name of its definition, by which the language of a
    // detected definition is found without building the others.
    private static readonly (SyntaxLanguage Language, string? DefinitionName, Func<IHighlightingDefinition?> Definition)[] Grammars =
    [
        (new(PlainTextId, "Plain text"), null, () => null),
        (new("env", ".env"), "Env", () => EnvGrammar.Value),
        (new("asciidoc", "AsciiDoc"), "Asciidoc", () => AsciidocGrammar.Value),
        (new("csharp", "C#"), "C#", () => CSharpGrammar.Value),
        (new("cpp", "C/C++"), "C++", () => BuiltIn(".cpp")),
        (new("css", "CSS"), "CSS", () => BuiltIn(".css")),
        (new("go", "Go"), "Go", () => GoGrammar.Value),
        (new("html", "HTML"), "HTML", () => BuiltIn(".html")),
        (new("java", "Java"), "Java", () => BuiltIn(".java")),
        (new("javascript", "JavaScript"), "JavaScript", () => JavaScriptGrammar.Value),
        (new("json", "JSON"), "Json", () => JsonGrammar.Value),
        (new("markdown", "Markdown"), "Markdown", () => MarkdownGrammar.Value),
        (new("powershell", "PowerShell"), "PowerShell", () => BuiltIn(".ps1")),
        (new("python", "Python"), "Python", () => BuiltIn(".py")),
        (new("shell", "Shell"), "Shell", () => ShellGrammar.Value),
        (new("sql", "SQL"), "TSQL", () => BuiltIn(".sql")),
        (new("toml", "TOML"), "Toml", () => TomlGrammar.Value),
        (new("vb", "VB"), "VB", () => BuiltIn(".vb")),
        (new("xml", "XML"), "XML", () => XmlGrammar.Value),
        (new("yaml", "YAML"), "Yaml", () => YamlGrammar.Value),
    ];

    /// <summary>The languages that can be chosen: <c>Plain text</c> first, then by their names.</summary>
    public static IReadOnlyList<SyntaxLanguage> Languages { get; } = Array.AsReadOnly(Grammars.Select(grammar => grammar.Language).ToArray());

    /// <summary>The language of an id, matched without regard to case, or null when the id is not one of <see cref="Languages"/>.</summary>
    /// <param name="id">The id.</param>
    public static SyntaxLanguage? Find(string id) =>
        Languages.FirstOrDefault(language => language.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The language that <see cref="ForFile"/> finds for a file, whether or not the text is within the limits. <c>Plain text</c> when the file is
    /// not of a known kind.
    /// </summary>
    /// <param name="path">The path of the file. Only its name is used.</param>
    /// <param name="text">The text of the file.</param>
    public static SyntaxLanguage Detect(string path, string text)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(text);
        string? name = Detected(path, text)?.Name;
        return Grammars.FirstOrDefault(grammar => grammar.DefinitionName == name).Language ?? Languages[0];
    }

    /// <summary>
    /// The AsciiDoc definition, for a view that needs it before it has a text, such as at its construction. The limits of
    /// <see cref="MaxLength"/> and <see cref="MaxLineLength"/> are not applied: <see cref="ForFile"/> and <see cref="ForLanguage"/> do.
    /// </summary>
    public static IHighlightingDefinition Asciidoc => AsciidocGrammar.Value;

    /// <summary>The Markdown definition, for a view that needs it before it has a text (see <see cref="Asciidoc"/>).</summary>
    public static IHighlightingDefinition Markdown => MarkdownGrammar.Value;

    /// <summary>
    /// The highlighting definition for a file, by its name and then by the interpreter named in its first line. The name is matched
    /// without regard to case: first the extension, then the special names (the shell start-up files and the .env files), then the
    /// <c>#!</c> line (of a shell, Python, Node or PowerShell script).
    /// </summary>
    /// <param name="path">The path of the file. Only its name is used.</param>
    /// <param name="text">The text of the file.</param>
    /// <returns>The definition, or null when the file is not of a known kind or the text is over <see cref="MaxLength"/> or has a line over
    /// <see cref="MaxLineLength"/>.</returns>
    public static IHighlightingDefinition? ForFile(string path, string text)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(text);
        return IsWithinLimits(text) ? Detected(path, text) : null;
    }

    // The definition by the name of the file and its first line, without the limits.
    private static IHighlightingDefinition? Detected(string path, string text)
    {
        string name = Path.GetFileName(path);
        return ByExtension(Path.GetExtension(name).ToLowerInvariant())
            ?? BySpecialName(name.ToLowerInvariant())
            ?? ByShebang(text);
    }

    /// <summary>
    /// The highlighting definition for a language that is named by the caller, such as a chosen language or the format name of a
    /// configuration file. The name is matched without regard to case: an id of <see cref="Languages"/>, or jsonc or json5 (the same JSON
    /// grammar as json).
    /// </summary>
    /// <param name="name">The name of the language.</param>
    /// <param name="text">The text.</param>
    /// <returns>The definition, or null for plain text, for another name, or when the text is over <see cref="MaxLength"/> or has a line over
    /// <see cref="MaxLineLength"/>.</returns>
    public static IHighlightingDefinition? ForLanguage(string name, string text)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(text);
        string id = name.ToLowerInvariant() is "jsonc" or "json5" ? "json" : name;
        var grammar = Grammars.FirstOrDefault(item => item.Language.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        IHighlightingDefinition? definition = grammar.Definition?.Invoke();
        return definition is null || !IsWithinLimits(text) ? null : definition;
    }

    // A built-in definition of the editor that has a role for every colour.
    private static IHighlightingDefinition? BuiltIn(string extension) => HighlightingManager.Instance.GetDefinitionByExtension(extension);

    /// <summary>
    /// The definition for an extension (with its dot, lower case), or null. The own grammars come first, then the built-in definitions by
    /// their extensions and by the aliases of this list. The built-in XML, JavaScript, Go and C# definitions are replaced by the ones with
    /// roles.
    /// </summary>
    /// <param name="extension">The extension, with its dot and in lower case; empty for none.</param>
    /// <returns>The definition, or null.</returns>
    private static IHighlightingDefinition? ByExtension(string extension)
    {
        switch (extension)
        {
            case ".json" or ".jsonc" or ".json5" or ".webmanifest":
                return JsonGrammar.Value;
            case ".yaml" or ".yml":
                return YamlGrammar.Value;
            case ".toml":
                return TomlGrammar.Value;
            case ".md" or ".markdown" or ".mdown" or ".mkd":
                return MarkdownGrammar.Value;
            case ".adoc" or ".asciidoc" or ".asc":
                return AsciidocGrammar.Value;
            case ".sh" or ".bash" or ".zsh" or ".ksh":
                return ShellGrammar.Value;
        }

        string builtIn = extension switch
        {
            ".mjs" or ".cjs" or ".jsx" => ".js",
            ".csx" => ".cs",
            ".cxx" or ".hxx" => ".cpp",
            ".pyi" => ".py",
            ".props" or ".resx" or ".svg" or ".slnx" or ".xhtml" => ".xml",
            _ => extension,
        };
        IHighlightingDefinition? definition = HighlightingManager.Instance.GetDefinitionByExtension(builtIn);
        return definition?.Name switch
        {
            "XML" => XmlGrammar.Value,
            "JavaScript" => JavaScriptGrammar.Value,
            "Go" => GoGrammar.Value,
            "C#" => CSharpGrammar.Value,
            _ => definition,
        };
    }

    /// <summary>
    /// The definition for a file name that is not named by an extension: the shell start-up files, and the .env files. A .env file is the
    /// name <c>.env</c>, a name that starts with <c>.env.</c>, or a name that ends with <c>.env</c>. This is the rule of Cfgedit.Core
    /// (Model/Formats.cs), restated here because this library cannot reference it.
    /// </summary>
    /// <param name="lowerName">The file name, in lower case.</param>
    /// <returns>The definition, or null.</returns>
    private static IHighlightingDefinition? BySpecialName(string lowerName)
    {
        if (ShellFileNames.Contains(lowerName))
        {
            return ShellGrammar.Value;
        }

        bool isEnv = lowerName == ".env" || lowerName.StartsWith(".env.", StringComparison.Ordinal) || lowerName.EndsWith(".env", StringComparison.Ordinal);
        return isEnv ? EnvGrammar.Value : null;
    }

    /// <summary>
    /// The definition for the interpreter named by a <c>#!</c> line. With <c>env</c> the interpreter is the first word after the options of
    /// env (such as <c>-S</c>). A version number after the name is ignored (python3.12 is python). A shell (sh, bash, dash, zsh, ksh, ash)
    /// is Shell, python is Python, node is JavaScript and pwsh is PowerShell.
    /// </summary>
    /// <param name="text">The text; only its first line is read.</param>
    /// <returns>The definition, or null when the text has no <c>#!</c> line or its interpreter is unknown.</returns>
    private static IHighlightingDefinition? ByShebang(string text)
    {
        if (!text.StartsWith("#!", StringComparison.Ordinal))
        {
            return null;
        }

        int lineEnd = text.AsSpan().IndexOfAny('\r', '\n');
        if (lineEnd < 0)
        {
            lineEnd = text.Length;
        }

        string[] words = text[2..lineEnd].Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        int index = 0;
        if (words.Length > 0 && BaseName(words[0]) == "env")
        {
            index = 1;
            while (index < words.Length && words[index].StartsWith('-'))
            {
                index++;
            }
        }

        if (index >= words.Length)
        {
            return null;
        }

        string interpreter = BaseName(words[index]).TrimEnd(VersionCharacters);
        return interpreter switch
        {
            "sh" or "bash" or "dash" or "zsh" or "ksh" or "ash" => ShellGrammar.Value,
            "python" => ByExtension(".py"),
            "node" => ByExtension(".js"),
            "pwsh" => ByExtension(".ps1"),
            _ => null,
        };
    }

    /// <summary>The part of a path after its last slash.</summary>
    /// <param name="path">The path.</param>
    /// <returns>The base name.</returns>
    private static string BaseName(string path)
    {
        int slash = path.LastIndexOf('/');
        return slash < 0 ? path : path[(slash + 1)..];
    }

    /// <summary>
    /// Whether a text is within <see cref="MaxLength"/> characters and has no line over <see cref="MaxLineLength"/>. One pass over the
    /// characters, with no line allocated. A line ends at a line feed, a carriage return, or both; the empty line between the two is
    /// harmless.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>True when the text is within the limits.</returns>
    public static bool IsWithinLimits(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MaxLength)
        {
            return false;
        }

        ReadOnlySpan<char> rest = text;
        while (true)
        {
            int end = rest.IndexOfAny('\r', '\n');
            if (end < 0)
            {
                return rest.Length <= MaxLineLength;
            }

            if (end > MaxLineLength)
            {
                return false;
            }

            rest = rest[(end + 1)..];
        }
    }

    /// <summary>Reads one of the own grammars, embedded under <c>Shared.Tui.Highlighting</c>.</summary>
    /// <param name="file">The file name of the grammar.</param>
    /// <returns>The compiled definition.</returns>
    /// <exception cref="InvalidOperationException">The grammar is not embedded (a broken build).</exception>
    private static IHighlightingDefinition LoadOwn(string file)
    {
        string resource = "Shared.Tui.Highlighting." + file;
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The syntax highlighting grammar '{resource}' is not embedded in the application.");
        using XmlReader reader = XmlReader.Create(stream);

        // The own grammars refer to no other definition, so no reference resolver is needed.
        return HighlightingLoader.Load(reader, null!);
    }

    /// <summary>
    /// Reads a built-in grammar of the Terminal.Gui editor, and gives the named colours a Terminal.Gui role. A colour without a role takes
    /// a fixed dark foreground that is unreadable on a dark theme. The role is the <c>category</c> of the colour in the grammar.
    /// </summary>
    /// <param name="file">The file name of the built-in grammar, in the editor's resources.</param>
    /// <param name="categories">The colour names of the grammar, each with the Terminal.Gui role name it takes.</param>
    /// <returns>The compiled definition.</returns>
    /// <exception cref="InvalidOperationException">The grammar or a named colour is not in the editor.</exception>
    private static IHighlightingDefinition LoadBuiltIn(string file, params (string Colour, string Category)[] categories)
    {
        string resource = "Terminal.Gui.Editor.Highlighting.Resources." + file;
        XshdSyntaxDefinition definition;
        using (Stream stream = typeof(HighlightingManager).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The built-in syntax highlighting grammar '{resource}' is not in the editor."))
        using (XmlReader reader = XmlReader.Create(stream))
        {
            definition = HighlightingLoader.LoadXshd(reader);
        }

        foreach ((string colour, string category) in categories)
        {
            XshdColor named = definition.Elements.OfType<XshdColor>().FirstOrDefault(element => element.Name == colour)
                ?? throw new InvalidOperationException($"The built-in colour '{colour}' is not in the syntax highlighting grammar '{resource}'.");
            named.Category = category;
        }

        return HighlightingLoader.Load(definition, HighlightingManager.Instance);
    }
}
