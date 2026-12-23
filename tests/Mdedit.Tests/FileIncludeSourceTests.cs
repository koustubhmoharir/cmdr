using System.Diagnostics;
using System.Text;
using Mdedit.Tui;

namespace Mdedit.Tests;

/// <summary>The included files of a document: which targets are read, and which give null.</summary>
public sealed class FileIncludeSourceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"mdedit-include-{Guid.NewGuid():N}");
    private readonly string _folder;
    private readonly FileIncludeSource _source;

    public FileIncludeSourceTests()
    {
        _folder = Path.Combine(_root, "docs");
        Directory.CreateDirectory(Path.Combine(_folder, "parts"));
        _source = new FileIncludeSource(Path.Combine(_folder, "main.adoc"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void A_target_is_relative_to_the_folder_of_the_document_or_absolute()
    {
        Write("parts/one.adoc", "one");
        File.WriteAllText(Path.Combine(_root, "up.adoc"), "up");

        Assert.Equal("one", _source.Read("parts/one.adoc"));
        Assert.Equal("up", _source.Read("../up.adoc"));
        Assert.Equal("one", _source.Read(Path.Combine(_folder, "parts", "one.adoc")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://example.com/a.adoc")]
    [InlineData("https:a.adoc")]
    [InlineData("file:///etc/hostname")]
    [InlineData("//server/share/a.adoc")]
    public void A_URL_is_not_read(string target)
    {
        Assert.Null(_source.Read(target));
    }

    [Fact]
    public void A_URL_is_not_read_even_when_a_file_has_its_name()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Write("ab:c", "text");
        Write("c:d", "drive");

        Assert.Null(_source.Read("ab:c"));
        Assert.Equal("drive", _source.Read("c:d"));
    }

    [Theory]
    [InlineData("missing.adoc")]
    [InlineData("parts")]
    [InlineData("missing/one.adoc")]
    [InlineData("bad\0name")]
    public void A_missing_file_a_folder_and_a_bad_path_give_null(string target)
    {
        Assert.Null(_source.Read(target));
    }

    [Fact]
    public void A_name_too_long_for_the_file_system_gives_null()
    {
        Assert.Null(_source.Read(new string('a', 5000)));
    }

    [Fact]
    public void A_FIFO_and_a_device_give_null_without_being_opened()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        string pipe = Path.Combine(_folder, "pipe");
        using (Process process = Process.Start("mkfifo", [pipe]))
        {
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }

        Assert.Null(_source.Read("pipe"));
        Assert.Null(_source.Read("/dev/zero"));
        Assert.Null(_source.Read("/dev/null"));
    }

    [Fact]
    public void A_file_of_one_megabyte_is_read_and_a_larger_one_is_not()
    {
        Write("limit.adoc", new string('a', FileIncludeSource.MaxBytes));
        Write("over.adoc", new string('a', FileIncludeSource.MaxBytes + 1));

        Assert.Equal(FileIncludeSource.MaxBytes, _source.Read("limit.adoc")!.Length);
        Assert.Null(_source.Read("over.adoc"));
    }

    [Fact]
    public void UTF_8_and_UTF_16_are_decoded_with_their_line_endings_and_other_bytes_give_null()
    {
        const string Text = "a\r\nb\rc\nd";
        File.WriteAllText(Path.Combine(_folder, "bom"), Text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        File.WriteAllText(Path.Combine(_folder, "wide"), Text, Encoding.Unicode);
        File.WriteAllBytes(Path.Combine(_folder, "binary"), [0x61, 0xFF, 0x00, 0xC3]);

        Assert.Equal(Text, _source.Read("bom"));
        Assert.Equal(Text, _source.Read("wide"));
        Assert.Null(_source.Read("binary"));
    }

    [Fact]
    public void A_file_without_read_permission_gives_null()
    {
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        string path = Write("secret", "text");
        File.SetUnixFileMode(path, UnixFileMode.None);

        Assert.Null(_source.Read("secret"));
    }

    [Fact]
    public void Every_call_reads_the_file_again()
    {
        Write("a", "first");
        Assert.Equal("first", _source.Read("a"));

        Write("a", "second");
        Assert.Equal("second", _source.Read("a"));
    }

    // The decision for Windows paths, run here on the strings alone: it is not verified on Windows.
    [Theory]
    [InlineData(@"C:\docs\a.adoc", @"C:\docs", false)]
    [InlineData(@"D:\a.adoc", @"\\server\share", false)]
    [InlineData(@"\\server\share\a.adoc", @"C:\docs", true)]
    [InlineData("//server/share/a.adoc", @"C:\docs", true)]
    [InlineData(@"\\.\PhysicalDrive0", @"C:\docs", true)]
    [InlineData(@"\\.\share\a.adoc", @"\\server\share", true)]
    [InlineData(@"\\?\GLOBALROOT\Device\Mup\server\share\a", @"C:\docs", true)]
    [InlineData(@"\??\UNC\server\share\a", @"C:\docs", true)]
    [InlineData(@"\\?\UNC\server\share\a.adoc", @"C:\docs", true)]
    [InlineData(@"\\?\C:\docs\a.adoc", @"C:\docs", false)]
    [InlineData(@"\\server\share\b\a.adoc", @"\\SERVER\Share\docs", false)]
    [InlineData(@"\\server\share\a.adoc", @"\\?\UNC\server\share\docs", false)]
    [InlineData(@"\\server\other\a.adoc", @"\\server\share\docs", true)]
    [InlineData(@"\\other\share\a.adoc", @"\\server\share\docs", true)]
    [InlineData(@"\\server", @"\\server\share", true)]
    public void A_path_on_another_machine_or_a_device_is_told_apart(string path, string documentFolder, bool elsewhere)
    {
        Assert.Equal(elsewhere, FileIncludeSource.ReachesElsewhere(path, documentFolder));
    }

    private string Write(string name, string text)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }
}
