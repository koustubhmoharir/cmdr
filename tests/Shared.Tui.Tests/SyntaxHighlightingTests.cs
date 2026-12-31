using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Editor.Document;
using Terminal.Gui.Editor.Highlighting;

namespace Shared.Tui.Tests;

/// <summary>
/// The text runs of highlighted text, without a terminal: a <see cref="DocumentHighlighter"/> over a <see cref="TextDocument"/>, with the
/// colour name of each run asserted per line. Where sections overlap (nested spans), the innermost section (the last one that covers a
/// character) gives the colour of the character; uncoloured text is left out of the runs.
/// </summary>
internal static class SyntaxRuns
{
    /// <summary>The runs of each line of a text, as (text, colour name) pairs.</summary>
    public static List<List<(string Text, string Colour)>> Lines(IHighlightingDefinition definition, string text)
    {
        var document = new TextDocument(text);
        using var highlighter = new DocumentHighlighter(document, definition);
        var lines = new List<List<(string Text, string Colour)>>();
        for (int number = 1; number <= document.LineCount; number++)
        {
            lines.Add(Runs(document, highlighter.HighlightLine(number)));
        }

        return lines;
    }

    /// <summary>The runs of the one line of a text, as (text, colour name) pairs.</summary>
    public static List<(string Text, string Colour)> Single(IHighlightingDefinition definition, string text)
    {
        Assert.DoesNotContain('\n', text);
        return Lines(definition, text).Single();
    }

    /// <summary>The runs of a line, with each character taking the colour of the last section that covers it.</summary>
    private static List<(string Text, string Colour)> Runs(TextDocument document, HighlightedLine line)
    {
        int start = line.DocumentLine.Offset;
        string text = document.GetText(start, line.DocumentLine.Length);
        var colours = new string?[text.Length];
        foreach (HighlightedSection section in line.Sections)
        {
            for (int i = section.Offset - start; i < section.Offset - start + section.Length; i++)
            {
                colours[i] = section.Color.Name ?? "(unnamed)";
            }
        }

        var runs = new List<(string Text, string Colour)>();
        int index = 0;
        while (index < text.Length)
        {
            int end = index;
            while (end < text.Length && colours[end] == colours[index])
            {
                end++;
            }

            if (colours[index] is not null)
            {
                runs.Add((text[index..end], colours[index]!));
            }

            index = end;
        }

        return runs;
    }
}

/// <summary>The file names, the language names, the shebangs, the limits, the roles and the instances of <see cref="SyntaxHighlighting"/>.</summary>
public sealed class SyntaxHighlightingTests
{
    /// <summary>Every file name whose extension or special name has a highlighting definition, for the role check.</summary>
    public static TheoryData<string> KnownFileNames => new()
    {
        "a.json", "a.jsonc", "a.json5", "a.webmanifest", "a.yaml", "a.yml", "a.toml", "a.sh", "a.bash", "a.zsh", "a.ksh",
        "a.cs", "a.csx", "a.js", "a.mjs", "a.cjs", "a.jsx", "a.html", "a.htm", "a.css", "a.c", "a.h", "a.cc", "a.cpp", "a.hpp",
        "a.cxx", "a.hxx", "a.go", "a.java", "a.ps1", "a.psm1", "a.psd1", "a.py", "a.pyw", "a.pyi", "a.sql", "a.vb", "a.xml", "a.xsl",
        "a.xslt", "a.xsd", "a.manifest", "a.config", "a.addin", "a.xshd", "a.wxs", "a.proj", "a.csproj", "a.vbproj", "a.targets", "a.xaml",
        "a.map", "a.wsdl", "a.ps1xml", "a.nuspec", "a.md", "a.markdown", "a.mdown", "a.mkd", "a.props", "a.resx", "a.svg", "a.slnx",
        "a.xhtml", "a.adoc", "a.asciidoc", "a.asc", ".env", ".env.local", "prod.env", ".bashrc", ".zshrc", ".profile", ".envrc",
    };

