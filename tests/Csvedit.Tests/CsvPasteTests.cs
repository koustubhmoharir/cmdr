using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Csvedit.Tui;

namespace Csvedit.Tests;

/// <summary>
/// The paste text as a block of values: tab-separated when the text has a tab, else in the file's delimiter, quoted values with line breaks kept as
/// one value, and the refusals (no rows, a delimiter that is not ASCII, a malformed record) with their messages.
/// </summary>
public sealed class CsvPasteTests
{
    private static readonly CsvLayout Comma = new(',', 0, true, CsvEncoding.Utf8, "\n", false);

    [Fact]
    public void Text_with_a_tab_is_split_at_the_tabs_and_its_lines_are_rows()
    {
        (IReadOnlyList<IReadOnlyList<string>>? rows, string? error) = CsvPaste.Parse("a\tb\nc\td", Comma);

        Assert.Null(error);
        Assert.Equal(new[] { new[] { "a", "b" }, new[] { "c", "d" } }, rows!.Select(row => row.ToArray()).ToArray());
    }

    [Fact]
    public void Text_without_a_tab_is_split_in_the_files_delimiter()
    {
        (IReadOnlyList<IReadOnlyList<string>>? rows, string? error) = CsvPaste.Parse("a;b", new CsvLayout(';', 0, true, CsvEncoding.Utf8, "\n", false));

        Assert.Null(error);
        Assert.Equal(new[] { "a", "b" }, rows!.Single().ToArray());
    }

    [Fact]
    public void A_quoted_value_with_a_line_break_is_one_value()
    {
        (IReadOnlyList<IReadOnlyList<string>>? rows, string? error) = CsvPaste.Parse("\"a\nb\"\tc", Comma);

        Assert.Null(error);
        Assert.Equal(new[] { "a\nb", "c" }, rows!.Single().ToArray());
    }

    [Fact]
    public void Empty_text_has_no_rows_and_says_so()
    {
        (IReadOnlyList<IReadOnlyList<string>>? rows, string? error) = CsvPaste.Parse(string.Empty, Comma);

        Assert.Null(rows);
        Assert.Equal(CsvPaste.Empty, error);
    }

    [Fact]
    public void A_non_ASCII_delimiter_without_a_tab_is_refused_with_its_message()
    {
        (IReadOnlyList<IReadOnlyList<string>>? rows, string? error) = CsvPaste.Parse("a;b", new CsvLayout('§', 0, true, CsvEncoding.Utf16LE, "\n", false));

        Assert.Null(rows);
        Assert.Equal(CsvPaste.NonAsciiDelimiter, error);
    }

    [Fact]
    public void A_malformed_record_is_refused_and_its_reason_is_named()
    {
        (IReadOnlyList<IReadOnlyList<string>>? rows, string? error) = CsvPaste.Parse("a,\"unclosed", Comma);

        Assert.Null(rows);
        Assert.StartsWith("The pasted text is not well formed: ", error, StringComparison.Ordinal);
    }
}
