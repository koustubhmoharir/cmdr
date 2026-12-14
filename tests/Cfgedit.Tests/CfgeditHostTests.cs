using Cfgedit.Core;
using Cfgedit.Core.Model;
using Cfgedit.Tui;

namespace Cfgedit.Tests;

/// <summary>
/// The host without a terminal: the load of a file as the editor makes it (the file, or the message to show when it does not load), and the
/// load errors as they are shown.
/// </summary>
public sealed class CfgeditHostTests : IDisposable
{
    private readonly List<string> _files = [];

    [Fact]
    public void Loading_gives_the_file_and_its_document_when_the_format_comes_from_the_extension()
    {
        string path = TempFile("settings.json", "{\"a\": 1}");

        (OpenedFile? value, string? error) = LoadForEditor(path);

        Assert.Null(error);
        Assert.NotNull(value);
        Assert.Equal(path, value!.Path);
        Assert.Equal("jsonc", value.File.Format.Name);
    }

    [Fact]
    public void Loading_sniffs_a_file_with_an_unknown_extension()
    {
        string path = TempFile("settings.dat", "  <settings/>");

        (OpenedFile? value, string? error) = LoadForEditor(path);

        Assert.Null(error);
        Assert.Equal("xml", value!.File.Format.Name);
    }

    [Fact]
    public void Loading_reports_a_file_whose_format_cannot_be_told_and_gives_no_file()
    {
        string path = TempFile("notes.dat", "plain words");

        (OpenedFile? value, string? error) = LoadForEditor(path);

        Assert.Null(value);
        Assert.Equal($"cannot tell the format of {path}", error);
    }

    [Fact]
    public void Loading_reports_a_missing_file_with_its_path()
    {
        string path = Path.Combine(Path.GetTempPath(), $"cfgedit-missing-{Guid.NewGuid():N}.xml");

        (OpenedFile? value, string? error) = LoadForEditor(path);

        Assert.Null(value);
        Assert.Equal($"{path}: the file does not exist", error);
    }

    [Fact]
    public void Loading_opens_a_file_that_does_not_parse_with_its_parse_error_for_text_mode()
    {
        string path = TempFile("broken.json", "{\n  \"a\": ,\n}");

        (OpenedFile? value, string? error) = LoadForEditor(path);

        Assert.Null(error);
        Assert.NotNull(value);
        Assert.Null(value.Document);
        Assert.Equal("{\n  \"a\": ,\n}", value.File.Text.Text);
        Assert.Equal($"{path}:2:8: expected a value but found ','", CfgeditHost.Describe(value.File.ParseError!));
    }

    [Fact]
    public void Load_with_a_format_uses_it_over_the_extension()
    {
        string path = TempFile("data.json", "<root/>");

        OpenedFile opened = CfgeditHost.Load(path, Formats.FromName("xml"));

        Assert.Equal("xml", opened.File.Format.Name);
    }

    [Fact]
    public void Load_of_a_file_that_does_not_parse_keeps_its_error_with_the_path_for_text_mode()
    {
        string path = TempFile("data.xml", "<a><b></a>");

        OpenedFile opened = CfgeditHost.Load(path, null);

        Assert.Null(opened.Document);
        Assert.Equal(path, opened.File.ParseError!.Path);
        Assert.NotNull(opened.File.ParseError.Line);
    }

    [Theory]
    [InlineData("msg", null, null, "msg")]
    [InlineData("expected a value", "f.json", null, "f.json: expected a value")]
    [InlineData("expected a value", "f.json", 2, "f.json:2: expected a value")]
    public void Describe_gives_the_message_with_the_path_and_position_when_there_are_some(string message, string? path, int? line, string expected)
    {
        var ex = new CfgeditException(message) { Path = path, Line = line };

        Assert.Equal(expected, CfgeditHost.Describe(ex));
    }

    [Fact]
    public void Describe_gives_the_path_line_and_column_for_a_position_with_a_column()
    {
        var ex = new CfgeditException("bad") { Path = "f.json", Line = 3, Column = 7 };

        Assert.Equal("f.json:3:7: bad", CfgeditHost.Describe(ex));
    }

    // The file as the editor's factory loads it: the file, or the message of the load error that the editor shows.
    private static (OpenedFile? Value, string? Error) LoadForEditor(string path)
    {
        try
        {
            return (CfgeditHost.Load(path, null), null);
        }
        catch (CfgeditException ex)
        {
            return (null, CfgeditHost.Describe(ex));
        }
    }

    private string TempFile(string name, string content)
    {
        string path = Path.Combine(Path.GetTempPath(), $"cfgedit-host-{Guid.NewGuid():N}-{name}");
        File.WriteAllText(path, content);
        _files.Add(path);
        return path;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (string path in _files)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