    /// <summary>The highlighting definition of each language name that the callers pass.</summary>
    public static TheoryData<string, string> LanguageNames => new()
    {
        { "json", "Json" }, { "JSONC", "Json" }, { "Json5", "Json" }, { "yaml", "Yaml" }, { "toml", "Toml" }, { "env", "Env" },
        { "xml", "XML" }, { "shell", "Shell" }, { "AsciiDoc", "Asciidoc" },
    };

    [Theory]
    [InlineData("a.json", "Json")]
    [InlineData("a.jsonc", "Json")]
    [InlineData("a.json5", "Json")]
    [InlineData("a.webmanifest", "Json")]
    [InlineData("A.JSON", "Json")]
    [InlineData("dir/config.yaml", "Yaml")]
    [InlineData("a.yml", "Yaml")]
    [InlineData("a.toml", "Toml")]
    [InlineData("a.adoc", "Asciidoc")]
    [InlineData("a.asciidoc", "Asciidoc")]
    [InlineData("a.asc", "Asciidoc")]
    [InlineData("doc/README.ADOC", "Asciidoc")]
    [InlineData("a.sh", "Shell")]
    [InlineData("a.bash", "Shell")]
    [InlineData("a.zsh", "Shell")]
    [InlineData("a.ksh", "Shell")]
    [InlineData("a.cs", "C#")]
    [InlineData("a.csx", "C#")]
    [InlineData("a.js", "JavaScript")]
    [InlineData("a.mjs", "JavaScript")]
    [InlineData("a.cjs", "JavaScript")]
    [InlineData("a.jsx", "JavaScript")]
    [InlineData("a.cpp", "C++")]
    [InlineData("a.cxx", "C++")]
    [InlineData("a.hxx", "C++")]
    [InlineData("a.h", "C++")]
    [InlineData("a.py", "Python")]
    [InlineData("a.pyi", "Python")]
    [InlineData("a.md", "Markdown")]
    [InlineData("a.markdown", "Markdown")]
    [InlineData("a.mkd", "Markdown")]
    [InlineData("a.html", "HTML")]
    [InlineData("a.css", "CSS")]
    [InlineData("a.go", "Go")]
    [InlineData("a.java", "Java")]
    [InlineData("a.ps1", "PowerShell")]
    [InlineData("a.sql", "TSQL")]
    [InlineData("a.vb", "VB")]
    [InlineData("a.xml", "XML")]
    [InlineData("a.csproj", "XML")]
    [InlineData("a.props", "XML")]
    [InlineData("a.resx", "XML")]
    [InlineData("a.svg", "XML")]
    [InlineData("a.slnx", "XML")]
    [InlineData("a.xhtml", "XML")]
    [InlineData(".env", "Env")]
    [InlineData(".env.local", "Env")]
    [InlineData(".env.example", "Env")]
    [InlineData("prod.env", "Env")]
    [InlineData("PROD.ENV", "Env")]
    [InlineData(".ENV", "Env")]
    [InlineData(".env.json", "Json")]
    [InlineData(".env.yaml", "Yaml")]
    [InlineData(".env.toml", "Toml")]
    [InlineData(".env.xml", "XML")]
    [InlineData(".bashrc", "Shell")]
    [InlineData(".bash_profile", "Shell")]
    [InlineData(".bash_login", "Shell")]
    [InlineData(".bash_logout", "Shell")]
    [InlineData(".bash_aliases", "Shell")]
    [InlineData(".profile", "Shell")]
    [InlineData(".zshrc", "Shell")]
    [InlineData(".zprofile", "Shell")]
    [InlineData(".zshenv", "Shell")]
    [InlineData(".zlogin", "Shell")]
    [InlineData(".zlogout", "Shell")]
    [InlineData(".kshrc", "Shell")]
    [InlineData(".envrc", "Shell")]
    [InlineData(".BASHRC", "Shell")]
    public void Known_file_names_give_their_definition(string path, string expected)
    {
        Assert.Equal(expected, SyntaxHighlighting.ForFile(path, string.Empty)?.Name);
    }

