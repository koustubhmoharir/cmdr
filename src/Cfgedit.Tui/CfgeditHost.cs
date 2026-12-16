using Cfgedit.Core;
using Cfgedit.Core.Files;
using Cfgedit.Core.Model;
using Cfgedit.Core.Xml;
using Shared.Tui;
using Terminal.Gui.App;

namespace Cfgedit.Tui;

/// <summary>
/// Loads the files that the hosted editors open, and asks the questions of a new file. The windows that show them are the editors' own.
/// </summary>
internal static class CfgeditHost
{
    /// <summary>The formats the choice dialog offers when a new file's extension names none, in the order shown.</summary>
    internal static readonly IReadOnlyList<string> FormatNames = ["json", "jsonc", "json5", "xml", "env", "toml", "yaml"];

    /// <summary>The labels the format choice shows, in the order of <see cref="FormatNames"/>: .env, .toml and .yaml are labelled by their extensions.</summary>
    internal static IReadOnlyList<string> FormatLabels { get; } = FormatNames.Select(name => name switch
    {
        "env" => ".env",
        "toml" => ".toml",
        "yaml" => ".yaml",
        _ => name,
    }).ToList();

    /// <summary>
    /// The questions of a new file: "Create &lt;name&gt;?" with Cancel and Create (Create is the default), then <see cref="AskNewFileDetails"/>.
    /// Returns null when any question is cancelled.
    /// </summary>
    /// <param name="app">The running application.</param>
    /// <param name="path">The path of the file to create.</param>
    /// <param name="format">The format to use whatever the extension names, or null.</param>
    internal static NewFileChoice? AskNewFile(IApplication app, string path, IConfigFormat? format)
    {
        if (Confirm.Choose(app, "New file", $"Create {Path.GetFileName(path)}?", "Create", "Cancel") != 0)
        {
            return null;
        }

        return AskNewFileDetails(app, path, format);
    }

    /// <summary>
    /// The questions of a new file after its creation is settled: the format when neither <paramref name="format"/> nor the extension gives one
    /// (a choice of json, jsonc, json5, xml, .env, .toml and .yaml), then the root element's name for XML (validated with
    /// <see cref="XmlSyntax.IsValidQName"/>). Returns null when any question is cancelled. A new file the user asked for needs no
    /// "Create" question, so the editor asks only these.
    /// </summary>
    /// <param name="app">The running application.</param>
    /// <param name="path">The path of the file to create.</param>
    /// <param name="format">The format to use whatever the extension names, or null.</param>
    internal static NewFileChoice? AskNewFileDetails(IApplication app, string path, IConfigFormat? format)
    {
        IConfigFormat? resolved = format ?? Formats.ForPath(path);
        if (resolved is null)
        {
            if (ChoiceDialog.Ask(app, "Format of " + Path.GetFileName(path), FormatLabels, 0) is not { } picked)
            {
                return null;
            }

            resolved = Formats.FromName(FormatNames[picked])!;
        }

        if (resolved is not XmlFormat)
        {
            return new NewFileChoice(resolved, null);
        }

        string? rootName = null;
        bool named = TextPromptDialog.Ask(app, "New XML file", "Root", string.Empty, name =>
        {
            if (!XmlSyntax.IsValidQName(name))
            {
                return $"'{name}' is not a valid XML name";
            }

            rootName = name;
            return null;
        });
        return named && rootName is not null ? new NewFileChoice(resolved, rootName) : null;
    }

    /// <summary>
    /// Reads and parses a file. The format is <paramref name="format"/> when given, else the extension's, else the sniffed one.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="format">The format to use whatever the extension names, or null.</param>
    /// <exception cref="CfgeditException">The file cannot be read, the format cannot be found, or the text does not parse.</exception>
    internal static OpenedFile Load(string path, IConfigFormat? format)
    {
        // The bytes are read here for the messages about the file (missing, a folder, unreadable) and for sniffing. The document is then
        // opened with DocumentFile, which keeps the snapshot the save check needs.
        byte[] bytes = ReadBytes(path);
        IConfigFormat resolved = format ?? Formats.ForPath(path) ?? Sniff(bytes, path);
        try
        {
            return new OpenedFile(path, DocumentFile.Open(path, resolved));
        }
        catch (CfgeditException ex) when (ex.Path is null)
        {
            throw new CfgeditException(ex.Message) { Path = path, Line = ex.Line, Column = ex.Column };
        }
    }

    /// <summary>
    /// The message for a load error, without a program name: <c>path:line:col: message</c> when the error has a position,
    /// <c>path: message</c> when it has a file only, and the message alone otherwise.
    /// </summary>
    internal static string Describe(CfgeditException ex)
    {
        if (ex.Path is null)
        {
            return ex.Message;
        }

        if (ex.Line is int line)
        {
            string position = ex.Column is int column ? $"{line}:{column}" : $"{line}";
            return $"{ex.Path}:{position}: {ex.Message}";
        }

        return $"{ex.Path}: {ex.Message}";
    }

    // The file's bytes. A missing file, a directory and an unreadable file are each a message that names the problem.
    private static byte[] ReadBytes(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                throw new CfgeditException("is a directory") { Path = path };
            }

            return File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new CfgeditException("the file does not exist", ex) { Path = path };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new CfgeditException("cannot read the file: " + ex.Message, ex) { Path = path };
        }
    }

    // The format of a file with no known extension: XML when its first non-whitespace character is <, JSON5 when it is { or [. The
    // error names the file in its message and has no path, so the message is shown as it is.
    private static IConfigFormat Sniff(byte[] bytes, string path)
    {
        string text = CfgeditText.Decode(bytes, path).Text;
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                continue;
            }

            switch (c)
            {
                case '<':
                    return Formats.FromName("xml")!;
                case '{' or '[':
                    return Formats.FromName("json5")!;
            }

            break;
        }

        throw new CfgeditException($"cannot tell the format of {path}");
    }
}
