using Csvedit.Core.Csv;
using Csvedit.Core.Document;

namespace Csvedit.Core.Tests.Document;

/// <summary>
/// <see cref="Overlay.MaxFieldCount"/>: the widest row or header with the edits applied. It grows with an edit that appends fields, with an inserted
/// row, and with the header; it counts only the rows in the sequence; and it falls back after an undo.
/// </summary>
public class OverlayMaxFieldCountTests
{
    private const string Csv = "a,b,c\n1,2,3\n4,5,6\n";

    [Fact]
    public void A_wide_paste_past_the_last_column_grows_the_count_and_undo_brings_it_back()
    {
        var overlay = new Overlay(new FakeBaseRows(Csv, new CsvFormat(CsvEncoding.Utf8, ',')));
        Assert.Equal(3, overlay.MaxFieldCount);

        overlay.SetCells(0, 2, [["w", "x", "y", "z"]]);

        Assert.Equal(6, overlay.MaxFieldCount);

        Assert.True(overlay.Undo());
        Assert.Equal(3, overlay.MaxFieldCount);
    }

    [Fact]
    public void An_inserted_row_under_a_wider_header_is_as_wide_as_the_header_and_undo_steps_back_through_both()
    {
        var overlay = new Overlay(new FakeBaseRows(Csv, new CsvFormat(CsvEncoding.Utf8, ',')));
        overlay.SetHeaderCells(3, ["d", "e", "f"]);
        Assert.Equal(6, overlay.MaxFieldCount);

        overlay.InsertRows(0, 1);

        Assert.Equal(6, overlay.Fields(0).Count);
        Assert.Equal(6, overlay.MaxFieldCount);

        Assert.True(overlay.Undo());
        Assert.Equal(6, overlay.MaxFieldCount);
        Assert.True(overlay.Undo());
        Assert.Equal(3, overlay.MaxFieldCount);
    }

    [Fact]
    public void An_appended_row_wider_than_the_others_grows_the_count()
    {
        var overlay = new Overlay(new FakeBaseRows(Csv, new CsvFormat(CsvEncoding.Utf8, ',')));

        overlay.SetCells(2, 2, [["p", "q", "r", "s"]]);

        Assert.Equal(3, overlay.RowCount);
        Assert.Equal(6, overlay.MaxFieldCount);
        Assert.True(overlay.Undo());
        Assert.Equal(3, overlay.MaxFieldCount);
    }

    [Fact]
    public void An_edit_of_a_row_that_is_deleted_no_longer_counts()
    {
        var overlay = new Overlay(new FakeBaseRows(Csv, new CsvFormat(CsvEncoding.Utf8, ',')));
        overlay.SetCells(1, 2, [["w", "x", "y", "z"]]);
        Assert.Equal(6, overlay.MaxFieldCount);

        overlay.DeleteRows(1, 1);

        Assert.Equal(3, overlay.MaxFieldCount);
    }
}