    [Theory]
    [InlineData("a.txt")]
    [InlineData("README")]
    [InlineData("envfile")]
    [InlineData("x.envx")]
    [InlineData(".env2")]
    [InlineData(".environment")]
    [InlineData("a.dll")]
    [InlineData("")]
    public void Unknown_file_names_give_null(string path)
    {
        Assert.Null(SyntaxHighlighting.ForFile(path, string.Empty));
    }

    [Theory]
    [InlineData("#!/bin/sh\n", "Shell")]
    [InlineData("#!/bin/bash", "Shell")]
    [InlineData("#!/bin/zsh\r\necho", "Shell")]
    [InlineData("#!/bin/ksh\recho", "Shell")]
    [InlineData("#!/bin/dash", "Shell")]
    [InlineData("#!/bin/ash", "Shell")]
    [InlineData("#!/usr/bin/env bash", "Shell")]
    [InlineData("#!/bin/bash -e", "Shell")]
    [InlineData("#!/usr/bin/env -S python3 -u", "Python")]
    [InlineData("#!/usr/bin/python3.12", "Python")]
    [InlineData("#!/usr/bin/env python", "Python")]
    [InlineData("#!/usr/bin/env node", "JavaScript")]
    [InlineData("#!/usr/bin/env pwsh", "PowerShell")]
    [InlineData("#!/usr/bin/perl", null)]
    [InlineData("#!/usr/bin/env", null)]
    [InlineData("#!/usr/bin/env -S", null)]
    [InlineData("#!/bin/xsh", null)]
    [InlineData("  #!/bin/sh", null)]
    [InlineData("# !/bin/sh", null)]
    [InlineData("echo\n#!/bin/sh", null)]
    [InlineData("", null)]
    public void The_interpreter_of_the_first_line_names_the_definition(string text, string? expected)
    {
        Assert.Equal(expected, SyntaxHighlighting.ForFile("script", text)?.Name);
    }

    [Fact]
    public void The_shebang_is_read_only_when_the_name_is_not_known()
    {
        Assert.Equal("Shell", SyntaxHighlighting.ForFile("tool.txt", "#!/bin/sh\n")?.Name);
        Assert.Equal("Json", SyntaxHighlighting.ForFile("data.json", "#!/bin/sh\n")?.Name);
        Assert.Equal("Shell", SyntaxHighlighting.ForFile(".bashrc", "#!/usr/bin/perl\n")?.Name);
    }

    [Theory]
    [MemberData(nameof(LanguageNames))]
    public void Language_names_give_their_definition(string name, string expected)
    {
        Assert.Equal(expected, SyntaxHighlighting.ForLanguage(name, string.Empty)?.Name);
    }

    [Theory]
    [InlineData("yml")]
    [InlineData("sh")]
    [InlineData("md")]
    [InlineData("text")]
    [InlineData("")]
    [InlineData("json6")]
    public void Other_language_names_give_null(string name)
    {
        Assert.Null(SyntaxHighlighting.ForLanguage(name, string.Empty));
    }

    [Fact]
    public void Every_language_that_can_be_chosen_has_its_own_id_and_a_definition_except_plain_text()
    {
        IReadOnlyList<SyntaxLanguage> languages = SyntaxHighlighting.Languages;
        Assert.Equal(SyntaxHighlighting.PlainTextId, languages[0].Id);
        Assert.Equal("Plain text", languages[0].Name);
        Assert.Equal(languages.Count, languages.Select(language => language.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(languages, language => Assert.Equal(language.Id.ToLowerInvariant(), language.Id));
        string[] names = languages.Skip(1).Select(language => language.Name).ToArray();
        Assert.Equal(names.OrderBy(name => name, StringComparer.OrdinalIgnoreCase), names);
        foreach (SyntaxLanguage language in languages.Skip(1))
        {
            IHighlightingDefinition definition = Assert.IsAssignableFrom<IHighlightingDefinition>(SyntaxHighlighting.ForLanguage(language.Id, string.Empty));
            Assert.All(definition.NamedHighlightingColors, colour => Assert.True(colour.Role is not null || colour.Foreground is null));
        }

        Assert.Null(SyntaxHighlighting.ForLanguage(SyntaxHighlighting.PlainTextId, string.Empty));
    }

    [Fact]
    public void Every_known_file_name_is_detected_as_the_language_that_gives_its_definition()
    {
        foreach (string file in KnownFileNames)
        {
            SyntaxLanguage language = SyntaxHighlighting.Detect(file, string.Empty);
            Assert.Same(SyntaxHighlighting.ForFile(file, string.Empty), SyntaxHighlighting.ForLanguage(language.Id, string.Empty));
        }

        Assert.Equal("python", SyntaxHighlighting.Detect("script", "#!/usr/bin/env python3\n").Id);
        Assert.Equal(SyntaxHighlighting.PlainTextId, SyntaxHighlighting.Detect("a.txt", string.Empty).Id);
        Assert.Equal("json", SyntaxHighlighting.Detect("a.json", new string('a', SyntaxHighlighting.MaxLineLength + 1)).Id);
        Assert.Equal("Shell", SyntaxHighlighting.Find("SHELL")?.Name);
        Assert.Null(SyntaxHighlighting.Find("jsonc"));
    }

    [Fact]
    public void A_file_and_a_language_give_the_same_instance()
    {
        Assert.Same(SyntaxHighlighting.ForFile("a.json", ""), SyntaxHighlighting.ForLanguage("json", ""));
        Assert.Same(SyntaxHighlighting.ForFile("a.jsonc", ""), SyntaxHighlighting.ForFile("a.json5", ""));
        Assert.Same(SyntaxHighlighting.ForFile("a.yml", ""), SyntaxHighlighting.ForLanguage("yaml", ""));
        Assert.Same(SyntaxHighlighting.ForFile("a.svg", ""), SyntaxHighlighting.ForLanguage("xml", ""));
        Assert.Same(SyntaxHighlighting.ForFile("a.xml", ""), SyntaxHighlighting.ForFile("a.resx", ""));
        Assert.Same(SyntaxHighlighting.ForFile("a.cs", ""), SyntaxHighlighting.ForFile("a.csx", ""));
        Assert.Same(SyntaxHighlighting.ForFile("a.js", ""), SyntaxHighlighting.ForFile("a.jsx", ""));
        Assert.Same(SyntaxHighlighting.ForFile("a.md", ""), SyntaxHighlighting.ForFile("a.mkd", ""));
        Assert.Same(SyntaxHighlighting.ForFile("a.sh", ""), SyntaxHighlighting.ForLanguage("shell", ""));
        Assert.Same(SyntaxHighlighting.ForFile("a.bash", "#!/usr/bin/env python"), SyntaxHighlighting.ForFile("b.zsh", ""));
    }

    [Fact]
    public void The_same_instance_is_returned_on_every_call()
    {
        Assert.Same(SyntaxHighlighting.ForLanguage("toml", "a = 1"), SyntaxHighlighting.ForLanguage("TOML", "b = 2"));
        Assert.Same(SyntaxHighlighting.ForFile("a.cs", "x"), SyntaxHighlighting.ForFile("b.cs", "y"));
        Assert.Same(SyntaxHighlighting.ForFile("a.env", ""), SyntaxHighlighting.ForFile("b.env", ""));
    }

    [Fact]
    public void A_text_of_the_maximum_length_is_highlighted_and_one_over_is_not()
    {
        // The lines are short (1,024 characters with their line feed), so that only the length is at the limit.
        string chunk = new string('a', 1023) + "\n";
        string text = string.Concat(Enumerable.Repeat(chunk, SyntaxHighlighting.MaxLength / chunk.Length));
        Assert.Equal(SyntaxHighlighting.MaxLength, text.Length);
        Assert.NotNull(SyntaxHighlighting.ForLanguage("json", text));
        Assert.NotNull(SyntaxHighlighting.ForFile("a.json", text));
        Assert.Null(SyntaxHighlighting.ForLanguage("json", text + "a"));
        Assert.Null(SyntaxHighlighting.ForFile("a.json", text + "a"));
    }

    [Fact]
    public void A_line_of_the_maximum_length_is_highlighted_and_one_over_is_not()
    {
        string line = new string('a', SyntaxHighlighting.MaxLineLength);
        Assert.NotNull(SyntaxHighlighting.ForFile("a.yaml", line));
        Assert.Null(SyntaxHighlighting.ForFile("a.yaml", line + "a"));
        Assert.Null(SyntaxHighlighting.ForLanguage("shell", "x\n" + line + "a\ny"));
    }

    [Fact]
    public void A_line_ends_at_a_line_feed_a_carriage_return_or_both()
    {
        string line = new string('a', SyntaxHighlighting.MaxLineLength);
        string over = new string('b', SyntaxHighlighting.MaxLineLength + 1);
        Assert.NotNull(SyntaxHighlighting.ForLanguage("toml", line + "\r\n" + line + "\n" + line + "\r" + line));
        Assert.Null(SyntaxHighlighting.ForLanguage("toml", line + "\r\n" + over));
        Assert.Null(SyntaxHighlighting.ForLanguage("toml", line + "\n" + over + "\n" + line));
        Assert.Null(SyntaxHighlighting.ForLanguage("toml", line + "\r" + over));
        Assert.Null(SyntaxHighlighting.ForLanguage("toml", over));
    }

    [Fact]
    public void A_line_break_of_the_text_is_not_counted_in_a_line()
    {
        string line = new string('a', SyntaxHighlighting.MaxLineLength);
        Assert.NotNull(SyntaxHighlighting.ForLanguage("env", line + "\r\n"));
        Assert.NotNull(SyntaxHighlighting.ForLanguage("env", "\r\n" + line));
    }

    [Theory]
    [MemberData(nameof(ColourRoleData))]
    public void Each_colour_of_our_grammars_names_its_role(string language, string colour, VisualRole role)
    {
        Assert.Equal(role, SyntaxHighlighting.ForLanguage(language, string.Empty)!.GetNamedColor(colour)?.Role);
    }

    /// <summary>The colours of our grammars with the role of each.</summary>
    public static TheoryData<string, string, VisualRole> ColourRoleData => new()
    {
        { "json", "Comment", VisualRole.CodeComment }, { "json", "String", VisualRole.CodeString }, { "json", "Key", VisualRole.CodeIdentifier },
        { "json", "Number", VisualRole.CodeNumber }, { "json", "Constant", VisualRole.CodeConstant }, { "json", "Punctuation", VisualRole.CodePunctuation },
        { "yaml", "Comment", VisualRole.CodeComment }, { "yaml", "String", VisualRole.CodeString }, { "yaml", "Key", VisualRole.CodeIdentifier },
        { "yaml", "Number", VisualRole.CodeNumber }, { "yaml", "Constant", VisualRole.CodeConstant }, { "yaml", "Punctuation", VisualRole.CodePunctuation },
        { "yaml", "Variable", VisualRole.CodeAttribute }, { "yaml", "Section", VisualRole.CodeType }, { "yaml", "Directive", VisualRole.CodePreprocessor },
        { "toml", "Comment", VisualRole.CodeComment }, { "toml", "String", VisualRole.CodeString }, { "toml", "Key", VisualRole.CodeIdentifier },
        { "toml", "Number", VisualRole.CodeNumber }, { "toml", "Constant", VisualRole.CodeConstant }, { "toml", "Punctuation", VisualRole.CodePunctuation },
        { "toml", "Section", VisualRole.CodeType },
        { "asciidoc", "Heading", VisualRole.CodeKeyword }, { "asciidoc", "BlockTitle", VisualRole.CodeFunctionName },
        { "asciidoc", "Attribute", VisualRole.CodeAttribute }, { "asciidoc", "Directive", VisualRole.CodePreprocessor },
        { "asciidoc", "Comment", VisualRole.CodeComment }, { "asciidoc", "Block", VisualRole.CodeNumber }, { "asciidoc", "Code", VisualRole.CodeNumber },
        { "asciidoc", "Delimiter", VisualRole.CodePunctuation }, { "asciidoc", "ListMarker", VisualRole.CodeNumber },
        { "asciidoc", "Admonition", VisualRole.CodeKeyword }, { "asciidoc", "Mark", VisualRole.CodeConstant },
        { "asciidoc", "Link", VisualRole.CodeIdentifier }, { "asciidoc", "Image", VisualRole.CodeType },
        { "env", "Comment", VisualRole.CodeComment }, { "env", "String", VisualRole.CodeString }, { "env", "Key", VisualRole.CodeIdentifier },
        { "env", "Keyword", VisualRole.CodeKeyword }, { "env", "Variable", VisualRole.CodeAttribute },
        { "shell", "Comment", VisualRole.CodeComment }, { "shell", "String", VisualRole.CodeString }, { "shell", "Key", VisualRole.CodeIdentifier },
        { "shell", "Number", VisualRole.CodeNumber }, { "shell", "Keyword", VisualRole.CodeKeyword }, { "shell", "Function", VisualRole.CodeFunctionName },
        { "shell", "Variable", VisualRole.CodeAttribute }, { "shell", "Punctuation", VisualRole.CodePunctuation },
    };

    [Theory]
    [InlineData("a.xml", "XmlTag", VisualRole.CodeKeyword)]
    [InlineData("a.xml", "AttributeName", VisualRole.CodeAttribute)]
    [InlineData("a.xml", "AttributeValue", VisualRole.CodeString)]
    [InlineData("a.xml", "CData", VisualRole.CodeString)]
    [InlineData("a.xml", "DocType", VisualRole.CodePreprocessor)]
    [InlineData("a.xml", "XmlDeclaration", VisualRole.CodePreprocessor)]
    [InlineData("a.xml", "Entity", VisualRole.CodeConstant)]
    [InlineData("a.xml", "BrokenEntity", VisualRole.CodeConstant)]
    [InlineData("a.js", "JavaScriptLiterals", VisualRole.CodeConstant)]
    [InlineData("a.js", "JavaScriptGlobalFunctions", VisualRole.CodeFunctionName)]
    [InlineData("a.go", "Builtins", VisualRole.CodeFunctionName)]
    [InlineData("a.cs", "GetSetAddRemove", VisualRole.CodeKeyword)]
    public void The_built_in_colours_without_a_role_have_one(string file, string colour, VisualRole role)
    {
        Assert.Equal(role, SyntaxHighlighting.ForFile(file, string.Empty)!.GetNamedColor(colour)?.Role);
    }

    [Fact]
    public void Every_named_colour_of_every_definition_has_a_role_or_no_foreground()
    {
        var failures = new List<string>();
        var seen = new HashSet<IHighlightingDefinition>();
        foreach (string file in KnownFileNames)
        {
            IHighlightingDefinition? definition = SyntaxHighlighting.ForFile(file, string.Empty);
            if (definition is null || !seen.Add(definition))
            {
                continue;
            }

            foreach (HighlightingColor colour in definition.NamedHighlightingColors)
            {
                if (colour.Role is null && colour.Foreground is not null)
                {
                    failures.Add($"{definition.Name}.{colour.Name}");
                }
            }
        }

        Assert.Empty(failures);
    }
}
